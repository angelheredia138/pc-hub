using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using PcHub.Core.Configuration;
using PcHub.Core.Interfaces;
using PcHub.Core.Models;
using PcHub.Infrastructure.Discord;
using PcHub.Infrastructure.Services;
using PcHub.Infrastructure.Voice;
using Xunit;

namespace PcHub.Tests;

/// <summary>
/// What Bobo understands. Plain "volume" is always the PC's; Spotify's only when the words
/// say so; amounts as said, a bare up or down is 10.
/// </summary>
public class VoiceIntentParserTests
{
    private static readonly VoiceApp[] Apps =
    [
        new("valorant", "Valorant", ["val"]),
        new("youtube", "YouTube", []),
        new("firefox", "Firefox", ["browser"]),
        new("discord", "Discord", []),
        new("spotify", "Spotify", []),
        new("x", "X", ["twitter"]),
        new("cs2", "CS2", ["counter strike", "cs"])
    ];

    private static VoiceIntent Parse(string text) => VoiceIntentParser.Parse(text, Apps);

    [Theory]
    [InlineData("turn the volume up", VolumeTarget.Pc, VolumeMode.Up, 10)]
    [InlineData("can you turn the volume up", VolumeTarget.Pc, VolumeMode.Up, 10)]
    [InlineData("volume down", VolumeTarget.Pc, VolumeMode.Down, 10)]
    [InlineData("raise the volume by 20", VolumeTarget.Pc, VolumeMode.Up, 20)]
    [InlineData("lower the volume by twenty five", VolumeTarget.Pc, VolumeMode.Down, 25)]
    [InlineData("set the volume to 40", VolumeTarget.Pc, VolumeMode.Set, 40)]
    [InlineData("volume to forty percent", VolumeTarget.Pc, VolumeMode.Set, 40)]
    [InlineData("raise the volume of my computer by 15", VolumeTarget.Pc, VolumeMode.Up, 15)]
    [InlineData("make it louder", VolumeTarget.Pc, VolumeMode.Up, 10)]
    [InlineData("quieter", VolumeTarget.Pc, VolumeMode.Down, 10)]
    [InlineData("can you raise the song volume", VolumeTarget.Song, VolumeMode.Up, 10)]
    [InlineData("raise the volume of spotify by 30", VolumeTarget.Song, VolumeMode.Up, 30)]
    [InlineData("turn the music down", VolumeTarget.Song, VolumeMode.Down, 10)]
    [InlineData("song volume to 60", VolumeTarget.Song, VolumeMode.Set, 60)]
    [InlineData("volume to a hundred", VolumeTarget.Pc, VolumeMode.Set, 100)]
    [InlineData("max the volume", VolumeTarget.Pc, VolumeMode.Set, 100)]
    [InlineData("max the song volume", VolumeTarget.Song, VolumeMode.Set, 100)]
    [InlineData("Max the song volume.", VolumeTarget.Song, VolumeMode.Set, 100)]
    [InlineData("crank the music", VolumeTarget.Song, VolumeMode.Up, 10)]
    [InlineData("crank it", VolumeTarget.Pc, VolumeMode.Up, 10)]
    [InlineData("crank it all the way up", VolumeTarget.Pc, VolumeMode.Set, 100)]
    [InlineData("turn it all the way down", VolumeTarget.Pc, VolumeMode.Set, 0)]
    [InlineData("blast the music", VolumeTarget.Song, VolumeMode.Set, 100)]
    [InlineData("pump up the music", VolumeTarget.Song, VolumeMode.Up, 10)]
    [InlineData("turn up the music", VolumeTarget.Song, VolumeMode.Up, 10)]
    [InlineData("turn the song volume up by 20", VolumeTarget.Song, VolumeMode.Up, 20)]
    [InlineData("bring it down a bit", VolumeTarget.Pc, VolumeMode.Down, 10)]
    [InlineData("can you make the music quieter", VolumeTarget.Song, VolumeMode.Down, 10)]
    [InlineData("drop the volume by five", VolumeTarget.Pc, VolumeMode.Down, 5)]
    [InlineData("i want the spotify volume at 30", VolumeTarget.Song, VolumeMode.Set, 30)]
    [InlineData("half volume", VolumeTarget.Pc, VolumeMode.Set, 50)]
    [InlineData("music up", VolumeTarget.Song, VolumeMode.Up, 10)]
    [InlineData("song down", VolumeTarget.Song, VolumeMode.Down, 10)]
    [InlineData("set the music to 60 percent", VolumeTarget.Song, VolumeMode.Set, 60)]
    [InlineData("spotify to thirty", VolumeTarget.Song, VolumeMode.Set, 30)]
    [InlineData("can you please turn the music up a bit", VolumeTarget.Song, VolumeMode.Up, 10)]
    [InlineData("lower the song volume by fifteen", VolumeTarget.Song, VolumeMode.Down, 15)]
    [InlineData("volume 40", VolumeTarget.Pc, VolumeMode.Set, 40)]
    [InlineData("its too quiet turn it up", VolumeTarget.Pc, VolumeMode.Up, 10)]
    public void Volume(string text, VolumeTarget target, VolumeMode mode, int amount)
    {
        Assert.Equal(new VolumeIntent(target, mode, amount), Parse(text));
    }

    [Theory]
    [InlineData("pause", SpotifyAction.Pause)]
    [InlineData("paz", SpotifyAction.Pause)]
    [InlineData("pause the music", SpotifyAction.Pause)]
    [InlineData("stop the song", SpotifyAction.Pause)]
    [InlineData("play", SpotifyAction.Play)]
    [InlineData("resume the music", SpotifyAction.Play)]
    [InlineData("skip", SpotifyAction.Next)]
    [InlineData("next song", SpotifyAction.Next)]
    [InlineData("skip this song", SpotifyAction.Next)]
    [InlineData("previous song", SpotifyAction.Previous)]
    [InlineData("go back", SpotifyAction.Previous)]
    [InlineData("kill the music", SpotifyAction.Pause)]
    [InlineData("turn the music off", SpotifyAction.Pause)]
    [InlineData("turn off the music", SpotifyAction.Pause)]
    [InlineData("mute the music", SpotifyAction.Pause)]
    [InlineData("stop the music", SpotifyAction.Pause)]
    [InlineData("stop the song", SpotifyAction.Pause)]
    [InlineData("paws", SpotifyAction.Pause)]
    [InlineData("hit play", SpotifyAction.Play)]
    [InlineData("put some music on", SpotifyAction.Play)]
    [InlineData("start the music", SpotifyAction.Play)]
    [InlineData("keep playing", SpotifyAction.Play)]
    [InlineData("unmute the music", SpotifyAction.Play)]
    [InlineData("i dont like this song skip it", SpotifyAction.Next)]
    [InlineData("play a different song", SpotifyAction.Next)]
    [InlineData("switch songs", SpotifyAction.Next)]
    [InlineData("play the last song again", SpotifyAction.Previous)]
    [InlineData("restart the song", SpotifyAction.Previous)]
    [InlineData("play that again", SpotifyAction.Previous)]
    [InlineData("turn it off", SpotifyAction.Pause)]
    [InlineData("shush", SpotifyAction.Pause)]
    [InlineData("music on", SpotifyAction.Play)]
    [InlineData("resume", SpotifyAction.Play)]
    [InlineData("next", SpotifyAction.Next)]
    [InlineData("back", SpotifyAction.Previous)]
    public void Spotify(string text, SpotifyAction action)
    {
        Assert.Equal(new SpotifyIntent(action), Parse(text));
    }

