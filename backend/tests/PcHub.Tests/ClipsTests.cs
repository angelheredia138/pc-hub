using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PcHub.Core.Configuration;
using PcHub.Core.Exceptions;
using PcHub.Core.Interfaces;
using PcHub.Core.Models;
using PcHub.Infrastructure.Discord;
using PcHub.Infrastructure.Services;
using Xunit;

namespace PcHub.Tests;

/// <summary>
/// GamingAutomation's clips on the hub: folded into the PC view, thumbnails served
/// separately like the artwork, and star, undo and retry carried to the agent.
/// </summary>
public class ClipsStoreTests
{
    private const string Instance = "agent-1";

    private static readonly string Thumb = Convert.ToBase64String(new byte[] { 0xFF, 0xD8, 1, 0xFF, 0xD9 });

    private static ClipDto Clip(string id, string? name = null, string save = ClipSaveStates.Saved, string? naming = null, string? thumbnail = null) =>
        new(id, id + ".mp4", name, "VALORANT", new DateTimeOffset(2026, 12, 9, 18, 23, 51, TimeSpan.FromHours(-6)),
            save == ClipSaveStates.Saved ? 61_000_000 : null, false, save, naming,
            naming == ClipNamingStates.Listening ? 3000 : null, thumbnail);

    private static AgentStateDto State(ClipsStateDto? clips) =>
        new(new AgentStatusDto("ready", null), null, null, null, null, Pc: new PcStateDto(null, null, null, clips));

    private static AgentStateStore ConnectedStore()
    {
        var store = new AgentStateStore(Options.Create(new DiscordAgentOptions { Enabled = true }));
        store.SetLink(DiscordAgentLinkState.Connected);
        return store;
    }

    [Fact]
    public void AnAgentWithoutClipsHasNone()
    {
        var store = ConnectedStore();
        store.Apply(new SnapshotMessage(Instance, 1, State(null)));

        Assert.Null(store.GetPcState().Clips);
    }

    [Fact]
    public void ClipEventsFoldIntoThePcView()
    {
        var store = ConnectedStore();
        store.Apply(new SnapshotMessage(Instance, 1, State(new ClipsStateDto(true, Array.Empty<ClipDto>()))));

        var result = store.Apply(new ClipsStateEvent(2, new ClipsStateDto(true, new[]
        {
            Clip("Replay 2026-12-09 18-23-51", save: ClipSaveStates.Saving, naming: ClipNamingStates.Listening)
        })));

        Assert.Equal(ApplyResult.Applied, result);
        var clips = store.GetPcState().Clips!;
        Assert.True(clips.IsConnected);
        var clip = Assert.Single(clips.Items);
        Assert.Equal("Replay 2026-12-09 18-23-51", clip.Id);
        Assert.Equal("saving", clip.Save);
        Assert.Equal("listening", clip.Naming);
        Assert.Equal(3000, clip.ListenMs);
        Assert.Null(clip.ThumbnailUrl);
    }

    [Fact]
    public void ThumbnailsAreServedSeparatelyUnderAVersionThatFollowsThePicture()
    {
        var store = ConnectedStore();
        const string id = "Replay 2026-12-09 18-23-51";
        store.Apply(new SnapshotMessage(Instance, 1, State(new ClipsStateDto(true, new[] { Clip(id, thumbnail: Thumb) }))));

        var url = store.GetPcState().Clips!.Items[0].ThumbnailUrl!;
        Assert.StartsWith("/api/pc/clips/Replay%202026-12-09%2018-23-51/thumbnail?v=", url);
        var version = url[(url.IndexOf('=') + 1)..];
        Assert.Equal(new byte[] { 0xFF, 0xD8, 1, 0xFF, 0xD9 }, store.GetClipThumbnail(id, version));
        Assert.Null(store.GetClipThumbnail(id, "stale"));
        Assert.Null(store.GetClipThumbnail("Replay other", version));

        // A rename keeps the picture, and so the URL.
        store.Apply(new ClipsStateEvent(2, new ClipsStateDto(true, new[] { Clip(id, name: "jett ace", thumbnail: Thumb) })));
        Assert.Equal(url, store.GetPcState().Clips!.Items[0].ThumbnailUrl);

        // Gone from the list: gone from the server too.
        store.Apply(new ClipsStateEvent(3, new ClipsStateDto(true, Array.Empty<ClipDto>())));
        Assert.Null(store.GetClipThumbnail(id, version));
    }

    [Fact]
    public void ABrokenThumbnailIsJustLeftOut()
    {
        var store = ConnectedStore();
        store.Apply(new SnapshotMessage(Instance, 1, State(new ClipsStateDto(true, new[] { Clip("Replay 1", thumbnail: "not base64!") }))));

        Assert.Null(store.GetPcState().Clips!.Items[0].ThumbnailUrl);
    }

