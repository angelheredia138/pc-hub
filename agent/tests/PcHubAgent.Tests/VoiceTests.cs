using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PcHubAgent.Configuration;
using PcHubAgent.Local;
using PcHubAgent.Models;
using PcHubAgent.Voice;

namespace PcHubAgent.Tests;

/// <summary>
/// Bobo's ears without a mic: the rolling buffer, when a command ends, finding the
/// command around his name, the app allowlist, and "clip that".
/// </summary>
public sealed class VoiceTests
{
    private const int Rate = 16000;

    [Fact]
    public void RingKeepsTheNewestSamplesInOrder()
    {
        var ring = new AudioRing(5);
        ring.Write(new short[] { 1, 2, 3 });
        Assert.Equal(new short[] { 1, 2, 3 }, ring.Last(10));

        ring.Write(new short[] { 4, 5, 6, 7 });
        Assert.Equal(5, ring.Length);
        Assert.Equal(new short[] { 3, 4, 5, 6, 7 }, ring.Last(5));
        Assert.Equal(new short[] { 6, 7 }, ring.Last(2));

        ring.Write(new short[] { 8, 9, 10, 11, 12, 13 });
        Assert.Equal(new short[] { 9, 10, 11, 12, 13 }, ring.Last(5));

        ring.Clear();
        Assert.Empty(ring.Last(3));
    }

    [Fact]
    public void CommandEndsAfterAShortQuietFollowingSpeech()
    {
        var endpoint = NewEndpoint();
        endpoint.Add(Noise(2000, 60)); // learn the room
        endpoint.Begin();

        Assert.False(endpoint.Add(Noise(300, 60))); // a breath before talking
        Assert.False(endpoint.Add(Noise(1000, 3000))); // "pause the music"
        Assert.False(endpoint.Add(Noise(500, 60)));
        Assert.True(endpoint.Add(Noise(400, 60))); // 0.9 s of quiet in all
        Assert.True(endpoint.HeardAnySpeech);
    }

    [Fact]
    public void CommandEndsWhenNothingIsSaid()
    {
        var endpoint = NewEndpoint();
        endpoint.Add(Noise(1000, 60));
        endpoint.Begin();

        Assert.False(endpoint.Add(Noise(2900, 60)));
        Assert.True(endpoint.Add(Noise(200, 60)));
        Assert.False(endpoint.HeardAnySpeech);
    }

    [Fact]
    public void TheChimeAloneDoesNotEndTheCommandBeforeItStarts()
    {
        var endpoint = NewEndpoint();
        endpoint.Add(Noise(1000, 60));
        endpoint.Begin(echo: TimeSpan.FromMilliseconds(900));

        Assert.False(endpoint.Add(Noise(800, 3000))); // the chime, heard by a desk mic
        Assert.False(endpoint.Add(Noise(1000, 60))); // waiting for the chime to finish
        Assert.False(endpoint.Add(Noise(800, 3000))); // "pause"
        Assert.False(endpoint.Add(Noise(700, 60)));
        Assert.True(endpoint.Add(Noise(200, 60)));
    }

    [Fact]
    public void ACommandSaidOverTheChimeStillEnds()
    {
        var endpoint = NewEndpoint();
        endpoint.Add(Noise(1000, 60));
        endpoint.Begin(echo: TimeSpan.FromMilliseconds(900));

        Assert.False(endpoint.Add(Noise(600, 3000))); // "pause", over the chime
        Assert.False(endpoint.Add(Noise(1000, 60)));
        Assert.True(endpoint.Add(Noise(300, 60))); // a longer quiet than usual (1.2 s), then done
        Assert.True(endpoint.HeardAnySpeech);
    }