    [Theory]
    [InlineData("mute me", true)]
    [InlineData("meet me", true)]
    [InlineData("mute", true)]
    [InlineData("unmute", false)]
    [InlineData("mute discord", true)]
    [InlineData("unmute my mic", false)]
    [InlineData("can you mute me on discord", true)]
    [InlineData("mute the sound on discord", true)]
    public void DiscordMute(string text, bool mute)
    {
        Assert.Equal(new DiscordMuteIntent(mute), Parse(text));
    }

    [Theory]
    [InlineData("deafen", true)]
    [InlineData("deafen me", true)]
    [InlineData("undeafen", false)]
    [InlineData("defen", true)]
    public void DiscordDeafen(string text, bool deafen)
    {
        Assert.Equal(new DiscordDeafenIntent(deafen), Parse(text));
    }

    [Theory]
    [InlineData("clip that")]
    [InlineData("clip it")]
    [InlineData("save that clip")]
    [InlineData("clip")]
    public void ClipThat(string text)
    {
        Assert.IsType<ClipThatIntent>(Parse(text));
    }

    [Theory]
    [InlineData("how many clips today")]
    [InlineData("how many clubs today")]
    [InlineData("how many clips did i save today")]
    public void ClipsToday(string text)
    {
        Assert.IsType<ClipsTodayIntent>(Parse(text));
    }

    [Theory]
    [InlineData("whats my phone battery")]
    [InlineData("What's my phone battery?")]
    [InlineData("is my phone charged")]
    [InlineData("how much battery does my phone have")]
    public void Battery(string text)
    {
        Assert.IsType<PhoneBatteryIntent>(Parse(text));
    }

    [Theory]
    [InlineData("texts from mom", "mom")]
    [InlineData("any texts from alex", "alex")]
    [InlineData("read messages from sam lee", "sam lee")]
    [InlineData("did mom text me", "mom")]
    [InlineData("any new texts", null)]
    [InlineData("read my texts", null)]
    public void Texts(string text, string? from)
    {
        Assert.Equal(new TextsIntent(from), Parse(text));
    }

    [Theory]
    [InlineData("open valorant", "valorant")]
    [InlineData("launch val", "valorant")]
    [InlineData("open youtube", "youtube")]
    [InlineData("can you open youtube", "youtube")]
    [InlineData("open you tube", "youtube")]
    [InlineData("pull up youtube.com", "youtube")]
    [InlineData("open the browser", "firefox")]
    [InlineData("hey can you fire up valorant for me", "valorant")]
    [InlineData("bring up youtube", "youtube")]
    [InlineData("pull up the browser", "firefox")]
    [InlineData("open discord", "discord")]
    [InlineData("launch spotify", "spotify")]
    [InlineData("open x", "x")]
    [InlineData("go to x.com", "x")]
    [InlineData("open twitter", "x")]
    [InlineData("open cs2", "cs2")]
    [InlineData("launch counter strike", "cs2")]
    [InlineData("open cs", "cs2")]
    public void OpenApp(string text, string key)
    {
        var intent = Assert.IsType<OpenAppIntent>(Parse(text));
        Assert.Equal(key, intent.Key);
    }

    [Fact]
    public void OpeningSomethingNotOnTheListIsSaidBack()
    {
        Assert.Equal(new OpenUnknownIntent("notepad"), Parse("open notepad"));
        Assert.Equal(new OpenUnknownIntent("xbox"), Parse("open xbox"));
        Assert.Equal(new OpenUnknownIntent("css"), Parse("open css"));
    }

    [Theory]
    [InlineData("go home", "home")]
    [InlineData("home", "home")]
    [InlineData("take me back to the home screen", "home")]
    [InlineData("go to settings", "settings")]
    [InlineData("open settings", "settings")]
    [InlineData("show me the settings page", "settings")]
    [InlineData("go to music", "music")]
    [InlineData("go to spotify", "music")]
    [InlineData("go to the player", "music")]
    public void GoesToAHubPage(string text, string page) => Assert.Equal(new NavigateIntent(page), Parse(text));

    [Theory]
    [InlineData("close firefox", "firefox")]
    [InlineData("close all firefox tabs", "firefox")]
    [InlineData("close the browser", "firefox")]
    [InlineData("quit valorant", "valorant")]
    [InlineData("exit out of valorant", "valorant")]
    [InlineData("close discord", "discord")]
    [InlineData("close spotify", "spotify")]
    [InlineData("close youtube", "youtube")]
    public void ClosesAnApp(string text, string key) => Assert.Equal(key, Assert.IsType<CloseAppIntent>(Parse(text)).Key);

    [Theory]
    [InlineData("close this tab")]
    [InlineData("close the tab")]
    [InlineData("close tab")]
    [InlineData("close the current tab")]
    public void ClosesTheTab(string text) => Assert.IsType<CloseTabIntent>(Parse(text));

    [Fact]
    public void ClosingSomethingNotOnTheListIsSaidBack() => Assert.Equal(new CloseUnknownIntent("notepad"), Parse("close notepad"));

    [Fact]
    public void OpenSpotifyIsStillTheApp() => Assert.Equal("spotify", Assert.IsType<OpenAppIntent>(Parse("open spotify")).Key);

    [Theory]
    [InlineData("play kendrick lamar", "kendrick lamar", null, false, null)]
    [InlineData("shuffle frank ocean", "frank ocean", null, true, null)]
    [InlineData("play something by drake", "drake", SpotifyItemKind.Artist, false, null)]
    [InlineData("play the artist sza", "sza", SpotifyItemKind.Artist, false, null)]
    [InlineData("play the album blonde", "blonde", SpotifyItemKind.Album, false, null)]
    [InlineData("shuffle the album blonde by frank ocean", "blonde", SpotifyItemKind.Album, true, "frank ocean")]
    [InlineData("play blonde album", "blonde", SpotifyItemKind.Album, false, null)]
    [InlineData("play my gym playlist", "gym", SpotifyItemKind.Playlist, false, null)]
    [InlineData("shuffle the playlist late night", "late night", SpotifyItemKind.Playlist, true, null)]
    [InlineData("play my chill", "chill", SpotifyItemKind.Playlist, false, null)]
    [InlineData("play the song nights", "nights", SpotifyItemKind.Track, false, null)]
    [InlineData("play nights by frank ocean", "nights", SpotifyItemKind.Track, false, "frank ocean")]
    [InlineData("put on some music by kanye", "kanye", SpotifyItemKind.Artist, false, null)]
    [InlineData("play kendrick on spotify", "kendrick", null, false, null)]
    public void PlaysSomethingFromSpotify(string text, string query, SpotifyItemKind? kind, bool shuffle, string? artist) =>
        Assert.Equal(new SpotifyPlayIntent(query, kind, shuffle, artist), Parse(text));

