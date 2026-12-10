using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using PcHub.Core.Configuration;
using PcHub.Core.Exceptions;
using PcHub.Core.Interfaces;
using PcHub.Core.Models;
using PcHub.Infrastructure.Discord;
using PcHub.Infrastructure.Pc;
using PcHub.Infrastructure.Services;
using Xunit;

namespace PcHub.Tests;

/// <summary>
/// The PC's half of the agent state: one seq with Discord, its own view and stream, and
/// nothing shown as playing once the PC stops answering.
/// </summary>
public class PcStateStoreTests
{
    private const string Instance = "agent-1";

    private static readonly AudioStateDto Audio = new(
        new[]
        {
            new AudioOutputDto("sp", "XV240Y X1 (NVIDIA High Definition Audio)", "Speakers", true),
            new AudioOutputDto("hp", "Headphones (High Definition Audio Device)", "Headphones", false)
        },
        35,
        false);

    // A 1×1 JPEG is not needed: the store treats the artwork as opaque bytes.
    private static readonly string Artwork = Convert.ToBase64String(new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 });

    private static readonly MediaStateDto Media = new("Chrome", "A video", "A channel", null, true, true, true, false, false, Artwork);

    private static AgentStateDto EmptyState(PcStateDto? pc = null) =>
        new(new AgentStatusDto("ready", null), null, null, null, null, Pc: pc);

    private static AgentStateStore CreateConnectedStore()
    {
        var store = new AgentStateStore(Options.Create(new DiscordAgentOptions { Enabled = true }));
        store.SetLink(DiscordAgentLinkState.Connected);
        return store;
    }

    [Fact]
    public async Task ThePcIsToldToListenOnlyWhileAScreenWatches()
    {
        var store = CreateConnectedStore();
        var sender = new WatchSender();
        using var watcher = new PcLevelsWatcher(store, sender, NullLogger<PcLevelsWatcher>.Instance);
        await watcher.StartAsync(CancellationToken.None);
        await Task.Delay(100);
        Assert.Empty(sender.Sent);
        Assert.False(store.IsLevelsWatched);

        using (store.SubscribeLevels())
        {
            Assert.True(store.IsLevelsWatched);
            await WaitUntilAsync(() => sender.Sent.Count > 0);
            Assert.Equal(AgentCommandNames.LevelsWatch, Assert.Single(sender.Sent).Cmd);
        }

        Assert.False(store.IsLevelsWatched);
        await watcher.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task AnotherScreenWatchingDoesntTellThePcAgainEarly()
    {
        var store = CreateConnectedStore();
        var sender = new WatchSender();
        using var watcher = new PcLevelsWatcher(store, sender, NullLogger<PcLevelsWatcher>.Instance);
        await watcher.StartAsync(CancellationToken.None);
        using var first = store.SubscribeLevels();
        await WaitUntilAsync(() => sender.Sent.Count > 0);
        using var second = store.SubscribeLevels();
        await Task.Delay(200);
        Assert.Single(sender.Sent);
        await watcher.StopAsync(CancellationToken.None);
    }

    private sealed class WatchSender : IAgentCommandSender
    {
        public List<AgentCommand> Sent { get; } = new();

        public Task<ResponseMessage> SendAsync(AgentCommand command, CancellationToken cancellationToken)
        {
            lock (Sent)
            {
                Sent.Add(command);
            }

            return Task.FromResult(new ResponseMessage("id", true, null));
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            await Task.Delay(20);
        }

        Assert.True(condition());
    }

    [Fact]
    public void MusicLevelsGoStraightToWhoeverIsWatching()
    {
        var store = CreateConnectedStore();
        using var subscription = store.SubscribeLevels();
        Assert.False(subscription.Updates.TryRead(out _)); // nothing until the next levels

        store.PublishLevels(new[] { 120, -5, 50 });
        Assert.True(subscription.Updates.TryRead(out var levels));
        Assert.Equal(new[] { 100, 0, 50 }, levels!.Levels);

        // No bands, or far too many, are ignored, and nothing is kept in the PC's state.
        store.PublishLevels(Array.Empty<int>());
        store.PublishLevels(new int[33]);
        store.PublishLevels(null);
        Assert.False(subscription.Updates.TryRead(out _));
    }

    [Fact]
    public void ASlowScreenSeesOnlyTheLatestLevels()
    {
        var store = CreateConnectedStore();
        using var subscription = store.SubscribeLevels();
        store.PublishLevels(new[] { 10, 10, 10 });
        store.PublishLevels(new[] { 20, 30, 40 });
        Assert.True(subscription.Updates.TryRead(out var levels));
        Assert.Equal(new[] { 20, 30, 40 }, levels!.Levels);
        Assert.False(subscription.Updates.TryRead(out _));
    }

    [Fact]
    public void AnOldAgentHasNoPcState()
    {
        var store = CreateConnectedStore();
        store.Apply(new SnapshotMessage(Instance, 3, EmptyState()));

        var state = store.GetPcState();
        Assert.False(state.IsStale);
        Assert.Null(state.Audio);
        Assert.Null(state.Media);
    }

    [Fact]
    public void AudioAndMediaEventsFoldIntoThePcView()
    {
        var store = CreateConnectedStore();
        store.Apply(new SnapshotMessage(Instance, 3, EmptyState()));

        Assert.Equal(ApplyResult.Applied, store.Apply(new AudioStateEvent(4, Audio)));
        Assert.Equal(ApplyResult.Applied, store.Apply(new MediaStateEvent(5, Media)));

        var state = store.GetPcState();
        Assert.Equal(35, state.Audio!.Volume);
        Assert.Equal(new[] { "Speakers", "Headphones" }, state.Audio.Outputs.Select(o => o.Label));
        Assert.True(state.Audio.Outputs[0].IsDefault);
        Assert.Equal("A video", state.Media!.Title);
        Assert.Equal("Chrome", state.Media.AppName);
    }

    [Fact]
    public void PcAndDiscordEventsShareTheSeqSoAGapInEitherTriggersAResync()
    {
        var store = CreateConnectedStore();
        store.Apply(new SnapshotMessage(Instance, 3, EmptyState()));

        Assert.Equal(ApplyResult.Applied, store.Apply(new AudioStateEvent(4, Audio)));
        Assert.Equal(ApplyResult.Applied, store.Apply(new VoiceSettingsEvent(5, new VoiceSettingsDto(true, false))));
        Assert.Equal(ApplyResult.ResyncRequired, store.Apply(new MediaStateEvent(7, Media)));
        Assert.Equal(ApplyResult.Ignored, store.Apply(new AudioStateEvent(6, Audio with { Volume = 1 })));

        Assert.Equal(35, store.GetPcState().Audio!.Volume);
    }

    [Fact]
    public void ArtworkIsServedSeparatelyUnderAVersionThatFollowsThePicture()
    {
        var store = CreateConnectedStore();
        store.Apply(new SnapshotMessage(Instance, 3, EmptyState(new PcStateDto(null, Media))));

        var url = store.GetPcState().Media!.ArtworkUrl!;
        Assert.StartsWith(AgentStateStore.ArtworkPath + "?v=", url);
        var version = url[(url.IndexOf('=') + 1)..];
        Assert.Equal(new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 }, store.GetArtwork(version));
        Assert.Null(store.GetArtwork("stale"));

        // Play/pause keeps the picture, and so the URL.
        store.Apply(new MediaStateEvent(4, Media with { IsPlaying = false }));
        Assert.Equal(url, store.GetPcState().Media!.ArtworkUrl);

        store.Apply(new MediaStateEvent(5, Media with { ArtworkJpeg = Convert.ToBase64String(new byte[] { 1, 2, 3 }) }));
        Assert.NotEqual(url, store.GetPcState().Media!.ArtworkUrl);
        Assert.Null(store.GetArtwork(version));

        store.Apply(new MediaStateEvent(6, Media with { ArtworkJpeg = null }));
        Assert.Null(store.GetPcState().Media!.ArtworkUrl);
    }

    [Fact]
    public void WhenThePcStopsAnsweringItsAudioGoesStaleAndNothingShowsAsPlaying()
    {
        var store = CreateConnectedStore();
        store.Apply(new SnapshotMessage(Instance, 3, EmptyState(new PcStateDto(Audio, Media))));

        store.SetLink(DiscordAgentLinkState.Lost);

        var state = store.GetPcState();
        Assert.True(state.IsStale);
        Assert.Equal(DiscordAgentLinkState.Lost, state.Agent.Link);
        Assert.NotNull(state.Audio);
        Assert.Null(state.Media);
    }

    [Fact]
    public async Task EachViewIsPushedOnlyWhenItsHalfChanged()
    {
        var store = CreateConnectedStore();
        IPcStateStream pcStream = store;
        using var discord = store.Subscribe();
        using var pc = pcStream.Subscribe();
        await discord.Updates.ReadAsync();
        await pc.Updates.ReadAsync();

        store.Apply(new SnapshotMessage(Instance, 3, EmptyState()));
        await discord.Updates.ReadAsync();
        await pc.Updates.ReadAsync();

        store.Apply(new AudioStateEvent(4, Audio));
        Assert.Equal(35, (await pc.Updates.ReadAsync()).Audio!.Volume);
        Assert.False(discord.Updates.TryRead(out _));

        store.Apply(new VoiceSettingsEvent(5, new VoiceSettingsDto(true, false)));
        Assert.True((await discord.Updates.ReadAsync()).SelfMute);
        Assert.False(pc.Updates.TryRead(out _));
    }

    [Fact]
    public void TheSecondMonitorFoldsIntoThePcView()
    {
        var store = CreateConnectedStore();
        store.Apply(new SnapshotMessage(Instance, 3, EmptyState()));
        Assert.Null(store.GetPcState().Display);

        store.Apply(new DisplayStateEvent(4, new DisplayStateDto("24G1WG4", true, false)));

        var display = store.GetPcState().Display!;
        Assert.Equal("24G1WG4", display.SecondName);
        Assert.True(display.IsConnected);
        Assert.False(display.IsActive);
    }

    [Fact]
    public void WakingLastsUntilThePcConnectsOrTheWaitRunsOut()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 4, 22, 0, 0, TimeSpan.Zero));
        var pcOptions = Options.Create(new PcOptions { MacAddress = "08:00:27:AA:BB:CC", WakeTimeoutSeconds = 180 });
        var store = new AgentStateStore(Options.Create(new DiscordAgentOptions { Enabled = true }), clock, pcOptions);
        store.SetLink(DiscordAgentLinkState.Lost);

        store.MarkWakeSent();
        Assert.Equal(clock.GetUtcNow(), store.GetPcState().Power.WakeSentAt);

        clock.Advance(TimeSpan.FromSeconds(181));
        Assert.Null(store.GetPcState().Power.WakeSentAt);

        store.MarkWakeSent();
        store.SetLink(DiscordAgentLinkState.Connected);
        Assert.Null(store.GetPcState().Power.WakeSentAt);
    }

    [Fact]
    public async Task DisposingAPcSubscriptionEndsItsFeed()
    {
        IPcStateStream store = CreateConnectedStore();
        var subscription = store.Subscribe();
        await subscription.Updates.ReadAsync();

        subscription.Dispose();

        Assert.False(await subscription.Updates.WaitToReadAsync());
    }
}