    [Fact]
    public void FindsSpeechBeforeTheName()
    {
        var quiet = Noise(2000, 60);
        var talk = Noise(2000, 60).Concat(Noise(300, 3000)).Concat(Noise(1000, 60)).ToArray();

        Assert.False(SpeechEndpoint.HasSpeech(quiet, 0, quiet.Length, Rate, 250));
        Assert.True(SpeechEndpoint.HasSpeech(talk, 0, talk.Length, Rate, 250));
        Assert.False(SpeechEndpoint.HasSpeech(talk, 0, Rate * 2, Rate, 250)); // only up to before the talking
        Assert.False(SpeechEndpoint.HasSpeech(talk, 0, -5, Rate, 250));
    }

    [Theory]
    [InlineData("Play.", "play")]
    [InlineData("Max the song volume.", "max the song volume")]
    [InlineData("What's playing?", "what's playing")]
    [InlineData("[BLANK_AUDIO]", "")]
    [InlineData("", "")]
    public void TheWholeTranscriptIsTheCommandWhenTheNameWasLeftOut(string transcript, string command)
    {
        Assert.Equal(command, BoboPhrase.Command(transcript));
    }

    [Fact]
    public void LongCommandIsCutAtTheCap()
    {
        var endpoint = NewEndpoint();
        endpoint.Add(Noise(1000, 60));
        endpoint.Begin();

        Assert.False(endpoint.Add(Noise(5900, 3000)));
        Assert.True(endpoint.Add(Noise(200, 3000)));
    }

    [Fact]
    public void NoiseFloorFollowsTheRoomButNotTalking()
    {
        var endpoint = NewEndpoint();
        endpoint.Add(Noise(3000, 400));
        var room = endpoint.Floor;
        Assert.InRange(room, 300, 450);

        endpoint.Add(Noise(500, 4000)); // someone talks while Bobo is idle
        Assert.InRange(endpoint.Floor, room, room * 1.6);
    }

    [Theory]
    [InlineData("Bobo, pause the music.", "pause the music")]
    [InlineData(" Bobo pause the music", "pause the music")]
    [InlineData("Hey Bobo, um, can you turn the volume up?", "can you turn the volume up")]
    [InlineData("Clip that, Bobo.", "clip that")]
    [InlineData("Nice shot. Clip that, Bobo!", "clip that")]
    [InlineData("That was close. Bobo, mute Discord.", "mute discord")]
    [InlineData("Bobo. Skip this song.", "skip this song")]
    [InlineData("Bo-bo, what's my phone battery?", "what's my phone battery")]
    [InlineData("Bobo, set the song volume to 40%.", "set the song volume to 40%")]
    [InlineData("[BLANK_AUDIO] Bobo, open Valorant.", "open valorant")]
    [InlineData("Can you open YouTube? Bobo.", "can you open youtube")]
    [InlineData("Bobo.", "")]
    [InlineData("Bobo, thank you.", "")]
    [InlineData("Bobo, pause. Bobo.", "")]
    [InlineData("Bobo, pause. Bobo, play.", "play")]
    public void FindsTheCommandAroundTheName(string transcript, string command)
    {
        Assert.Equal(command, BoboPhrase.Extract(transcript));
    }

    [Theory]
    [InlineData("")]
    [InlineData("[BLANK_AUDIO]")]
    [InlineData("Let's go, go, go!")]
    [InlineData("I want boba tea.")]
    [InlineData("Bobby, pause the music.")]
    public void NoNameIsAFalseWake(string transcript)
    {
        Assert.Null(BoboPhrase.Extract(transcript));
    }

    [Fact]
    public void OpensOnlyAllowlistedApps()
    {
        var launcher = new FakeLauncher();
        var handler = NewVoiceHandler(launcher, new FakeVoice());

        var ok = handler.Handle(new AgentCommand("1", AgentCommandNames.AppsOpen, Mode: "VALORANT"));
        Assert.True(ok.Ok);
        Assert.Equal(@"C:\Riot Games\Riot Client\RiotClientServices.exe", launcher.Opened.Single().Path);

        var refused = handler.Handle(new AgentCommand("2", AgentCommandNames.AppsOpen, Mode: "cmd.exe /c del"));
        Assert.False(refused.Ok);
        Assert.Equal(AgentErrorCodes.NotFound, refused.Error!.Code);
        Assert.Single(launcher.Opened);
    }