    [Theory]
    [InlineData("play")]
    [InlineData("play the music")]
    [InlineData("play some music")]
    [InlineData("play something")]
    [InlineData("play it")]
    public void PlainPlayStillResumes(string text) => Assert.Equal(new SpotifyIntent(SpotifyAction.Play), Parse(text));

    [Theory]
    [InlineData("what percent is my phone at")]
    [InlineData("what percent is my phone")]
    [InlineData("how many percent is my phone on")]
    [InlineData("phone percent")]
    public void PhoneAndPercentIsTheBattery(string text) => Assert.IsType<PhoneBatteryIntent>(Parse(text));

    [Theory]
    [InlineData("shuffle on", true)]
    [InlineData("shuffle", true)]
    [InlineData("turn on shuffle", true)]
    [InlineData("shuffle this playlist", true)]
    [InlineData("shuffle off", false)]
    [InlineData("stop shuffling", false)]
    [InlineData("turn off shuffle", false)]
    public void Shuffle(string text, bool on) => Assert.Equal(new ShuffleIntent(on), Parse(text));

    [Theory]
    [InlineData("repeat this song", "track")]
    [InlineData("repeat", "track")]
    [InlineData("put this on repeat", "track")]
    [InlineData("loop the playlist", "context")]
    [InlineData("repeat off", "off")]
    [InlineData("stop repeating", "off")]
    public void Repeat(string text, string mode) => Assert.Equal(new RepeatIntent(mode), Parse(text));

    [Theory]
    [InlineData("what playlist is this")]
    [InlineData("which playlist am i on")]
    [InlineData("what album is this")]
    public void WhatPlaylist(string text) => Assert.IsType<WhatContextIntent>(Parse(text));

    [Theory]
    [InlineData("kendrick", "Kendrick Lamar", 0.75)]
    [InlineData("frank ocean", "Frank Ocean", 1.0)]
    [InlineData("late nite", "Late Night", 0.75)]
    [InlineData("the gym", "Gym", 1.0)]
    [InlineData("blond", "Blonde", 0.75)]
    [InlineData("sza", "SZA", 1.0)]
    public void MatchesNamesForgivingly(string spoken, string name, double atLeast) =>
        Assert.True(SpotifyMatcher.Score(spoken, name) >= atLeast, $"{SpotifyMatcher.Score(spoken, name):0.00}");

    [Theory]
    [InlineData("gym", "Chill")]
    [InlineData("kendrick", "Drake")]
    [InlineData("blonde", "Channel Orange")]
    public void DoesNotMatchOtherNames(string spoken, string name) =>
        Assert.True(SpotifyMatcher.Score(spoken, name) < VoiceCommandRunner.FoundAt, $"{SpotifyMatcher.Score(spoken, name):0.00}");

    [Fact]
    public void DiscordAndSpotifyStillWorkWithoutOpen()
    {
        Assert.IsType<DiscordStatusIntent>(Parse("am i in a discord call"));
        Assert.Equal(new SpotifyIntent(SpotifyAction.Play), Parse("start the music"));
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("whats the weather", "whats the weather")]
    [InlineData("tell me a joke", "tell me a joke")]
    [InlineData("I'm gonna grab some water", "im gonna grab some water")]
    public void Unknown(string text, string said)
    {
        Assert.Equal(new UnknownIntent(said), Parse(text));
    }

    [Theory]
    [InlineData("switch to headphones", "headphones")]
    [InlineData("switch to my headphones", "headphones")]
    [InlineData("switch the audio over to the speakers", "speakers")]
    [InlineData("change the output to arctis", "arctis")]
    [InlineData("play it on the speakers", "speakers")]
    [InlineData("use my headset", "headset")]
    [InlineData("headphones", "headphones")]
    [InlineData("switch the headphones", "headphones")]
    [InlineData("switch to arctis", "arctis")]
    [InlineData("put the sound on the tv", "tv")]
    [InlineData("swap outputs", "")]
    public void SwitchOutput(string text, string spoken)
    {
        Assert.Equal(new SwitchOutputIntent(spoken), Parse(text));
    }

    [Theory]
    [InlineData("mute the pc", true)]
    [InlineData("mute the computer", true)]
    [InlineData("mute the sound", true)]
    [InlineData("mute the volume", true)]
    [InlineData("unmute the pc", false)]
    [InlineData("unmute everything", false)]
    public void PcMute(string text, bool mute)
    {
        Assert.Equal(new PcMuteIntent(mute), Parse(text));
    }

    [Theory]
    [InlineData("whats the volume", VolumeTarget.Pc)]
    [InlineData("what is the volume at", VolumeTarget.Pc)]
    [InlineData("how loud is it", VolumeTarget.Pc)]
    [InlineData("whats the song volume", VolumeTarget.Song)]
    [InlineData("volume", VolumeTarget.Pc)]
    public void VolumeQuestions(string text, VolumeTarget target)
    {
        Assert.Equal(new VolumeQueryIntent(target), Parse(text));
    }

    [Theory]
    [InlineData("whats playing", typeof(NowPlayingIntent))]
    [InlineData("what song is this", typeof(NowPlayingIntent))]
    [InlineData("who sings this", typeof(NowPlayingIntent))]
    [InlineData("what am i listening to", typeof(NowPlayingIntent))]
    [InlineData("what time is it", typeof(TimeIntent))]
    [InlineData("whats the time", typeof(TimeIntent))]
    [InlineData("time", typeof(TimeIntent))]
    [InlineData("whats the date", typeof(DateIntent))]
    [InlineData("what day is it", typeof(DateIntent))]
    [InlineData("whats todays date", typeof(DateIntent))]
    [InlineData("is discord ok", typeof(DiscordStatusIntent))]
    [InlineData("hows discord", typeof(DiscordStatusIntent))]
    [InlineData("whos in the call", typeof(DiscordStatusIntent))]
    [InlineData("lock the pc", typeof(LockIntent))]
    [InlineData("lock my computer", typeof(LockIntent))]
    public void Questions(string text, Type intent)
    {
        Assert.IsType(intent, Parse(text));
    }

