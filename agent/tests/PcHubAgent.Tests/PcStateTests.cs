using PcHubAgent.Configuration;
using PcHubAgent.Models;
using PcHubAgent.Pc;
using PcHubAgent.State;
using Microsoft.Extensions.Logging.Abstractions;

namespace PcHubAgent.Tests;

/// <summary>
/// The PC's state shares the Discord tracker's seq, so the Pi sees one gap-free ordering.
/// </summary>
public class PcStateTrackerTests
{
    private static readonly AudioStateDto Audio = new(
        new[] { new AudioOutputDto("a", "Speakers (XV240Y)", "Speakers", true) }, 40, false);

    private static readonly MediaStateDto Media = new("Chrome", "A video", "A channel", null, true, true, true, false, false, null);

    [Fact]
    public void SettingTheSameStateAgainPublishesNothing()
    {
        var sink = new RecordingSink();
        var tracker = new PcStateTracker(sink, new AgentSequence());

        Assert.True(tracker.SetAudio(Audio));

        // An equal state built from fresh lists, as every refresh builds one.
        var again = Audio with { Outputs = Audio.Outputs.ToList() };
        Assert.False(tracker.SetAudio(again));
        Assert.True(tracker.SetMedia(Media));
        Assert.False(tracker.SetMedia(Media with { }));

        Assert.Equal(2, sink.Messages.Count);
    }

    [Fact]
    public void AVolumeChangeIsPublished()
    {
        var sink = new RecordingSink();
        var tracker = new PcStateTracker(sink, new AgentSequence());

        tracker.SetAudio(Audio);
        tracker.SetAudio(Audio with { Volume = 41 });

        Assert.Equal(41, Assert.IsType<AudioStateEvent>(sink.Messages[^1]).Audio!.Volume);
    }

    [Fact]
    public void DiscordAndPcEventsShareOneSeq()
    {
        var sink = new RecordingSink();
        var sequence = new AgentSequence();
        var calls = new CallStateTracker(sink, sequence);
        var pc = new PcStateTracker(sink, sequence);

        calls.SetConnectionState("DISCONNECTED");
        pc.SetAudio(Audio);
        calls.SetVoiceSettings(new VoiceSettingsDto(true, false));
        pc.SetMedia(Media);

        Assert.Equal(new long[] { 1, 2, 3, 4 }, sink.Messages.Cast<AgentEvent>().Select(e => e.Seq));
    }

    [Fact]
    public void DisplayChangesArePublishedOnce()
    {
        var sink = new RecordingSink();
        var tracker = new PcStateTracker(sink, new AgentSequence());

        Assert.True(tracker.SetDisplay(new DisplayStateDto("24G1WG4", true, true)));
        Assert.False(tracker.SetDisplay(new DisplayStateDto("24G1WG4", true, true)));
        Assert.True(tracker.SetDisplay(new DisplayStateDto("24G1WG4", true, false)));

        Assert.False(Assert.IsType<DisplayStateEvent>(sink.Messages[^1]).Display!.IsActive);
        Assert.False(tracker.Current().Display!.IsActive);
    }

    [Fact]
    public void TheSnapshotCarriesBothHalvesAtTheLatestSeq()
    {
        var sink = new RecordingSink();
        var sequence = new AgentSequence();
        var calls = new CallStateTracker(sink, sequence);
        var pc = new PcStateTracker(sink, sequence);
        var snapshot = new AgentSnapshot(sequence, calls, pc);

        calls.SetVoiceSettings(new VoiceSettingsDto(false, true));
        pc.SetAudio(Audio);
        pc.SetMedia(Media);

        var taken = snapshot.Take();
        Assert.Equal(3, taken.Seq);
        Assert.Equal(sequence.InstanceId, taken.InstanceId);
        Assert.Equal(Audio, taken.State.Pc!.Audio);
        Assert.Equal(Media, taken.State.Pc.Media);
        Assert.True(taken.State.VoiceSettings!.Deaf);
    }

    private sealed class RecordingSink : IAgentEventSink
    {
        public List<AgentMessage> Messages { get; } = new();

        public void Publish(AgentMessage message) => Messages.Add(message);
    }
}