    [Fact]
    public void TurnsListeningOnAndOff()
    {
        var voice = new FakeVoice();
        var handler = NewVoiceHandler(new FakeLauncher(), voice);

        Assert.True(handler.Handle(new AgentCommand("1", AgentCommandNames.VoiceSetEnabled, Value: false)).Ok);
        Assert.False(voice.Enabled);
        Assert.False(handler.Handle(new AgentCommand("2", AgentCommandNames.VoiceSetEnabled)).Ok);
    }

    [Fact]
    public void ClosesAnAppOrSaysItIsntRunning()
    {
        var launcher = new FakeLauncher();
        var handler = NewVoiceHandler(launcher, new FakeVoice());

        Assert.True(handler.Handle(new AgentCommand("1", AgentCommandNames.AppsClose, Mode: "valorant")).Ok);
        Assert.Equal("Valorant", launcher.Closed.Single().Label);

        launcher.Running = 0;
        var notRunning = handler.Handle(new AgentCommand("2", AgentCommandNames.AppsClose, Mode: "valorant"));
        Assert.Equal(AgentErrorCodes.NotFound, notRunning.Error!.Code);
        Assert.False(handler.Handle(new AgentCommand("3", AgentCommandNames.AppsClose, Mode: "explorer")).Ok);
    }

    [Fact]
    public void SaysTextWhenHisVoiceIsInstalled()
    {
        var speaker = new FakeSpeaker();
        var handler = NewVoiceHandler(new FakeLauncher(), new FakeVoice(), speaker);

        Assert.True(handler.Handle(new AgentCommand("1", AgentCommandNames.VoiceSay, Text: "Your phone is at 62%")).Ok);
        Assert.Equal(["Your phone is at 62%"], speaker.Said);
        Assert.Equal(AgentErrorCodes.BadRequest, handler.Handle(new AgentCommand("2", AgentCommandNames.VoiceSay)).Error!.Code);

        speaker.IsAvailable = false;
        Assert.Equal(AgentErrorCodes.SpeechUnavailable, handler.Handle(new AgentCommand("3", AgentCommandNames.VoiceSay, Text: "Hi")).Error!.Code);
        Assert.Equal(AgentErrorCodes.SpeechUnavailable, NewVoiceHandler(new FakeLauncher(), new FakeVoice())
            .Handle(new AgentCommand("4", AgentCommandNames.VoiceSay, Text: "Hi")).Error!.Code);
    }

    [Theory]
    [InlineData("Your phone is at 62%", "Your phone is at 62 percent")]
    [InlineData("I couldn't find \"qwerty\" on Spotify", "I couldn't find qwerty on Spotify")]
    [InlineData("It's 21° out", "It's 21 degrees out")]
    [InlineData("Rock & roll 🎸", "Rock and roll")]
    public void CleansWhatHeSays(string text, string said) => Assert.Equal(said, BoboSpeaker.Clean(text));

    [Fact]
    public void ClosingASiteClosesTheBrowserTabInFront()
    {
        var launcher = new FakeLauncher();
        var handler = NewVoiceHandler(launcher, new FakeVoice());

        Assert.True(handler.Handle(new AgentCommand("1", AgentCommandNames.AppsClose, Mode: "youtube")).Ok);
        Assert.Equal(1, launcher.TabsClosed);
        Assert.Empty(launcher.Closed);

        launcher.BrowserInFront = false;
        Assert.False(handler.Handle(new AgentCommand("2", AgentCommandNames.BrowserCloseTab)).Ok);
        Assert.Equal(1, launcher.TabsClosed);
    }

    [Fact]
    public void ListensOnceForAnAnswer()
    {
        var voice = new FakeVoice();
        var handler = NewVoiceHandler(new FakeLauncher(), voice);

        Assert.True(handler.Handle(new AgentCommand("1", AgentCommandNames.VoiceListen, Mode: "abc")).Ok);
        Assert.Equal(["abc"], voice.Listens);
        Assert.False(handler.Handle(new AgentCommand("2", AgentCommandNames.VoiceListen)).Ok);

        voice.MicOpen = false;
        Assert.False(handler.Handle(new AgentCommand("3", AgentCommandNames.VoiceListen, Mode: "def")).Ok);
    }