    [Theory]
    [InlineData("turn off the second monitor", "mainOnly")]
    [InlineData("just the main screen", "mainOnly")]
    [InlineData("one monitor", "mainOnly")]
    [InlineData("turn the second screen on", "both")]
    [InlineData("both monitors", "both")]
    [InlineData("extend the displays", "both")]
    public void DisplayMode(string text, string mode)
    {
        Assert.Equal(new DisplayModeIntent(mode), Parse(text));
    }

    [Theory]
    [InlineData("shut down the pc")]
    [InlineData("restart the computer")]
    [InlineData("turn off the pc")]
    [InlineData("goodnight")]
    public void PowerIsUnderstood(string text)
    {
        Assert.IsType<PowerIntent>(Parse(text));
    }

    [Theory]
    [InlineData("yes", true)]
    [InlineData("Yeah.", true)]
    [InlineData("yep do it", true)]
    [InlineData("go ahead", true)]
    [InlineData("okay", true)]
    [InlineData("no", false)]
    [InlineData("Nope.", false)]
    [InlineData("nah dont", false)]
    [InlineData("wait", false)]
    [InlineData("never mind", false)]
    [InlineData("no wait yes", null)]
    [InlineData("what", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("yesterday", null)]
    [InlineData("nothing", null)]
    public void ReadsTheAnswer(string? text, bool? yes) => Assert.Equal(yes, VoiceIntentParser.ReadAnswer(text));

    [Theory]
    [InlineData("40", 40)]
    [InlineData("forty", 40)]
    [InlineData("forty five", 45)]
    [InlineData("a hundred", 100)]
    [InlineData("seven", 7)]
    [InlineData("nothing", null)]
    public void Numbers(string text, int? number)
    {
        Assert.Equal(number, VoiceIntentParser.ReadNumber(text));
    }
    [Theory]
    [InlineData("never mind")]
    [InlineData("nevermind")]
    [InlineData("cancel")]
    [InlineData("forget it")]
    [InlineData("nothing")]
    [InlineData("oh never mind turn it up")]
    public void CancelWordsCancel(string text) => Assert.IsType<CancelIntent>(Parse(text));

    [Theory]
    [InlineData("do not disturb")]
    [InlineData("dont disturb me")]
    [InlineData("stop listening")]
    [InlineData("turn off listening")]
    [InlineData("leave me alone")]
    public void DoNotDisturbWords(string text) => Assert.IsType<DoNotDisturbIntent>(Parse(text));

    [Theory]
    [InlineData("stop")]
    [InlineData("stop it")]
    [InlineData("okay stop")]
    public void BareStopIsLeftToTheRunner(string text) => Assert.IsType<StopIntent>(Parse(text));

    [Theory]
    [InlineData("half spotify", VolumeTarget.Song)]
    [InlineData("half the song volume", VolumeTarget.Song)]
    [InlineData("music at half", VolumeTarget.Song)]
    [InlineData("half volume", VolumeTarget.Pc)]
    public void HalfMeansFifty(string text, VolumeTarget target) =>
        Assert.Equal(new VolumeIntent(target, VolumeMode.Set, 50), Parse(text));

}


/// <summary>
/// Carrying out what Bobo heard, through the same services the screen uses.
/// </summary>
public class VoiceCommandRunnerTests
{
    private const string Instance = "agent-1";

    private readonly FakeSender Sender = new();
    private readonly AgentStateStore Store;
    private readonly Recorder<IDiscordService> Discord = Recorder<IDiscordService>.Create();
    private readonly Recorder<IPhoneNotificationHub> Phone = Recorder<IPhoneNotificationHub>.Create();
    private readonly Recorder<ISpotifyPlaybackService> Spotify = Recorder<ISpotifyPlaybackService>.Create();
    private readonly FakeToken Token = new();
    private readonly MemorySettings Settings = new();
    private readonly Recorder<ISpotifyPlaylistService> Playlists = Recorder<ISpotifyPlaylistService>.Create();
    private readonly Recorder<ISpotifyCatalogService> Catalog = Recorder<ISpotifyCatalogService>.Create();
    private readonly FakeTimeProvider Clock = new(new DateTimeOffset(2026, 12, 10, 20, 0, 0, TimeSpan.Zero));
    private readonly VoiceCommandRunner Runner;

    public VoiceCommandRunnerTests()
    {
        Clock.SetLocalTimeZone(TimeZoneInfo.Utc);
        var options = Options.Create(new DiscordAgentOptions { Enabled = true, AgentToken = new string('x', 32) });
        var pcOptions = Options.Create(new PcOptions());
        Store = new AgentStateStore(options, Clock, pcOptions);
        Store.SetLink(DiscordAgentLinkState.Connected);
        var pc = new PcService(Store, Sender, options, pcOptions, new NoWake(), new NoPower(), NullLogger<PcService>.Instance);
        Runner = new VoiceCommandRunner(
            Store, pc, Discord.Proxy, Phone.Proxy, Spotify.Proxy, Token, Settings, Playlists.Proxy, Catalog.Proxy,
            NullLogger<VoiceCommandRunner>.Instance, Clock);
    }

    private void Snapshot(int volume = 50, ClipsStateDto? clips = null, AudioOutputDto[]? outputs = null)
    {
        var audio = new AudioStateDto(outputs ?? Array.Empty<AudioOutputDto>(), volume, false);
        var bobo = new BoboStateDto(true, true, null, new[] { new BoboAppDto("valorant", "Valorant", new[] { "val" }) });
        Store.Apply(new SnapshotMessage(Instance, 1, new AgentStateDto(
            new AgentStatusDto("ready", null), null, null, null, null, Pc: new PcStateDto(audio, null, null, clips, bobo))));
    }

    [Fact]
    public async Task DoNotDisturbTurnsListeningOffAndKeepsItOff()
    {
        Snapshot();

        var reply = await Runner.RunAsync("do not disturb", CancellationToken.None);

        Assert.False(Settings.Saved.BoboVoice);
        Assert.Equal(AgentCommandNames.VoiceSetEnabled, Assert.Single(Sender.Sent).Cmd);
        Assert.True(reply.Ok);
    }

    private void MyPlaylists(params string[] names) =>
        Playlists.Returns(nameof(ISpotifyPlaylistService.GetUserPlaylistsAsync), Task.FromResult(new PlaylistListResponse
        {
            Playlists = names.Select((n, i) => new PlaylistSummary { Id = $"p{i}", Name = n }).ToList()
        }));

    private void SearchFinds(params SpotifyItem[] items) =>
        Catalog.Returns(nameof(ISpotifyCatalogService.SearchAsync), Task.FromResult<IReadOnlyList<SpotifyItem>>(items));

    private SpotifyItem Played() =>
        (SpotifyItem)Catalog.Calls.Single(c => c.Name == nameof(ISpotifyCatalogService.PlayItemAsync)).Args[1]!;