/// <summary>
/// Labelling and ordering outputs, and grouping mixer sessions per app.
/// </summary>
public class AudioModelTests
{
    private static readonly RawAudioOutput Monitor2 = new("m2", "24G1WG4 (NVIDIA High Definition Audio)");
    private static readonly RawAudioOutput Headphones = new("hp", "Headphones (High Definition Audio Device)");
    private static readonly RawAudioOutput Speakers = new("sp", "XV240Y X1 (NVIDIA High Definition Audio)");

    private static readonly List<AudioOutputLabel> Labels = new()
    {
        new AudioOutputLabel { Label = "Speakers", Match = "xv240y" },
        new AudioOutputLabel { Label = "Headphones", Match = "Headphones" }
    };

    [Fact]
    public void LabelledOutputsComeFirstInConfiguredOrderThenTheRestByName()
    {
        var outputs = AudioOutputs.Build(new[] { Monitor2, Headphones, Speakers }, "hp", Labels);

        Assert.Equal(new[] { "sp", "hp", "m2" }, outputs.Select(o => o.Id));
        Assert.Equal(new[] { "Speakers", "Headphones", null }, outputs.Select(o => o.Label));
        Assert.Equal(new[] { false, true, false }, outputs.Select(o => o.IsDefault));
    }

    [Fact]
    public void ALabelWhoseOutputIsUnpluggedIsSkipped()
    {
        var outputs = AudioOutputs.Build(new[] { Monitor2, Speakers }, "sp", Labels);

        Assert.Equal(new[] { "Speakers", null }, outputs.Select(o => o.Label));
    }

    [Fact]
    public void AnOutputGetsOnlyOneLabel()
    {
        var labels = new List<AudioOutputLabel>
        {
            new() { Label = "Monitor", Match = "NVIDIA" },
            new() { Label = "Other monitor", Match = "NVIDIA" },
            new() { Label = "", Match = "Headphones" }
        };

        var outputs = AudioOutputs.Build(new[] { Speakers, Monitor2, Headphones }, null, labels);

        Assert.Equal(new[] { "Monitor", "Other monitor", null }, outputs.Select(o => o.Label));
        Assert.Equal("hp", outputs[2].Id);
    }

    [Theory]
    [InlineData(0f, 0)]
    [InlineData(0.004f, 0)]
    [InlineData(0.425f, 43)]
    [InlineData(1f, 100)]
    [InlineData(1.2f, 100)]
    public void ScalarVolumesBecomeWholePercentages(float scalar, int percent)
    {
        Assert.Equal(percent, AudioOutputs.ToPercent(scalar));
    }

    [Fact]
    public void SessionsAreGroupedPerAppWithThePlayingOnesFirst()
    {
        var sessions = AudioSessions.Group(new[]
        {
            new RawAudioSession("system", "System sounds", 1f, false, false),
            new RawAudioSession("chrome", "Google Chrome", 0.2f, true, false),
            new RawAudioSession("chrome", "Google Chrome", 0.6f, false, true),
            new RawAudioSession("spotify", "Spotify", 0.5f, false, true)
        });

        Assert.Equal(new[] { "chrome", "spotify", "system" }, sessions.Select(s => s.Id));

        var chrome = sessions[0];
        Assert.Equal(60, chrome.Volume);
        Assert.False(chrome.Muted);
        Assert.True(chrome.IsActive);
    }

    [Fact]
    public void AnAppIsMutedOnlyWhenAllItsSessionsAre()
    {
        var sessions = AudioSessions.Group(new[]
        {
            new RawAudioSession("game", "Game", 1f, true, false),
            new RawAudioSession("game", "Game", 1f, true, false)
        });

        Assert.True(Assert.Single(sessions).Muted);
    }

    [Theory]
    [InlineData(true, "chrome", "system")]
    [InlineData(false, "Chrome", "chrome")]
    [InlineData(false, " ", null)]
    [InlineData(false, null, null)]
    public void SessionKeys(bool isSystem, string? process, string? key)
    {
        Assert.Equal(key, AudioSessions.KeyFor(isSystem, process));
    }
}

/// <summary>
/// Which media session the hub shows, and what it calls the app.
/// </summary>
public class MediaModelTests
{
    private sealed record Session(string Name, bool Playing);

    [Fact]
    public void TheCurrentSessionWinsWhenItIsPlaying()
    {
        var spotify = new Session("spotify", true);
        var chrome = new Session("chrome", true);

        Assert.Same(chrome, MediaModel.Choose(new[] { spotify, chrome }, chrome, s => s.Playing));
    }