    [Fact]
    public async Task ClipThatAsksGamingAutomationToSave()
    {
        var clips = new FakeClipCommands();
        var handler = new ClipCommandHandler(clips, NullLogger<ClipCommandHandler>.Instance);

        var response = await handler.HandleAsync(new AgentCommand("1", AgentCommandNames.ClipsSave), CancellationToken.None);

        Assert.True(response.Ok);
        Assert.Equal(("save", string.Empty, (bool?)null), clips.Sent.Single());

        clips.Answer = "GamingAutomation isn't running on the PC.";
        var refused = await handler.HandleAsync(new AgentCommand("2", AgentCommandNames.ClipsSave), CancellationToken.None);
        Assert.Equal(AgentErrorCodes.ClipsUnavailable, refused.Error!.Code);
    }

    private static SpeechEndpoint NewEndpoint() =>
        new(Rate, TimeSpan.FromSeconds(3), TimeSpan.FromMilliseconds(800), TimeSpan.FromSeconds(6));

    /// <summary>Random noise of roughly the given RMS, <paramref name="ms"/> long.</summary>
    private static short[] Noise(int ms, int rms)
    {
        var random = new Random(ms + rms);
        var samples = new short[Rate * ms / 1000];
        var peak = rms * Math.Sqrt(3);
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = (short)((random.NextDouble() * 2 - 1) * peak);
        }

        return samples;
    }

    private static VoiceCommandHandler NewVoiceHandler(IAppLauncher launcher, IVoiceControl voice, IBoboSpeaker? speaker = null)
    {
        var options = new VoiceOptions();
        options.Apps["valorant"] = new VoiceApp
        {
            Label = "Valorant",
            Path = @"C:\Riot Games\Riot Client\RiotClientServices.exe",
            Arguments = "--launch-product=valorant --launch-patchline=live"
        };
        options.Apps["youtube"] = new VoiceApp { Label = "YouTube", Url = "https://www.youtube.com" };
        return new VoiceCommandHandler(voice, launcher, Options.Create(options), NullLogger<VoiceCommandHandler>.Instance, speaker);
    }

    private sealed class FakeLauncher : IAppLauncher
    {
        public List<VoiceApp> Opened { get; } = new();

        public void Open(VoiceApp app) => Opened.Add(app);

        public List<VoiceApp> Closed { get; } = new();

        public int Running { get; set; } = 1;

        public bool BrowserInFront { get; set; } = true;

        public int TabsClosed { get; private set; }

        public int Close(VoiceApp app)
        {
            Closed.Add(app);
            return Running;
        }

        public bool CloseBrowserTab()
        {
            if (BrowserInFront)
            {
                TabsClosed++;
            }

            return BrowserInFront;
        }
    }

    private sealed class FakeSpeaker : IBoboSpeaker
    {
        public bool IsAvailable { get; set; } = true;

        public List<string> Said { get; } = new();

        public void Say(string text, Action<bool>? done = null) => Said.Add(text);
    }

    private sealed class FakeVoice : IVoiceControl
    {
        public bool Enabled { get; private set; } = true;

        public void SetEnabled(bool enabled) => Enabled = enabled;

        public List<string> Listens { get; } = new();

        public bool MicOpen { get; set; } = true;

        public bool ListenOnce(string id)
        {
            Listens.Add(id);
            return MicOpen;
        }

        public void QuietFor(TimeSpan time)
        {
        }
    }

    private sealed class FakeClipCommands : IClipCommands
    {
        public List<(string Cmd, string Id, bool? Value)> Sent { get; } = new();

        public string? Answer { get; set; }

        public Task<string?> SendAsync(string cmd, string clipId, bool? value, CancellationToken cancellationToken)
        {
            Sent.Add((cmd, clipId, value));
            return Task.FromResult(Answer);
        }
    }
}