    [Fact]
    public async Task PlaysMyOwnPlaylistFirst()
    {
        MyPlaylists("Gym", "Late Night");
        SearchFinds(new SpotifyItem(SpotifyItemKind.Artist, "spotify:artist:x", "Late Night Band"));

        var reply = await Runner.RunAsync("play late nite", CancellationToken.None);

        Assert.Equal("spotify:playlist:p1", Played().Uri);
        Assert.Equal("Playing your Late Night playlist", reply.Text);
        Assert.DoesNotContain(Catalog.Calls, c => c.Name == nameof(ISpotifyCatalogService.SearchAsync));
    }

    [Fact]
    public async Task ShufflesAnArtistFromSearch()
    {
        MyPlaylists("Gym");
        SearchFinds(
            new SpotifyItem(SpotifyItemKind.Artist, "spotify:artist:k", "Kendrick Lamar"),
            new SpotifyItem(SpotifyItemKind.Track, "spotify:track:t", "Kendrick's Song", "Someone"));

        var reply = await Runner.RunAsync("shuffle kendrick", CancellationToken.None);

        Assert.Equal("spotify:artist:k", Played().Uri);
        var shuffle = Catalog.Calls.Single(c => c.Name == nameof(ISpotifyCatalogService.SetShuffleAsync));
        Assert.True((bool)shuffle.Args[1]!);
        Assert.True(Catalog.Calls.IndexOf(shuffle) < Catalog.Calls.FindIndex(c => c.Name == nameof(ISpotifyCatalogService.PlayItemAsync)));
        Assert.Equal("Shuffling Kendrick Lamar", reply.Text);
    }

    [Fact]
    public async Task AnAlbumBySomeoneSearchesForBoth()
    {
        SearchFinds(new SpotifyItem(SpotifyItemKind.Album, "spotify:album:b", "Blonde", "Frank Ocean"));

        var reply = await Runner.RunAsync("play the album blonde by frank ocean", CancellationToken.None);

        var search = Catalog.Calls.Single(c => c.Name == nameof(ISpotifyCatalogService.SearchAsync));
        Assert.Equal("album:blonde artist:frank ocean", search.Args[1]);
        Assert.Equal("Playing Blonde by Frank Ocean", reply.Text);
        Assert.DoesNotContain(Playlists.Calls, c => true);
    }

    [Fact]
    public async Task SaysSoWhenNothingMatches()
    {
        MyPlaylists("Gym");
        SearchFinds(new SpotifyItem(SpotifyItemKind.Artist, "spotify:artist:z", "Zzz Totally Else"));

        var reply = await Runner.RunAsync("play qwerty", CancellationToken.None);

        Assert.False(reply.Ok);
        Assert.DoesNotContain(Catalog.Calls, c => c.Name == nameof(ISpotifyCatalogService.PlayItemAsync));
    }

    [Fact]
    public async Task AMissingPlaylistIsSaidBack()
    {
        MyPlaylists("Gym");

        var reply = await Runner.RunAsync("play my study playlist", CancellationToken.None);

        Assert.Equal("No playlist called \"study\"", reply.Text);
        Assert.DoesNotContain(Catalog.Calls, c => c.Name == nameof(ISpotifyCatalogService.SearchAsync));
    }

    [Theory]
    [InlineData("what time is it", ReplyKind.Answer)]
    [InlineData("pause", ReplyKind.Done)]
    [InlineData("go home", ReplyKind.Done)]
    [InlineData("fly me to the moon", ReplyKind.NotUnderstood)]
    [InlineData("close the fridge", ReplyKind.Problem)]
    [InlineData("shut down the pc", ReplyKind.Question)]
    public async Task EachAnswerKnowsHowItIsGiven(string said, ReplyKind kind) =>
        Assert.Equal(kind, (await Runner.RunAsync(said, CancellationToken.None)).Kind);

    [Fact]
    public async Task NeverMindDoesNothing()
    {
        Snapshot();

        var reply = await Runner.RunAsync("never mind", CancellationToken.None);

        Assert.True(reply.Cancelled);
        Assert.Empty(Sender.Sent);
        Assert.Empty(Spotify.Calls);
    }

    [Fact]
    public async Task BareStopCancelsWhenNothingPlays()
    {
        SnapshotMedia(playing: false);

        var reply = await Runner.RunAsync("stop", CancellationToken.None);

        Assert.True(reply.Cancelled);
        Assert.Empty(Spotify.Calls);
    }

    [Fact]
    public async Task BareStopPausesWhenMusicPlays()
    {
        SnapshotMedia(playing: true);

        var reply = await Runner.RunAsync("stop", CancellationToken.None);

        Assert.False(reply.Cancelled);
        Assert.Equal("Paused", reply.Text);
        Assert.Contains(Spotify.Calls, c => c.Name == nameof(ISpotifyPlaybackService.PauseAsync));
    }

    private void SnapshotMedia(bool playing)
    {
        var audio = new AudioStateDto(Array.Empty<AudioOutputDto>(), 50, false);
        var media = new MediaStateDto("Spotify", "Song", "Artist", null, playing, true, true, true, true, null);
        Store.Apply(new SnapshotMessage(Instance, 1, new AgentStateDto(
            new AgentStatusDto("ready", null), null, null, null, null, Pc: new PcStateDto(audio, media))));
    }

    [Fact]
    public async Task PlainVolumeMovesThePcByTen()
    {
        Snapshot(volume: 50);

        var reply = await Runner.RunAsync("turn the volume up", CancellationToken.None);

        var sent = Assert.Single(Sender.Sent);
        Assert.Equal(AgentCommandNames.AudioSetVolume, sent.Cmd);
        Assert.Equal(60, sent.Volume);
        Assert.Equal(new VoiceReply("PC volume 60%"), reply with { Texts = null, Intent = null });
        Assert.Equal("VolumeIntent { Target = Pc, Mode = Up, Amount = 10 }", reply.Intent);
    }

    [Fact]
    public async Task PcVolumeStopsAtTheEnds()
    {
        Snapshot(volume: 95);

        await Runner.RunAsync("raise the volume by 20", CancellationToken.None);

        Assert.Equal(100, Assert.Single(Sender.Sent).Volume);
    }

    [Fact]
    public async Task SongVolumeChangesSpotifysOwn()
    {
        Snapshot();
        Spotify.Returns(nameof(ISpotifyPlaybackService.GetPlaybackStateAsync), Task.FromResult<PlaybackStateResponse?>(
            new PlaybackStateResponse { Device = new DeviceResponse { Name = "PC", VolumePercent = 30 } }));

        var reply = await Runner.RunAsync("raise the song volume by 25", CancellationToken.None);

        Assert.Empty(Sender.Sent);
        var call = Assert.Single(Spotify.Calls, c => c.Name == nameof(ISpotifyPlaybackService.SetVolumeAsync));
        Assert.Equal(55, call.Args[1]);
        Assert.Equal("Song volume 55%", reply.Text);
    }