    [Fact]
    public void APlayingSessionBeatsAPausedCurrentOne()
    {
        var spotify = new Session("spotify", false);
        var chrome = new Session("chrome", true);

        Assert.Same(chrome, MediaModel.Choose(new[] { spotify, chrome }, spotify, s => s.Playing));
    }

    [Fact]
    public void WithNothingPlayingThePausedCurrentSessionShows()
    {
        var spotify = new Session("spotify", false);
        var chrome = new Session("chrome", false);

        Assert.Same(spotify, MediaModel.Choose(new[] { chrome, spotify }, spotify, s => s.Playing));
        Assert.Null(MediaModel.Choose(new[] { chrome }, null, s => s.Playing));
    }

    [Theory]
    [InlineData("Spotify.exe", "Spotify")]
    [InlineData("chrome.exe", "Chrome")]
    [InlineData("Chrome", "Chrome")]
    [InlineData("Chrome.UHWZ5V6LSOEDSN3YWHDZCAPXIM", "Chrome")]
    [InlineData("MSEdge", "Edge")]
    [InlineData("308046B0AF4A39CB", "Firefox")]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "Spotify Music")]
    [InlineData("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic", "Media Player")]
    [InlineData(@"C:\Program Files\VideoLAN\VLC\vlc.exe", "VLC")]
    [InlineData("foobar2000.exe", "Foobar2000")]
    [InlineData("", "Media")]
    [InlineData(null, "Media")]
    public void AppNamesFromIds(string? id, string name)
    {
        Assert.Equal(name, MediaModel.AppNameFromId(id));
    }

    [Theory]
    [InlineData("Spotify.exe", true)]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", true)]
    [InlineData("chrome.exe", false)]
    [InlineData(null, false)]
    public void SpotifyIsRecognised(string? id, bool isSpotify)
    {
        Assert.Equal(isSpotify, MediaModel.IsSpotify(id));
    }
}

/// <summary>
/// The PC's commands: validation, clamping, and Windows' refusals as stable codes.
/// </summary>
public class PcCommandHandlerTests
{
    private readonly FakeAudio Audio = new();
    private readonly FakeMedia Media = new();
    private readonly FakePower Power = new();
    private readonly FakeDisplay Display = new();
    private readonly FakeSound Sound = new();
    private readonly FakeLevelsWatch Levels = new();

    private PcCommandHandler Handler => new(Audio, Media, Power, Display, Sound, Levels, NullLogger<PcCommandHandler>.Instance);

    [Fact]
    public async Task TheScreenWatchingStartsTheLevels()
    {
        var response = await Handler.HandleAsync(new AgentCommand("1", AgentCommandNames.LevelsWatch));
        Assert.True(response.Ok);
        Assert.Equal(1, Levels.Watched);
    }

    private sealed class FakeLevelsWatch : ILevelsWatch
    {
        public int Watched { get; private set; }

        public void Watch() => Watched++;
    }

    [Fact]
    public void OnlyAudioAndMediaCommandsAreHandledHere()
    {
        Assert.True(PcCommandHandler.Handles(AgentCommandNames.AudioSetVolume));
        Assert.True(PcCommandHandler.Handles(AgentCommandNames.MediaNext));
        Assert.True(PcCommandHandler.Handles(AgentCommandNames.PowerShutdown));
        Assert.True(PcCommandHandler.Handles(AgentCommandNames.DisplaySetMode));
        Assert.True(PcCommandHandler.Handles(AgentCommandNames.SoundPlay));
        Assert.True(PcCommandHandler.Handles(AgentCommandNames.SoundStop));
        Assert.True(PcCommandHandler.Handles(AgentCommandNames.LevelsWatch));
        Assert.False(PcCommandHandler.Handles(AgentCommandNames.SetSelfMute));
        Assert.False(PcCommandHandler.Handles("audio"));
    }

    [Theory]
    [InlineData(-5, 0)]
    [InlineData(55, 55)]
    [InlineData(150, 100)]
    public async Task VolumeIsClamped(int requested, int applied)
    {
        var response = await Handler.HandleAsync(new AgentCommand("c1", AgentCommandNames.AudioSetVolume, Volume: requested));

        Assert.True(response.Ok);
        Assert.Equal("c1", response.Id);
        Assert.Equal(applied, Audio.Volume);
    }