/// <summary>
/// PC commands: clamped before they cross the network, and every failure worded for the
/// PC with its own kind.
/// </summary>
public class PcServiceTests
{
    private const string Mac = "08-00-27-AA-BB-CC";

    private readonly FakeWake Wake = new();
    private readonly FakeHubPower HubPower = new();
    private AgentStateStore Store = null!;

    private (PcService Service, FakeSender Sender) Create(bool enabled = true, string mac = Mac)
    {
        var options = Options.Create(new DiscordAgentOptions { Enabled = enabled, AgentToken = new string('x', 32) });
        var pcOptions = Options.Create(new PcOptions { MacAddress = mac, GoodnightDelaySeconds = 0 });
        var sender = new FakeSender();
        Store = new AgentStateStore(options, null, pcOptions);
        return (new PcService(Store, sender, options, pcOptions, Wake, HubPower, NullLogger<PcService>.Instance), sender);
    }

    [Fact]
    public async Task WakeSendsTheConfiguredMacAndShowsWaking()
    {
        var (service, _) = Create();

        await service.WakeAsync(CancellationToken.None);

        Assert.Equal(new byte[] { 0x08, 0x00, 0x27, 0xAA, 0xBB, 0xCC }, Assert.Single(Wake.Sent));
        var power = Store.GetPcState().Power;
        Assert.True(power.CanWake);
        Assert.NotNull(power.WakeSentAt);
    }