    [Fact]
    public async Task SpotifyWithoutASignInSaysSo()
    {
        Snapshot();
        Token.Value = null;

        var reply = await Runner.RunAsync("pause", CancellationToken.None);

        Assert.False(reply.Ok);
        Assert.Empty(Spotify.Calls);
    }

    [Fact]
    public async Task PauseUsesTheHubsToken()
    {
        Snapshot();

        var reply = await Runner.RunAsync("pause the music", CancellationToken.None);

        var call = Assert.Single(Spotify.Calls);
        Assert.Equal(nameof(ISpotifyPlaybackService.PauseAsync), call.Name);
        Assert.Equal("token", call.Args[0]);
        Assert.Equal("Paused", reply.Text);
    }

    [Fact]
    public async Task PlayWakesAnIdleSpotifyOnThePc()
    {
        Snapshot();
        Spotify.Returns(nameof(ISpotifyPlaybackService.PlayAsync), Task.FromException(
            new PcHub.Core.Exceptions.SpotifyApiException(System.Net.HttpStatusCode.NotFound, "No active device found", "NO_ACTIVE_DEVICE")));
        Spotify.Returns(nameof(ISpotifyPlaybackService.GetDevicesAsync), Task.FromResult(new DeviceListResponse
        {
            Devices = [new DeviceResponse { Id = "phone", Name = "iPhone", Type = "Smartphone" }, new DeviceResponse { Id = "pc", Name = "DESKTOP", Type = "Computer" }]
        }));

        var reply = await Runner.RunAsync("play", CancellationToken.None);

        var transfer = Assert.Single(Spotify.Calls, c => c.Name == nameof(ISpotifyPlaybackService.TransferPlaybackAsync));
        Assert.Equal("pc", transfer.Args[1]);
        Assert.Equal(true, transfer.Args[2]);
        Assert.Equal("Playing on DESKTOP", reply.Text);
    }

    [Fact]
    public async Task MuteGoesToDiscord()
    {
        Snapshot();

        var reply = await Runner.RunAsync("mute me", CancellationToken.None);

        var call = Assert.Single(Discord.Calls);
        Assert.Equal(nameof(IDiscordService.SetSelfMuteAsync), call.Name);
        Assert.Equal(true, call.Args[0]);
        Assert.Equal("Discord muted", reply.Text);
    }

    [Fact]
    public async Task ClipThatSavesTheReplay()
    {
        Snapshot();

        var reply = await Runner.RunAsync("clip that", CancellationToken.None);

        Assert.Equal(AgentCommandNames.ClipsSave, Assert.Single(Sender.Sent).Cmd);
        Assert.True(reply.Ok);
    }

    [Fact]
    public async Task AFailedCommandIsAnAnswerNotACrash()
    {
        Snapshot();
        Sender.Error = new AgentError(AgentErrorCodes.ClipsUnavailable, "OBS's replay buffer is off.");

        var reply = await Runner.RunAsync("clip that", CancellationToken.None);

        Assert.False(reply.Ok);
    }

    [Fact]
    public async Task OpenSendsTheAllowlistKey()
    {
        Snapshot();

        var reply = await Runner.RunAsync("launch val", CancellationToken.None);

        var sent = Assert.Single(Sender.Sent);
        Assert.Equal(AgentCommandNames.AppsOpen, sent.Cmd);
        Assert.Equal("valorant", sent.Mode);
        Assert.Equal("Opening Valorant", reply.Text);
    }

    [Fact]
    public async Task OpeningSomethingElseSendsNothing()
    {
        Snapshot();

        var reply = await Runner.RunAsync("open notepad", CancellationToken.None);

        Assert.Empty(Sender.Sent);
        Assert.False(reply.Ok);
    }

    [Fact]
    public async Task Battery()
    {
        Snapshot();
        Phone.Returns("get_" + nameof(IPhoneNotificationHub.Battery), (int?)62);

        Assert.Equal("Phone battery 62%", (await Runner.RunAsync("whats my phone battery", CancellationToken.None)).Text);
    }

    [Fact]
    public async Task TextsFromSomeoneShowsTheNewestThree()
    {
        Snapshot();
        var at = Clock.GetUtcNow();
        Phone.Returns(nameof(IPhoneNotificationHub.MissedTexts), (IReadOnlyList<MissedText>)new[]
        {
            new MissedText(1, "Mom", "one", at.AddMinutes(-5)),
            new MissedText(2, "Alex", "not mom", at.AddMinutes(-4)),
            new MissedText(3, "Mom", "two", at.AddMinutes(-3)),
            new MissedText(4, "Mom", "three", at.AddMinutes(-2)),
            new MissedText(5, "Mom", "four", at.AddMinutes(-1)),
            new MissedText(6, "Mom", "Missed call", at, Kind: PhoneNotificationKinds.MissedCall)
        });

        var reply = await Runner.RunAsync("texts from mom", CancellationToken.None);

        Assert.Equal("4 texts from Mom", reply.Text);
        Assert.Equal(new[] { "four", "three", "two" }, reply.Texts!.Select(t => t.Body));
    }

    [Fact]
    public async Task NoTextsIsStillAnAnswer()
    {
        Snapshot();
        Phone.Returns(nameof(IPhoneNotificationHub.MissedTexts), (IReadOnlyList<MissedText>)Array.Empty<MissedText>());

        var reply = await Runner.RunAsync("any new texts", CancellationToken.None);

        Assert.Equal("No new texts", reply.Text);
        Assert.Null(reply.Texts);
    }

    [Fact]
    public async Task ClipsTodayCountsOnlyToday()
    {
        var today = new DateTimeOffset(2026, 12, 10, 18, 0, 0, TimeSpan.Zero);
        Snapshot(clips: new ClipsStateDto(true, new[]
        {
            Clip("a", today), Clip("b", today.AddHours(-2)), Clip("c", today.AddDays(-1))
        }));

        Assert.Equal("2 clips today", (await Runner.RunAsync("how many clips today", CancellationToken.None)).Text);
    }

    [Fact]
    public async Task SwitchToHeadphonesSetsTheOutput()
    {
        Snapshot(outputs: Outputs);

        var reply = await Runner.RunAsync("switch to headphones", CancellationToken.None);

        var sent = Assert.Single(Sender.Sent);
        Assert.Equal(AgentCommandNames.AudioSetOutput, sent.Cmd);
        Assert.Equal("arctis", sent.DeviceId);
        Assert.Equal("Switched to Headphones", reply.Text);
    }

    [Fact]
    public async Task SwitchingToTheOutputInUseSendsNothing()
    {
        Snapshot(outputs: Outputs);

        var reply = await Runner.RunAsync("switch to the speakers", CancellationToken.None);

        Assert.Empty(Sender.Sent);
        Assert.Equal("Already on Speakers", reply.Text);
    }