    [Theory]
    [InlineData(AgentCommandNames.AudioSetVolume)]
    [InlineData(AgentCommandNames.AudioSetMute)]
    [InlineData(AgentCommandNames.AudioSetOutput)]
    [InlineData(AgentCommandNames.AudioSetSessionVolume)]
    [InlineData(AgentCommandNames.AudioSetSessionMute)]
    [InlineData("audio.unknown")]
    public async Task MissingFieldsAreABadRequest(string cmd)
    {
        var response = await Handler.HandleAsync(new AgentCommand("c1", cmd));

        Assert.False(response.Ok);
        Assert.Equal(AgentErrorCodes.BadRequest, response.Error!.Code);
    }

    [Fact]
    public async Task SwitchingOutputPassesTheDevice()
    {
        var response = await Handler.HandleAsync(new AgentCommand("c1", AgentCommandNames.AudioSetOutput, DeviceId: "{0.0.0.00000000}.{abc}"));

        Assert.True(response.Ok);
        Assert.Equal("{0.0.0.00000000}.{abc}", Audio.Output);
    }

    [Fact]
    public async Task AGoneOutputIsNotFound()
    {
        Audio.Refuse = new PcControlException(AgentErrorCodes.NotFound, "That output is no longer connected.");

        var response = await Handler.HandleAsync(new AgentCommand("c1", AgentCommandNames.AudioSetOutput, DeviceId: "gone"));

        Assert.False(response.Ok);
        Assert.Equal(AgentErrorCodes.NotFound, response.Error!.Code);
    }

    [Fact]
    public async Task AWindowsFailureIsAudioUnavailable()
    {
        Audio.Refuse = new System.Runtime.InteropServices.COMException("boom", unchecked((int)0x88890004));

        var response = await Handler.HandleAsync(new AgentCommand("c1", AgentCommandNames.AudioSetMute, Value: true));

        Assert.Equal(AgentErrorCodes.AudioUnavailable, response.Error!.Code);
    }

    [Fact]
    public async Task SessionsComeBackOnTheResponse()
    {
        var response = await Handler.HandleAsync(new AgentCommand("c1", AgentCommandNames.AudioGetSessions));

        Assert.True(response.Ok);
        Assert.Equal("spotify", Assert.Single(response.Sessions!).Id);
    }

    [Fact]
    public async Task MediaCommandsReachTheSession()
    {
        await Handler.HandleAsync(new AgentCommand("c1", AgentCommandNames.MediaPlayPause));
        await Handler.HandleAsync(new AgentCommand("c2", AgentCommandNames.MediaNext));
        await Handler.HandleAsync(new AgentCommand("c3", AgentCommandNames.MediaPrevious));

        Assert.Equal(new[] { "playPause", "next", "previous" }, Media.Calls);
    }

    [Fact]
    public async Task PowerCommandsReachWindows()
    {
        await Handler.HandleAsync(new AgentCommand("c1", AgentCommandNames.PowerLock));
        await Handler.HandleAsync(new AgentCommand("c2", AgentCommandNames.PowerRestart));
        var response = await Handler.HandleAsync(new AgentCommand("c3", AgentCommandNames.PowerShutdown));

        Assert.True(response.Ok);
        Assert.Equal(new[] { "lock", "restart", "shutdown" }, Power.Calls);
    }