    [Fact]
    public async Task WakeDoesNothingWhileThePcIsConnected()
    {
        var (service, _) = Create();
        Store.SetLink(DiscordAgentLinkState.Connected);

        await service.WakeAsync(CancellationToken.None);

        Assert.Empty(Wake.Sent);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-mac")]
    public async Task WakeWithoutAMacIsNotConfigured(string mac)
    {
        var (service, _) = Create(mac: mac);

        var ex = await Assert.ThrowsAsync<PcCommandException>(() => service.WakeAsync(CancellationToken.None));

        Assert.Equal(PcFailureKind.WakeNotConfigured, ex.Kind);
        Assert.False(Store.GetPcState().Power.CanWake);
        Assert.Empty(Wake.Sent);
    }

    [Fact]
    public async Task GoodnightShutsThePcDownThenPowersThePiOff()
    {
        var (service, sender) = Create();

        await service.GoodnightAsync(CancellationToken.None);

        Assert.Equal(AgentCommandNames.PowerShutdown, Assert.Single(sender.Sent).Cmd);
        Assert.True(await HubPower.PoweredOff.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task GoodnightStillPowersThePiOffWhenThePcIsAlreadyOff()
    {
        var (service, sender) = Create();
        sender.Throw = new DiscordAgentException(DiscordFailureKind.AgentUnreachable, "gone");

        await service.GoodnightAsync(CancellationToken.None);

        Assert.True(await HubPower.PoweredOff.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Theory]
    [InlineData("both")]
    [InlineData("mainOnly")]
    public async Task DisplayModesAreSent(string mode)
    {
        var (service, sender) = Create();

        await service.SetDisplayModeAsync(mode, CancellationToken.None);

        var command = Assert.Single(sender.Sent);
        Assert.Equal(AgentCommandNames.DisplaySetMode, command.Cmd);
        Assert.Equal(mode, command.Mode);
    }

    [Fact]
    public async Task AnUnknownDisplayModeNeverLeavesThePi()
    {
        var (service, sender) = Create();

        var ex = await Assert.ThrowsAsync<PcCommandException>(() => service.SetDisplayModeAsync("mirror", CancellationToken.None));

        Assert.Equal(PcFailureKind.BadRequest, ex.Kind);
        Assert.Empty(sender.Sent);
    }

    [Fact]
    public async Task PowerCommandsAreSent()
    {
        var (service, sender) = Create();

        await service.LockAsync(CancellationToken.None);
        await service.RestartAsync(CancellationToken.None);
        await service.ShutDownAsync(CancellationToken.None);

        Assert.Equal(
            new[] { AgentCommandNames.PowerLock, AgentCommandNames.PowerRestart, AgentCommandNames.PowerShutdown },
            sender.Sent.Select(c => c.Cmd));
    }

    [Theory]
    [InlineData(-10, 0)]
    [InlineData(42, 42)]
    [InlineData(250, 100)]
    public async Task VolumeIsClampedBeforeItIsSent(int requested, int sent)
    {
        var (service, sender) = Create();

        await service.SetVolumeAsync(requested, CancellationToken.None);

        var command = Assert.Single(sender.Sent);
        Assert.Equal(AgentCommandNames.AudioSetVolume, command.Cmd);
        Assert.Equal(sent, command.Volume);
    }

    [Fact]
    public async Task SwitchingOutputSendsTheDevice()
    {
        var (service, sender) = Create();

        await service.SetOutputAsync("{0.0.0.00000000}.{abc}", CancellationToken.None);

        Assert.Equal("{0.0.0.00000000}.{abc}", Assert.Single(sender.Sent).DeviceId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("bad\nid")]
    public async Task ABlankOrControlCharacterIdNeverLeavesThePi(string id)
    {
        var (service, sender) = Create();

        var ex = await Assert.ThrowsAsync<PcCommandException>(() => service.SetOutputAsync(id, CancellationToken.None));

        Assert.Equal(PcFailureKind.BadRequest, ex.Kind);
        Assert.Empty(sender.Sent);
    }

    [Fact]
    public async Task SessionsAreMappedFromTheResponse()
    {
        var (service, sender) = Create();
        sender.Sessions = new[] { new AudioSessionDto("spotify", "Spotify", 50, true, true) };

        var session = Assert.Single(await service.GetSessionsAsync(CancellationToken.None));

        Assert.Equal("spotify", session.Id);
        Assert.Equal(50, session.Volume);
        Assert.True(session.IsMuted);
        Assert.True(session.IsActive);
    }

    [Theory]
    [InlineData(AgentErrorCodes.NotFound, PcFailureKind.NotFound)]
    [InlineData(AgentErrorCodes.AudioUnavailable, PcFailureKind.AudioUnavailable)]
    [InlineData(AgentErrorCodes.MediaUnavailable, PcFailureKind.MediaUnavailable)]
    [InlineData(AgentErrorCodes.BadRequest, PcFailureKind.BadRequest)]
    [InlineData(AgentErrorCodes.DisplayUnavailable, PcFailureKind.DisplayUnavailable)]
    [InlineData(AgentErrorCodes.Internal, PcFailureKind.AgentError)]
    public async Task AgentErrorsMapToTheirOwnKinds(string code, PcFailureKind kind)
    {
        var (service, sender) = Create();
        sender.Error = new AgentError(code, "nope");

        var ex = await Assert.ThrowsAsync<PcCommandException>(() => service.NextAsync(CancellationToken.None));

        Assert.Equal(kind, ex.Kind);
    }

    [Theory]
    [InlineData(DiscordFailureKind.AgentOffline, PcFailureKind.AgentOffline)]
    [InlineData(DiscordFailureKind.AgentUnreachable, PcFailureKind.AgentUnreachable)]
    [InlineData(DiscordFailureKind.Timeout, PcFailureKind.Timeout)]
    public async Task LinkFailuresAreWordedForThePc(DiscordFailureKind link, PcFailureKind kind)
    {
        var (service, sender) = Create();
        sender.Throw = new DiscordAgentException(link, "Discord words");

        var ex = await Assert.ThrowsAsync<PcCommandException>(() => service.SetMuteAsync(true, CancellationToken.None));

        Assert.Equal(kind, ex.Kind);
        Assert.DoesNotContain("Discord", ex.Message);
    }

    [Fact]
    public async Task ADisabledLinkSendsNothing()
    {
        var (service, sender) = Create(enabled: false);

        var ex = await Assert.ThrowsAsync<PcCommandException>(() => service.PlayPauseAsync(CancellationToken.None));

        Assert.Equal(PcFailureKind.Disabled, ex.Kind);
        Assert.Empty(sender.Sent);
    }

    private sealed class FakeWake : IWakeOnLan
    {
        public List<byte[]> Sent { get; } = new();

        public Task SendAsync(byte[] macAddress, CancellationToken cancellationToken)
        {
            Sent.Add(macAddress);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeHubPower : IHubPower
    {
        public TaskCompletionSource<bool> PoweredOff { get; } = new();

        public Task PowerOffAsync()
        {
            PoweredOff.TrySetResult(true);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeSender : IAgentCommandSender
    {
        public List<AgentCommand> Sent { get; } = new();

        public AgentError? Error { get; set; }

        public Exception? Throw { get; set; }

        public IReadOnlyList<AudioSessionDto>? Sessions { get; set; }

        public Task<ResponseMessage> SendAsync(AgentCommand command, CancellationToken cancellationToken)
        {
            if (Throw != null)
            {
                throw Throw;
            }

            Sent.Add(command);
            return Task.FromResult(new ResponseMessage("id", Error == null, Error, Sessions: Sessions));
        }
    }
}

/// <summary>
/// The magic packet and where it goes.
/// </summary>
public class WakeOnLanTests
{
    [Theory]
    [InlineData("08:BF:B8:01:02:03")]
    [InlineData("08-bf-b8-01-02-03")]
    [InlineData("08BFB8010203")]
    [InlineData(" 08:bf:b8:01:02:03 ")]
    public void MacAddressesParseInTheCommonForms(string text)
    {
        Assert.Equal(new byte[] { 0x08, 0xBF, 0xB8, 0x01, 0x02, 0x03 }, WakeOnLan.ParseMac(text));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("08:BF:B8:01:02")]
    [InlineData("08:BF:B8:01:02:03:04")]
    [InlineData("GG:BF:B8:01:02:03")]
    public void AnythingElseIsNotAMac(string? text)
    {
        Assert.Null(WakeOnLan.ParseMac(text));
    }

    [Fact]
    public void TheMagicPacketIsSixFfThenTheMacSixteenTimes()
    {
        var mac = new byte[] { 1, 2, 3, 4, 5, 6 };

        var packet = WakeOnLan.BuildMagicPacket(mac);

        Assert.Equal(102, packet.Length);
        Assert.All(packet[..6], b => Assert.Equal(0xFF, b));
        for (var i = 0; i < 16; i++)
        {
            Assert.Equal(mac, packet[(6 + (i * 6))..(12 + (i * 6))]);
        }
    }

    [Theory]
    [InlineData("10.0.0.49", "255.255.255.0", "10.0.0.255")]
    [InlineData("192.168.1.20", "255.255.0.0", "192.168.255.255")]
    public void TheSubnetBroadcastFollowsTheMask(string address, string mask, string broadcast)
    {
        Assert.Equal(IPAddress.Parse(broadcast), WakeOnLan.SubnetBroadcast(IPAddress.Parse(address), IPAddress.Parse(mask)));
    }
}