    [Fact]
    public async Task AnUnknownOutputIsSaidBack()
    {
        Snapshot(outputs: Outputs);

        var reply = await Runner.RunAsync("switch to the kitchen", CancellationToken.None);

        Assert.Empty(Sender.Sent);
        Assert.False(reply.Ok);
        Assert.Equal("No output called \"kitchen\"", reply.Text);
    }

    [Theory]
    [InlineData("headphones", "arctis")]
    [InlineData("headset", "arctis")]
    [InlineData("arctis", "arctis")]
    [InlineData("speakers", "speakers")]
    [InlineData("monitor", "hdmi")]
    [InlineData("tv", "hdmi")]
    [InlineData("the fridge", null)]
    public void FindsAnOutputBySpokenName(string spoken, string? id)
    {
        var outputs = Outputs.Select(o => new PcAudioOutput { Id = o.Id, Name = o.Name, Label = o.Label, IsDefault = o.IsDefault }).ToList();

        Assert.Equal(id, VoiceCommandRunner.FindOutput(spoken, outputs)?.Id);
    }

    [Fact]
    public async Task TimeAndDateAreTheHubsLocalTime()
    {
        Snapshot();

        Assert.Equal("It's 8:00 PM", (await Runner.RunAsync("what time is it", CancellationToken.None)).Text);
        Assert.Equal("It's Thursday, December 10", (await Runner.RunAsync("whats the date", CancellationToken.None)).Text);
    }

    [Fact]
    public async Task VolumeQuestionSaysThePcsVolume()
    {
        Snapshot(volume: 35);

        Assert.Equal("PC volume 35%", (await Runner.RunAsync("whats the volume", CancellationToken.None)).Text);
        Assert.Empty(Sender.Sent);
    }

    [Fact]
    public async Task MuteThePcMutesItsSound()
    {
        Snapshot();

        var reply = await Runner.RunAsync("mute the pc", CancellationToken.None);

        var sent = Assert.Single(Sender.Sent);
        Assert.Equal(AgentCommandNames.AudioSetMute, sent.Cmd);
        Assert.Equal("PC muted", reply.Text);
        Assert.Empty(Discord.Calls);
    }

    [Theory]
    [InlineData("shut down the pc", ConfirmAction.ShutDown)]
    [InlineData("restart the computer", ConfirmAction.Restart)]
    [InlineData("goodnight", ConfirmAction.Goodnight)]
    [InlineData("lock the pc", ConfirmAction.Lock)]
    public async Task PowerAndLockAskFirst(string text, ConfirmAction action)
    {
        Snapshot();

        var reply = await Runner.RunAsync(text, CancellationToken.None);

        Assert.Empty(Sender.Sent);
        Assert.Equal(action, reply.Confirm);
        Assert.Contains("?", reply.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ConfirmAction.ShutDown, AgentCommandNames.PowerShutdown)]
    [InlineData(ConfirmAction.Restart, AgentCommandNames.PowerRestart)]
    [InlineData(ConfirmAction.Lock, AgentCommandNames.PowerLock)]
    public async Task AYesDoesIt(ConfirmAction action, string cmd)
    {
        Snapshot();

        var reply = await Runner.ConfirmAsync(action, "Yes.", CancellationToken.None);

        Assert.Equal(cmd, Assert.Single(Sender.Sent).Cmd);
        Assert.True(reply.Ok);
    }

    [Theory]
    [InlineData("no")]
    [InlineData("what")]
    [InlineData(null)]
    public async Task AnythingButAYesDoesNothing(string? answer)
    {
        Snapshot();

        var reply = await Runner.ConfirmAsync(ConfirmAction.ShutDown, answer, CancellationToken.None);

        Assert.Empty(Sender.Sent);
        Assert.Null(reply.Confirm);
    }

    [Fact]
    public async Task NothingPlayingIsStillAnAnswer()
    {
        Snapshot();

        var reply = await Runner.RunAsync("whats playing", CancellationToken.None);

        Assert.Equal("Nothing's playing", reply.Text);
    }

    [Fact]
    public async Task DiscordStatusSaysTheCall()
    {
        Snapshot();
        Discord.Returns(nameof(IDiscordService.GetStateAsync), Task.FromResult(new DiscordStateResponse
        {
            Agent = new DiscordAgentStatus { Link = DiscordAgentLinkState.Connected, Discord = DiscordClientState.Ready },
            SelfMute = true,
            Call = new DiscordCall
            {
                Name = "General",
                Participants = [new DiscordParticipant { IsSelf = true }, new DiscordParticipant(), new DiscordParticipant()]
            }
        }));

        var reply = await Runner.RunAsync("is discord ok", CancellationToken.None);

        Assert.Equal("In General with 2 others, muted", reply.Text);
    }

    [Fact]
    public async Task DiscordNotRunningIsSaid()
    {
        Snapshot();
        Discord.Returns(nameof(IDiscordService.GetStateAsync), Task.FromResult(new DiscordStateResponse
        {
            Agent = new DiscordAgentStatus { Link = DiscordAgentLinkState.Connected, Discord = DiscordClientState.NotRunning }
        }));

        var reply = await Runner.RunAsync("hows discord", CancellationToken.None);

        Assert.Equal("Discord isn't running.", reply.Text);
        Assert.False(reply.Ok);
    }

    private static readonly AudioOutputDto[] Outputs =
    [
        new("speakers", "Speakers (Realtek(R) Audio)", "Speakers", true),
        new("arctis", "Headset Earphone (Arctis Nova)", "Headphones", false),
        new("hdmi", "LG ULTRAGEAR (NVIDIA High Definition Audio)", null, false)
    ];

    [Theory]
    [InlineData("Mom", null, "mom", true)]
    [InlineData("Alex Smith", null, "alex", true)]
    [InlineData("Alex", null, "alex smith", true)]
    [InlineData("Sam", "Family", "family", true)]
    [InlineData("Sam", null, "mom", false)]
    public void WhoATextIsFrom(string title, string? group, string name, bool match)
    {
        Assert.Equal(match, VoiceCommandRunner.SentBy(new MissedText(1, title, "hi", DateTimeOffset.UnixEpoch, Group: group), name));
    }

    private static ClipDto Clip(string id, DateTimeOffset at) =>
        new(id, id + ".mp4", null, null, at, 1, false, ClipSaveStates.Saved, null, null, null);

    private sealed class MemorySettings : IHubSettingsStore
    {
        public HubSettings Saved { get; private set; } = new();

        public HubSettings Get() => Saved;

        public HubSettings Save(HubSettings settings) => Saved = settings;
    }

    private sealed class FakeToken : IHubSpotifyToken
    {
        public string? Value { get; set; } = "token";

        public Task<string?> GetAsync(CancellationToken cancellationToken) => Task.FromResult(Value);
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