    [Theory]
    [InlineData(DisplayModes.MainOnly)]
    [InlineData(DisplayModes.Both)]
    public async Task DisplayModesReachTheDisplay(string mode)
    {
        var response = await Handler.HandleAsync(new AgentCommand("c1", AgentCommandNames.DisplaySetMode, Mode: mode));

        Assert.True(response.Ok);
        Assert.Equal(mode, Display.Mode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("mirror")]
    public async Task AnUnknownDisplayModeIsABadRequest(string? mode)
    {
        var response = await Handler.HandleAsync(new AgentCommand("c1", AgentCommandNames.DisplaySetMode, Mode: mode));

        Assert.Equal(AgentErrorCodes.BadRequest, response.Error!.Code);
        Assert.Null(Display.Mode);
    }

    [Fact]
    public async Task AWindowsDisplayFailureIsDisplayUnavailable()
    {
        Display.Refuse = new System.ComponentModel.Win32Exception(87);

        var response = await Handler.HandleAsync(new AgentCommand("c1", AgentCommandNames.DisplaySetMode, Mode: DisplayModes.MainOnly));

        Assert.Equal(AgentErrorCodes.DisplayUnavailable, response.Error!.Code);
    }

    [Theory]
    [InlineData(SoundNames.Text)]
    [InlineData(SoundNames.Ring)]
    public async Task PhoneSoundsReachTheSpeakers(string sound)
    {
        var response = await Handler.HandleAsync(new AgentCommand("c1", AgentCommandNames.SoundPlay, Mode: sound));
        await Handler.HandleAsync(new AgentCommand("c2", AgentCommandNames.SoundStop));

        Assert.True(response.Ok);
        Assert.Equal(new[] { sound, "stop" }, Sound.Calls);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("beep")]
    public async Task AnUnknownSoundIsABadRequest(string? sound)
    {
        var response = await Handler.HandleAsync(new AgentCommand("c1", AgentCommandNames.SoundPlay, Mode: sound));

        Assert.Equal(AgentErrorCodes.BadRequest, response.Error!.Code);
        Assert.Empty(Sound.Calls);
    }

    [Fact]
    public async Task NothingPlayingIsMediaUnavailable()
    {
        Media.Refuse = new PcControlException(AgentErrorCodes.MediaUnavailable, "Nothing is playing on the PC.");

        var response = await Handler.HandleAsync(new AgentCommand("c1", AgentCommandNames.MediaNext));

        Assert.Equal(AgentErrorCodes.MediaUnavailable, response.Error!.Code);
    }

    private sealed class FakeAudio : IAudioControl
    {
        public int? Volume { get; private set; }

        public string? Output { get; private set; }

        public Exception? Refuse { get; set; }

        public void SetVolume(int volume)
        {
            Check();
            Volume = volume;
        }

        public void SetMute(bool mute) => Check();

        public void SetDefaultOutput(string deviceId)
        {
            Check();
            Output = deviceId;
        }

        public IReadOnlyList<AudioSessionDto> GetSessions() => new[] { new AudioSessionDto("spotify", "Spotify", 50, false, true) };

        public void SetSessionVolume(string sessionId, int volume) => Check();

        public void SetSessionMute(string sessionId, bool mute) => Check();

        private void Check()
        {
            if (Refuse != null)
            {
                throw Refuse;
            }
        }
    }

    private sealed class FakePower : IPowerControl
    {
        public List<string> Calls { get; } = new();

        public void Lock() => Calls.Add("lock");

        public void Restart() => Calls.Add("restart");

        public void ShutDown() => Calls.Add("shutdown");
    }

    private sealed class FakeDisplay : IDisplayControl
    {
        public string? Mode { get; private set; }

        public Exception? Refuse { get; set; }

        public void SetMode(string mode)
        {
            if (Refuse != null)
            {
                throw Refuse;
            }

            Mode = mode;
        }
    }

    private sealed class FakeSound : ISoundControl
    {
        public List<string> Calls { get; } = new();

        public void Play(string name) => Calls.Add(name);

        public void Stop() => Calls.Add("stop");
    }

    private sealed class FakeMedia : IMediaControl
    {
        public List<string> Calls { get; } = new();

        public Exception? Refuse { get; set; }

        public Task PlayPauseAsync() => Record("playPause");

        public Task NextAsync() => Record("next");

        public Task PreviousAsync() => Record("previous");

        private Task Record(string call)
        {
            if (Refuse != null)
            {
                throw Refuse;
            }

            Calls.Add(call);
            return Task.CompletedTask;
        }
    }
}

/// <summary>
/// Which monitor is the second one.
/// </summary>
public class DisplayServiceTests
{
    [Theory]
    [InlineData("24G1WG4", "24G1WG4", true)]
    [InlineData("24G1WG4", "24g1", true)]
    [InlineData("XV240Y X1", "24G1WG4", false)]
    [InlineData("24G1WG4", "", false)]
    [InlineData("24G1WG4", "  ", false)]
    [InlineData(null, "24G1WG4", false)]
    public void TheSecondMonitorIsMatchedByName(string? name, string configured, bool isSecond)
    {
        Assert.Equal(isSecond, DisplayService.IsSecond(name, configured));
    }
}