    [Fact]
    public void WhenThePcStopsAnsweringTheClipsStayButNothingIsBeingNamed()
    {
        var store = ConnectedStore();
        store.Apply(new SnapshotMessage(Instance, 1, State(new ClipsStateDto(true, new[]
        {
            Clip("Replay 1", save: ClipSaveStates.Saving, naming: ClipNamingStates.Talking)
        }))));

        store.SetLink(DiscordAgentLinkState.Lost);

        var clips = store.GetPcState().Clips!;
        Assert.False(clips.IsConnected);
        var clip = Assert.Single(clips.Items);
        Assert.Null(clip.Naming);
        Assert.Null(clip.ListenMs);
    }

    [Fact]
    public async Task AClipChangePushesOnlyThePcView()
    {
        var store = ConnectedStore();
        store.Apply(new SnapshotMessage(Instance, 1, State(new ClipsStateDto(true, Array.Empty<ClipDto>()))));
        using var discord = store.Subscribe();
        using var pc = ((IPcStateStream)store).Subscribe();
        await discord.Updates.ReadAsync();
        await pc.Updates.ReadAsync();

        store.Apply(new ClipsStateEvent(2, new ClipsStateDto(true, new[] { Clip("Replay 1") })));

        Assert.True(pc.Updates.TryRead(out var update));
        Assert.Single(update!.Clips!.Items);
        Assert.False(discord.Updates.TryRead(out _));
    }

    [Fact]
    public void TheEventSurvivesTheWire()
    {
        var sent = new ClipsStateEvent(5, new ClipsStateDto(true, new[] { Clip("Replay 1", name: "jett ace", thumbnail: Thumb) }));

        var json = JsonSerializer.Serialize<object>(sent, AgentProtocol.JsonOptions);
        Assert.Contains("\"type\":\"clips.state\"", json);
        var back = JsonSerializer.Deserialize<ClipsStateEvent>(json, AgentProtocol.JsonOptions)!;

        Assert.Equal(sent.Clips, back.Clips);
    }
}

/// <summary>
/// Star, undo and retry, sent to the agent with the clip's id.
/// </summary>
public class ClipsServiceTests
{
    private static (PcService Service, FakeSender Sender) Create()
    {
        var options = Options.Create(new DiscordAgentOptions { Enabled = true, AgentToken = new string('x', 32) });
        var pcOptions = Options.Create(new PcOptions());
        var sender = new FakeSender();
        var store = new AgentStateStore(options, null, pcOptions);
        return (new PcService(store, sender, options, pcOptions, new NoWake(), new NoPower(), NullLogger<PcService>.Instance), sender);
    }

    [Fact]
    public async Task StarUndoAndRetryCarryTheClip()
    {
        var (service, sender) = Create();

        await service.StarClipAsync("Replay 1", true, CancellationToken.None);
        await service.UndoClipNameAsync("Replay 1", CancellationToken.None);
        await service.RetryClipNameAsync("Replay 1", CancellationToken.None);

        Assert.Collection(
            sender.Sent,
            c => Assert.Equal((AgentCommandNames.ClipsStar, "Replay 1", (bool?)true), (c.Cmd, c.ClipId, c.Value)),
            c => Assert.Equal((AgentCommandNames.ClipsUndoName, "Replay 1"), (c.Cmd, c.ClipId)),
            c => Assert.Equal((AgentCommandNames.ClipsRetryName, "Replay 1"), (c.Cmd, c.ClipId)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Replay\n1")]
    public async Task ABadClipIdNeverLeavesThePi(string id)
    {
        var (service, sender) = Create();

        var ex = await Assert.ThrowsAsync<PcCommandException>(() => service.RetryClipNameAsync(id, CancellationToken.None));

        Assert.Equal(PcFailureKind.BadRequest, ex.Kind);
        Assert.Empty(sender.Sent);
    }

    [Fact]
    public async Task GamingAutomationsRefusalKeepsItsWords()
    {
        var (service, sender) = Create();
        sender.Error = new AgentError(AgentErrorCodes.ClipsUnavailable, "Still naming another clip.");

        var ex = await Assert.ThrowsAsync<PcCommandException>(() => service.RetryClipNameAsync("Replay 1", CancellationToken.None));

        Assert.Equal(PcFailureKind.ClipsUnavailable, ex.Kind);
        Assert.Equal("Still naming another clip.", ex.Message);
    }

    private sealed class NoWake : PcHub.Infrastructure.Pc.IWakeOnLan
    {
        public Task SendAsync(byte[] macAddress, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class NoPower : PcHub.Infrastructure.Pc.IHubPower
    {
        public Task PowerOffAsync() => Task.CompletedTask;
    }

    private sealed class FakeSender : IAgentCommandSender
    {
        public List<AgentCommand> Sent { get; } = new();

        public AgentError? Error { get; set; }

        public Task<ResponseMessage> SendAsync(AgentCommand command, CancellationToken cancellationToken)
        {
            Sent.Add(command);
            return Task.FromResult(new ResponseMessage("id", Error == null, Error));
        }
    }
}