    private sealed class NoWake : PcHub.Infrastructure.Pc.IWakeOnLan
    {
        public Task SendAsync(byte[] macAddress, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class NoPower : PcHub.Infrastructure.Pc.IHubPower
    {
        public Task PowerOffAsync() => Task.CompletedTask;
    }
}

/// <summary>
/// Bobo's moments on the screens, and the agent's voice section in the PC view.
/// </summary>
public class BoboStateTests
{
    private const string Instance = "agent-1";

    private static AgentStateStore Connected(BoboStateDto? bobo)
    {
        var store = new AgentStateStore(Options.Create(new DiscordAgentOptions { Enabled = true }));
        store.SetLink(DiscordAgentLinkState.Connected);
        store.Apply(new SnapshotMessage(Instance, 1, new AgentStateDto(
            new AgentStatusDto("ready", null), null, null, null, null, Pc: new PcStateDto(null, null, null, null, bobo))));
        return store;
    }

    [Fact]
    public void AnAgentThatCantListenHasNoBobo()
    {
        Assert.Null(Connected(null).GetPcState().Bobo);
    }

    [Fact]
    public void BoboEventsFoldIntoThePcView()
    {
        var store = Connected(new BoboStateDto(true, true, null, Array.Empty<BoboAppDto>()));

        var result = store.Apply(new BoboStateEvent(2, new BoboStateDto(false, false, null, Array.Empty<BoboAppDto>())));

        Assert.Equal(ApplyResult.Applied, result);
        var bobo = store.GetPcState().Bobo!;
        Assert.False(bobo.IsEnabled);
        Assert.False(bobo.IsListening);
    }

    [Fact]
    public void ADroppedLinkIsNeverListening()
    {
        var store = Connected(new BoboStateDto(true, true, null, Array.Empty<BoboAppDto>()));
        store.SetBoboMoment(new PcBoboMoment { Id = "1" });

        store.SetLink(DiscordAgentLinkState.Offline);

        var bobo = store.GetPcState().Bobo!;
        Assert.True(bobo.IsEnabled);
        Assert.False(bobo.IsListening);
        Assert.Null(bobo.Moment);
    }

    [Fact]
    public void OnlyTheMomentStillShowingIsCleared()
    {
        var store = Connected(new BoboStateDto(true, true, null, Array.Empty<BoboAppDto>()));
        var old = new PcBoboMoment { Id = "1" };
        var current = new PcBoboMoment { Id = "1", Phase = PcBoboPhases.Reply };
        store.SetBoboMoment(old);
        store.SetBoboMoment(current);

        store.ClearBoboMoment(old);
        Assert.Same(current, store.GetPcState().Bobo!.Moment);

        store.ClearBoboMoment(current);
        Assert.Null(store.GetPcState().Bobo!.Moment);
    }

    [Fact]
    public void VoiceEventsArePassedOnNotStored()
    {
        var store = Connected(null);
        BoboVoiceEvent? received = null;
        store.BoboVoiceReceived += v => received = v;

        store.ReceiveBoboVoice(new BoboVoiceEvent(0, BoboPhases.Heard, "m1", "pause"));

        Assert.Equal("pause", received!.Text);
        Assert.Null(store.GetPcState().Bobo);
    }

    [Fact]
    public void ListeningForBoboIsOnUnlessTurnedOff()
    {
        Assert.True(new HubSettings().BoboVoice);
        var json = System.Text.Json.JsonSerializer.Deserialize<HubSettings>("{}")!;
        Assert.True(json.BoboVoice);
    }
}

/// <summary>
/// A stand-in for an interface that records each call and returns what it was told to,
/// or a completed task / default.
/// </summary>
public class Recorder<T> : DispatchProxy
    where T : class
{
    private readonly Dictionary<string, object?> Results = new();

    /// <summary>Calls made, in order.</summary>
    public List<(string Name, object?[] Args)> Calls { get; } = new();

    /// <summary>The stand-in.</summary>
    public T Proxy { get; private set; } = null!;

    /// <summary>Makes one.</summary>
    public static Recorder<T> Create()
    {
        var proxy = DispatchProxy.Create<T, Recorder<T>>();
        var recorder = (Recorder<T>)(object)proxy;
        recorder.Proxy = proxy;
        return recorder;
    }

    /// <summary>What a method (or "get_Property") returns.</summary>
    public void Returns(string name, object? value) => Results[name] = value;

    /// <inheritdoc />
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        var name = targetMethod!.Name;
        if (!name.StartsWith("get_", StringComparison.Ordinal))
        {
            Calls.Add((name, args ?? Array.Empty<object?>()));
        }

        if (Results.TryGetValue(name, out var value))
        {
            return value;
        }

        var type = targetMethod.ReturnType;
        if (type == typeof(Task))
        {
            return Task.CompletedTask;
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Task<>))
        {
            var inner = type.GetGenericArguments()[0];
            return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(inner)
                .Invoke(null, new[] { inner.IsValueType ? Activator.CreateInstance(inner) : null });
        }

        return type.IsValueType && type != typeof(void) ? Activator.CreateInstance(type) : null;
    }
}

/// <summary>
/// The voice history on the Pi: heard text, what it was understood as, and the answer.
/// </summary>
public sealed class VoiceHistoryTests : IDisposable
{
    private readonly string Folder = Path.Combine(Path.GetTempPath(), "pchub-voice-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(Folder))
        {
            Directory.Delete(Folder, recursive: true);
        }
    }

    [Fact]
    public void KeepsWhatWasSaidAndTheAnswer()
    {
        var history = new VoiceHistory(Path.Combine(Folder, VoiceHistory.FileName), NullLogger<VoiceHistory>.Instance);

        history.Add(new VoiceHistoryEntry(DateTimeOffset.UnixEpoch, "max the song volume", "VolumeIntent", "Song volume 100%", true));
        history.Add(new VoiceHistoryEntry(DateTimeOffset.UnixEpoch, null, "Missed", BoboVoiceService.MissedReply, false));

        var read = new VoiceHistory(Path.Combine(Folder, VoiceHistory.FileName), NullLogger<VoiceHistory>.Instance).Read();
        Assert.Equal(2, read.Count);
        Assert.Equal("max the song volume", read[0].Heard);
        Assert.Null(read[1].Heard);
        Assert.False(read[1].Ok);
    }

    [Fact]
    public void KeepsOnlyTheNewest()
    {
        var history = new VoiceHistory(Path.Combine(Folder, VoiceHistory.FileName), NullLogger<VoiceHistory>.Instance);

        for (var i = 0; i < VoiceHistory.Keep * 2; i++)
        {
            history.Add(new VoiceHistoryEntry(DateTimeOffset.UnixEpoch, $"say {i}", "UnknownIntent", "?", false));
        }

        var read = history.Read();
        Assert.InRange(read.Count, VoiceHistory.Keep, VoiceHistory.Keep * 6 / 5);
        Assert.Equal($"say {(VoiceHistory.Keep * 2) - 1}", read[^1].Heard);
    }
}
