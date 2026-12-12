using System.Text.RegularExpressions;

namespace PcHub.Infrastructure.Voice;

/// <summary>Something said to Bobo, understood.</summary>
public abstract record VoiceIntent;

/// <summary>Spotify: pause, play, skip or go back.</summary>
/// <param name="Action">What to do.</param>
public sealed record SpotifyIntent(SpotifyAction Action) : VoiceIntent;

/// <summary>A volume change.</summary>
/// <param name="Target">The PC's master volume, or Spotify's own (only when the words say so).</param>
/// <param name="Mode">Up, down, or to a level.</param>
/// <param name="Amount">How much for up/down; the level for <see cref="VolumeMode.Set"/>.</param>
public sealed record VolumeIntent(VolumeTarget Target, VolumeMode Mode, int Amount) : VoiceIntent;

/// <summary>"What's the volume?"</summary>
/// <param name="Target">The PC's, or Spotify's when the words say so.</param>
public sealed record VolumeQueryIntent(VolumeTarget Target) : VoiceIntent;

/// <summary>Mute or unmute the PC's sound (not Discord).</summary>
/// <param name="Mute">True to mute.</param>
public sealed record PcMuteIntent(bool Mute) : VoiceIntent;

/// <summary>Switch the PC's sound to another output: "switch to headphones".</summary>
/// <param name="Spoken">The output as said ("headphones", "the speakers"); empty when none was named.</param>
public sealed record SwitchOutputIntent(string Spoken) : VoiceIntent;

/// <summary>Discord self mute or unmute.</summary>
/// <param name="Mute">True to mute.</param>
public sealed record DiscordMuteIntent(bool Mute) : VoiceIntent;

/// <summary>Discord self deafen or undeafen.</summary>
/// <param name="Deafen">True to deafen.</param>
public sealed record DiscordDeafenIntent(bool Deafen) : VoiceIntent;

/// <summary>"Is Discord OK?": its connection, and the call you're in.</summary>
public sealed record DiscordStatusIntent : VoiceIntent;

/// <summary>The phone's battery.</summary>
public sealed record PhoneBatteryIntent : VoiceIntent;

/// <summary>Unread texts, from someone or anyone.</summary>
/// <param name="From">The name as said, or null for any.</param>
public sealed record TextsIntent(string? From) : VoiceIntent;

/// <summary>How many clips were saved today.</summary>
public sealed record ClipsTodayIntent : VoiceIntent;

/// <summary>"Clip that": save OBS's replay now.</summary>
public sealed record ClipThatIntent : VoiceIntent;

/// <summary>What's playing on the PC.</summary>
public sealed record NowPlayingIntent : VoiceIntent;

/// <summary>The time.</summary>
public sealed record TimeIntent : VoiceIntent;

/// <summary>Today's date.</summary>
public sealed record DateIntent : VoiceIntent;

/// <summary>Both monitors, or the main one only.</summary>
/// <param name="Mode"><c>both</c> or <c>mainOnly</c>.</param>
public sealed record DisplayModeIntent(string Mode) : VoiceIntent;

/// <summary>Lock the PC.</summary>
public sealed record LockIntent : VoiceIntent;

/// <summary>Shut down, restart or goodnight: understood, but never done by voice.</summary>
/// <param name="What">What was asked, as said.</param>
public sealed record PowerIntent(string What) : VoiceIntent;

/// <summary>Open an allowlisted app or site.</summary>
/// <param name="Key">Its allowlist key.</param>
/// <param name="Label">How to say it.</param>
public sealed record OpenAppIntent(string Key, string Label) : VoiceIntent;

/// <summary>"Open …" something that isn't on the allowlist.</summary>
/// <param name="What">What was asked for.</param>
public sealed record OpenUnknownIntent(string What) : VoiceIntent;

/// <summary>Not understood; <paramref name="Text"/> is empty when only the name was said.</summary>
/// <param name="Text">What was heard.</param>
public sealed record UnknownIntent(string Text) : VoiceIntent;

/// <summary>
/// "Play Kendrick", "shuffle the album Blonde", "play my gym playlist", "play Nights by
/// Frank Ocean": something to find on Spotify (the user's playlists first) and play.
/// </summary>
/// <param name="Query">What to find.</param>
/// <param name="Kind">What it is, when the words said so; null to find out.</param>
/// <param name="Shuffle">"Shuffle …": shuffle it.</param>
/// <param name="Artist">"… by X": whose it is.</param>
public sealed record SpotifyPlayIntent(string Query, PcHub.Core.Interfaces.SpotifyItemKind? Kind, bool Shuffle, string? Artist = null) : VoiceIntent;

/// <summary>"Shuffle on", "stop shuffling".</summary>
public sealed record ShuffleIntent(bool On) : VoiceIntent;

/// <summary>"Repeat this song" (<c>track</c>), "repeat the playlist" (<c>context</c>), "repeat off" (<c>off</c>).</summary>
public sealed record RepeatIntent(string Mode) : VoiceIntent;

/// <summary>"What playlist is this?"</summary>
public sealed record WhatContextIntent : VoiceIntent;

/// <summary>"Close Firefox", "close all Firefox tabs": an allowlisted app, closed whole.</summary>
public sealed record CloseAppIntent(string Key, string Label) : VoiceIntent;

/// <summary>"Close notepad": something not on the list, said back.</summary>
public sealed record CloseUnknownIntent(string What) : VoiceIntent;

/// <summary>"Close this tab": the browser tab in front.</summary>
public sealed record CloseTabIntent : VoiceIntent;

/// <summary>"Go home", "go to settings": a page of the hub itself (<c>home</c>, <c>settings</c> or <c>music</c>).</summary>
public sealed record NavigateIntent(string Page) : VoiceIntent;

/// <summary>"Do not disturb": stop listening until it's turned back on in Settings.</summary>
public sealed record DoNotDisturbIntent : VoiceIntent;

/// <summary>"Never mind", "cancel": end the moment and do nothing.</summary>
public sealed record CancelIntent : VoiceIntent;

/// <summary>
/// A bare "stop": pauses the music when something plays, otherwise cancels (the
/// developer's rule: with nothing playing, "I'm not trying to talk to it").
/// </summary>
public sealed record StopIntent : VoiceIntent;

/// <summary>Spotify actions.</summary>
public enum SpotifyAction
{
    /// <summary>Pause.</summary>
    Pause,

    /// <summary>Play or resume.</summary>
    Play,

    /// <summary>Next track.</summary>
    Next,

    /// <summary>Previous track.</summary>
    Previous
}

/// <summary>Whose volume.</summary>
public enum VolumeTarget
{
    /// <summary>The PC's master volume: what plain "volume" means.</summary>
    Pc,

    /// <summary>Spotify's own volume: only when "song", "Spotify" or "music" is said.</summary>
    Song
}

/// <summary>How the volume changes.</summary>
public enum VolumeMode
{
    /// <summary>Up by the amount.</summary>
    Up,

    /// <summary>Down by the amount.</summary>
    Down,

    /// <summary>To the amount.</summary>
    Set
}

/// <summary>An allowlisted app as the parser matches it.</summary>
/// <param name="Key">The allowlist key.</param>
/// <param name="Label">Its name.</param>
/// <param name="Aliases">Other ways of saying it.</param>
public sealed record VoiceApp(string Key, string Label, IReadOnlyList<string> Aliases);

/// <summary>
/// Turns what was said to Bobo (his name already taken out) into one
/// <see cref="VoiceIntent"/>, by keywords rather than grammar:
/// <list type="number">
/// <item>Find the <b>action word</b> anywhere in the sentence. Each action has a table of
/// ways to say it ("max", "crank", "kill the music"); the first action in
/// <see cref="Actions"/> with a match wins, so the order settles overlaps.</item>
/// <item>Then read that action's <b>specifics</b> from the rest: song/Spotify/music means
/// Spotify, otherwise the PC; "by N"; "to N"; the output; the app.</item>
/// </list>
/// Plain "volume" is always the PC's (the developer's rule). "Play" only ever means music.
/// </summary>
public static partial class VoiceIntentParser
{
    /// <summary>How far a bare "up" or "down" moves a volume.</summary>
    public const int DefaultStep = 10;

    /// <summary>What Bobo can do, in the order a sentence is tried against them.</summary>
    private enum Act
    {
        DoNotDisturb,
        Cancel,
        Stop,
        ClipThat,
        Undeafen,
        Deafen,
        Unmute,
        Mute,
        Time,
        Date,
        NowPlaying,
        VolumeQuery,
        Battery,
        Texts,
        Clips,
        Discord,
        Display,
        Power,
        Lock,
        Output,
        Volume,
        Open,
        Previous,
        Next,
        Pause,
        Play
    }

    // Ways to say each action. Each entry is a phrase (or a small regex) matched as whole
    // words anywhere in the sentence. Text is lower case, apostrophes dropped ("whats").
    private static readonly (Act Act, Regex Words)[] Actions =
    [
        (Act.DoNotDisturb, Words(
            @"do ?n?t disturb", "do not disturb", "dnd", @"(?:stop|quit) listening", "turn off listening",
            @"turn (?:your )?listening off", "leave me alone")),
        (Act.Cancel, Words(
            @"never ?mind", "cancel", "forget it", "forget about it", "^nothing$", "^no$",
            "^nope$", "not you", "wasnt talking to you", "not talking to you", "^ignore (?:that|me)$")),
        (Act.Stop, Words(@"^(?:stop|stop it|stop that|ok stop|okay stop)$")),
        (Act.ClipThat, Words(
            @"clip (?:that|it|this)", @"save (?:that|this|it|a clip|the clip|a replay|the replay|replay)",
            "record that", "^clip$", @"clip the last \w+")),
        (Act.Undeafen, Words("undeafen", "un deafen")),
        (Act.Deafen, Words("deafen")),
        (Act.Unmute, Words("unmute", "un mute")),
        (Act.Mute, Words("mute")),
        (Act.Time, Words("what time", "the time", "time is it", "^time$")),
        (Act.Date, Words("what day", "the date", "todays date", "what date", "^date$", "date is it", "day is it", "date today")),
        (Act.NowPlaying, Words(
            "whats playing", "what is playing", "what song", "which song", @"song is (?:this|that|playing|on)",
            @"whats (?:this|that) song", @"what is (?:this|that) song", @"who (?:is|sings) (?:this|that)",
            @"whos (?:this|singing)", "what am i listening to", @"name of (?:this|the) song", "now playing")),
        (Act.VolumeQuery, Words(
            @"whats (?:the |my )?(?:\w+ )?volume", @"what is (?:the |my )?(?:\w+ )?volume", "how loud", "what volume",
            "volume at$")),
        (Act.Battery, Words("battery", "charge", "charged")),
        (Act.Texts, Words("texts?", "texted", "messages?", "messaged")),
        (Act.Clips, Words("clips", "how many clip")),
        (Act.Discord, Words("discord", "in a call", "in call", "the call")),
        (Act.Display, Words(
            @"(?:second|other|side|2nd) (?:monitor|screen|display)s?", @"(?:both|two|2) (?:monitors|screens|displays)",
            @"(?:one|single|main) (?:monitor|screen|display)", "main only", @"extend (?:the )?(?:screens?|monitors?|displays?)")),
        (Act.Power, Words(
            @"shut ?down", @"restart(?! (?:the |this |that )?(?:song|track|music))", "reboot", @"good ?night",
            @"turn off (?:the |my )?(?:pc|computer)", @"turn (?:the |my )?(?:pc|computer) off", "power off")),
        (Act.Lock, Words("lock")),
        (Act.Output, Words(
            "switch", "swap", "output",
            @"change (?:the )?(?:audio|sound|device|speakers?|headphones|headset)",
            @"(?:use|through|over|on) (?:the |my )?(?:headphones|headset|speakers|earbuds|buds|earphones)",
            "^(?:the |my )?(?:headphones|headset|speakers|earbuds|earphones)$",
            @"(?:put|move|send) (?:it|the sound|the audio|sound|audio) (?:on|to)")),
        (Act.Volume, Words(
            "volume", "louder", "quieter", "softer", "raise", "increase", "higher", "crank", "boost", "pump", "bump",
            "blast", "lower", "decrease", "reduce", "max", "maximum", "half", @"turn (?:\w+ ){0,4}(?:up|down)",
            @"bring (?:it|that|the \w+(?: \w+)?) (?:up|down)", @"(?:up|down) the (?:\w+ )?(?:volume|music|sound|song|spotify)",
            @"drop (?:it|the \w+)", @"(?:music|song|spotify|sound|it) (?:up|down)",
            @"set (?:the |my )?(?:\w+ )?(?:volume|music|song|spotify|sound)", @"(?:music|song|spotify|sound) (?:to|at) \w+")),
        (Act.Open, Words("open", "launch", "run", "go to", "pull up", "bring up", "load", "fire up", "boot up", "start")),
        (Act.Previous, Words(
            "previous", "go back", @"last (?:song|track)", "back a song", "play the last", "rewind", "^back$",
            @"play (?:that|it|this) again", @"restart (?:the |this |that )?(?:song|track)", "replay", "one back")),
        (Act.Next, Words(
            "skip", "next", @"another (?:song|track)", @"different (?:song|track)", @"change (?:the )?(?:song|track)",
            @"new (?:song|track)", @"switch (?:the )?songs?")),
        (Act.Pause, Words(
            "pause", "stop", @"kill (?:it|the music|the song|spotify|the sound)", @"turn (?:it|the music|the song|spotify) off",
            @"turn off (?:the )?(?:music|song|spotify)", @"hold (?:the )?music", "shush", @"shut (?:it|that|the music) off")),
        (Act.Play, Words(
            "play", "resume", "unpause", "continue", @"start (?:the |some )?(?:music|song|spotify)", "music on",
            @"put (?:on )?some music", @"turn on (?:the )?(?:music|song|spotify)", @"turn (?:the )?(?:music|song|spotify) on",
            "hit play", "keep playing"))
    ];

    /// <summary>
    /// Understands a command.
    /// </summary>
    /// <param name="command">What was said, without Bobo's name.</param>
    /// <param name="apps">What "open …" may start.</param>
    /// <returns>The intent; <see cref="UnknownIntent"/> when it isn't one of Bobo's.</returns>
    public static VoiceIntent Parse(string? command, IReadOnlyList<VoiceApp> apps)
    {
        var text = Normalize(command);
        if (text.Length == 0)
        {
            return new UnknownIntent(string.Empty);
        }

        // "Go home", "go to Spotify": the hub's own pages, before "go to …" opens an app.
        // "Open" only means a hub page for settings: "open Spotify" is the app.
        if (HubPage().Match(text) is { Success: true } page
            && (!text.StartsWith("open ", StringComparison.Ordinal) || page.Groups["page"].Value.StartsWith("setting", StringComparison.Ordinal)))
        {
            var name = page.Groups["page"].Value;
            return new NavigateIntent(
                name.StartsWith("setting", StringComparison.Ordinal) ? "settings"
                : name is "home" or "main" or "start" ? "home"
                : "music");
        }

        // "Close this tab"; "close Firefox", "close all Firefox tabs", "quit Valorant".
        if (CloseTab().IsMatch(text))
        {
            return new CloseTabIntent();
        }

        if (CloseVerb().Match(text) is { Success: true } close)
        {
            var what = CloseFiller().Replace(text[(close.Index + close.Length)..], " ").Trim();
            if (what.Length > 0)
            {
                return FindApp(what, apps) is { } closing
                    ? new CloseAppIntent(closing.Key, closing.Label)
                    : new CloseUnknownIntent(what);
            }
        }

        // "Open Discord", "launch Spotify": an allowlisted name after an open word wins over
        // the action its name would otherwise mean (Discord's status, Spotify's music).
        if (OpenVerb().Match(text) is { Success: true } verb
            && FindApp(LeadingThe().Replace(text[(verb.Index + verb.Length)..].Trim(), string.Empty).Trim(), apps) is { } named)
        {
            return new OpenAppIntent(named.Key, named.Label);
        }

        // "What percent is my phone at": the phone and a percent, in any order, is its battery.
        if (PhonePercent().IsMatch(text))
        {
            return new PhoneBatteryIntent();
        }

        if (SpotifyExtras(text) is { } spotifyIntent)
        {
            return spotifyIntent;
        }

        foreach (var (act, words) in Actions)
        {
            if (words.Match(text) is { Success: true } match && Read(act, text, match, apps) is { } intent)
            {
                return intent;
            }
        }

        return new UnknownIntent(text);
    }

    /// <summary>
    /// Shuffle, repeat, "what playlist is this", and "play / shuffle" + something to find.
    /// Null for the rest, including "play", "play the music", "play that again", "play a
    /// different song" and "play it on the speakers", which the action table already knows.
    /// </summary>
    private static VoiceIntent? SpotifyExtras(string text)
    {
        if (ShuffleOff().IsMatch(text))
        {
            return new ShuffleIntent(false);
        }

        if (ShuffleOn().IsMatch(text))
        {
            return new ShuffleIntent(true);
        }

        if (RepeatOff().IsMatch(text))
        {
            return new RepeatIntent("off");
        }

        if (RepeatContext().IsMatch(text))
        {
            return new RepeatIntent("context");
        }

        if (RepeatTrack().IsMatch(text))
        {
            return new RepeatIntent("track");
        }

        if (WhatContext().IsMatch(text))
        {
            return new WhatContextIntent();
        }

        if (PlayThing().Match(text) is not { Success: true } play
            || Actions.Any(a => a.Act is Act.Previous or Act.Next or Act.Output or Act.Volume && a.Words.IsMatch(text)))
        {
            return null;
        }

        var shuffle = play.Groups["verb"].Value == "shuffle";
        var rest = PlayTrailing().Replace(play.Groups["rest"].Value, string.Empty).Trim();
        if (rest.Length == 0 || NotAThing().IsMatch(rest))
        {
            return shuffle ? new ShuffleIntent(true) : null;
        }

        static string Q(Match m) => m.Groups["q"].Value.Trim();
        static string? A(Match m) => m.Groups["a"].Success && m.Groups["a"].Value.Trim().Length > 0 ? m.Groups["a"].Value.Trim() : null;
        return rest switch
        {
            _ when ByArtistOnly().Match(rest) is { Success: true } m => new SpotifyPlayIntent(Q(m), PcHub.Core.Interfaces.SpotifyItemKind.Artist, shuffle),
            _ when NamedArtist().Match(rest) is { Success: true } m => new SpotifyPlayIntent(Q(m), PcHub.Core.Interfaces.SpotifyItemKind.Artist, shuffle),
            _ when AlbumFirst().Match(rest) is { Success: true } m => new SpotifyPlayIntent(Q(m), PcHub.Core.Interfaces.SpotifyItemKind.Album, shuffle, A(m)),
            _ when AlbumLast().Match(rest) is { Success: true } m => new SpotifyPlayIntent(Q(m), PcHub.Core.Interfaces.SpotifyItemKind.Album, shuffle, A(m)),
            _ when PlaylistNamed().Match(rest) is { Success: true } m => new SpotifyPlayIntent(Q(m), PcHub.Core.Interfaces.SpotifyItemKind.Playlist, shuffle),
            _ when SongNamed().Match(rest) is { Success: true } m => new SpotifyPlayIntent(Q(m), PcHub.Core.Interfaces.SpotifyItemKind.Track, shuffle, A(m)),
            _ when SongBy().Match(rest) is { Success: true } m => new SpotifyPlayIntent(Q(m), PcHub.Core.Interfaces.SpotifyItemKind.Track, shuffle, A(m)),
            _ when MyThing().Match(rest) is { Success: true } m => new SpotifyPlayIntent(Q(m), PcHub.Core.Interfaces.SpotifyItemKind.Playlist, shuffle),
            _ => new SpotifyPlayIntent(rest, null, shuffle)
        };
    }

    /// <summary>
    /// Reads the answer to "Are you sure?": true for a yes, false for a no, null when it's
    /// neither or both ("no wait, yes"), which counts as no.
    /// </summary>
    /// <param name="answer">What was said.</param>
    /// <returns>The answer, or null.</returns>
    public static bool? ReadAnswer(string? answer)
    {
        var text = Normalize(answer);
        var yes = YesWords().IsMatch(text);
        var no = NoWords().IsMatch(text);
        return yes == no ? null : yes;
    }

    /// <summary>
    /// Reads a number said as digits or words: "40", "forty", "forty five", "a hundred".
    /// </summary>
    /// <param name="text">The words.</param>
    /// <returns>The number, or null.</returns>
    public static int? ReadNumber(string text)
    {
        var digits = Digits().Match(text);
        if (digits.Success)
        {
            return int.Parse(digits.Value, System.Globalization.CultureInfo.InvariantCulture);
        }

        int? total = null;
        foreach (var word in text.Replace("a hundred", "one hundred", StringComparison.Ordinal).Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (NumberWords.TryGetValue(word, out var value))
            {
                total = value == 100 ? Math.Max(total ?? 1, 1) * 100 : (total ?? 0) + value;
            }
            else if (total != null && word is not "and")
            {
                break;
            }
        }

        return total;
    }

    /// <summary>The specifics of one action; null to let the next action try.</summary>
    private static VoiceIntent? Read(Act act, string text, Match match, IReadOnlyList<VoiceApp> apps)
    {
        var song = SongWords().IsMatch(text);
        switch (act)
        {
            case Act.DoNotDisturb:
                return new DoNotDisturbIntent();
            case Act.Cancel:
                return new CancelIntent();
            case Act.Stop:
                return new StopIntent();
            case Act.ClipThat:
                return new ClipThatIntent();
            case Act.Undeafen:
                return new DiscordDeafenIntent(false);
            case Act.Deafen:
                return new DiscordDeafenIntent(true);
            case Act.Unmute:
            case Act.Mute:
                return Mute(act == Act.Mute, text, song);
            case Act.Time:
                return new TimeIntent();
            case Act.Date:
                return new DateIntent();
            case Act.NowPlaying:
                return new NowPlayingIntent();
            case Act.VolumeQuery:
                return new VolumeQueryIntent(song ? VolumeTarget.Song : VolumeTarget.Pc);
            case Act.Battery:
                return new PhoneBatteryIntent();
            case Act.Texts:
                return Texts(text);
            case Act.Clips:
                return new ClipsTodayIntent();
            case Act.Discord:
                return new DiscordStatusIntent();
            case Act.Display:
                return new DisplayModeIntent(MainOnlyWords().IsMatch(text) && !BothWords().IsMatch(text) ? "mainOnly" : "both");
            case Act.Power:
                return new PowerIntent(match.Value);
            case Act.Lock:
                return new LockIntent();
            case Act.Output:
                return Output(text, song);
            case Act.Volume:
                return Volume(text, song);
            case Act.Open:
                return Open(text, match, apps, song);
            case Act.Previous:
                return new SpotifyIntent(SpotifyAction.Previous);
            case Act.Next:
                return new SpotifyIntent(SpotifyAction.Next);
            case Act.Pause:
                return new SpotifyIntent(SpotifyAction.Pause);
            case Act.Play:
                return new SpotifyIntent(SpotifyAction.Play);
            default:
                return null;
        }
    }

    /// <summary>"Mute me" is Discord; "mute the PC" the PC's sound; "mute the music" pauses it.</summary>
    private static VoiceIntent Mute(bool mute, string text, bool song)
    {
        if (text.Contains("discord", StringComparison.Ordinal))
        {
            return new DiscordMuteIntent(mute);
        }

        if (PcWords().IsMatch(text))
        {
            return new PcMuteIntent(mute);
        }

        return song
            ? new SpotifyIntent(mute ? SpotifyAction.Pause : SpotifyAction.Play)
            : new DiscordMuteIntent(mute);
    }

    private static VoiceIntent Texts(string text)
    {
        if (TextsFrom().Match(text) is { Success: true } from)
        {
            return new TextsIntent(CleanName(from.Groups["name"].Value));
        }

        if (DidText().Match(text) is { Success: true } did)
        {
            return new TextsIntent(CleanName(did.Groups["name"].Value));
        }

        return new TextsIntent(null);
    }

    private static VoiceIntent Output(string text, bool song)
    {
        // "Switch songs" is a skip, not an output.
        if (song && !DeviceWords().IsMatch(text))
        {
            return new SpotifyIntent(SpotifyAction.Next);
        }

        var spoken = OutputName().Match(text) is { Success: true } named ? named.Groups["name"].Value : string.Empty;
        spoken = string.Join(' ', spoken.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => !OutputFiller.Contains(w)));
        if (spoken.Length == 0 && DeviceWords().Match(text) is { Success: true } device)
        {
            spoken = device.Value;
        }

        return new SwitchOutputIntent(spoken);
    }

    private static VoiceIntent? Volume(string text, bool song)
    {
        var target = song ? VolumeTarget.Song : VolumeTarget.Pc;
        var down = DownWords().IsMatch(text);
        if (SetTo().Match(text) is { Success: true } set && ReadNumber(set.Groups["n"].Value) is { } level)
        {
            return new VolumeIntent(target, VolumeMode.Set, Math.Clamp(level, 0, 100));
        }

        if (AllTheWay().IsMatch(text))
        {
            return new VolumeIntent(target, VolumeMode.Set, down ? 0 : 100);
        }

        if (MaxWords().IsMatch(text))
        {
            return new VolumeIntent(target, VolumeMode.Set, 100);
        }

        if (Half().IsMatch(text))
        {
            return new VolumeIntent(target, VolumeMode.Set, 50);
        }

        var by = By().Match(text) is { Success: true } byMatch ? ReadNumber(byMatch.Groups["n"].Value) : null;
        var step = Math.Clamp(by ?? DefaultStep, 1, 100);
        if (down)
        {
            return new VolumeIntent(target, VolumeMode.Down, step);
        }

        if (UpWords().IsMatch(text))
        {
            return new VolumeIntent(target, VolumeMode.Up, step);
        }

        // "Volume 40", "volume forty"; plain "volume" asks what it is.
        return ReadNumber(text) is { } bare
            ? new VolumeIntent(target, VolumeMode.Set, Math.Clamp(bare, 0, 100))
            : new VolumeQueryIntent(target);
    }

    private static VoiceIntent? Open(string text, Match verb, IReadOnlyList<VoiceApp> apps, bool song)
    {
        var what = text[(verb.Index + verb.Length)..].Trim();
        what = LeadingThe().Replace(what, string.Empty).Trim();
        if (what.Length == 0)
        {
            return null;
        }

        if (FindApp(what, apps) is { } app)
        {
            return new OpenAppIntent(app.Key, app.Label);
        }

        // "Start the music": play only ever means music, and so does starting it.
        return song ? new SpotifyIntent(SpotifyAction.Play) : new OpenUnknownIntent(what);
    }

    private static VoiceApp? FindApp(string what, IReadOnlyList<VoiceApp> apps)
    {
        var wanted = Squash(what);
        if (wanted.Length == 0)
        {
            return null;
        }

        foreach (var app in apps)
        {
            var names = new[] { app.Key, app.Label }.Concat(app.Aliases).Select(Squash).Where(n => n.Length > 0);
            // A short name ("x", "cs") must be the whole thing, or "open xbox" would find X.
            if (names.Any(n => wanted == n || (n.Length > 2 && wanted.StartsWith(n, StringComparison.Ordinal))))
            {
                return app;
            }
        }

        return null;
    }

    /// <summary>Lower case letters and digits only: "You Tube" and "youtube.com" both read "youtube".</summary>
    private static string Squash(string value)
    {
        var squashed = new string(value.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        return squashed.EndsWith("com", StringComparison.Ordinal) && squashed.Length > 3 ? squashed[..^3] : squashed;
    }

    private static string? CleanName(string name)
    {
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w is not ("my" or "the" or "today" or "lately" or "recently" or "yet"))
            .ToList();
        return words.Count == 0 ? null : string.Join(' ', words);
    }

    private static string Normalize(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return string.Empty;
        }

        var text = command.ToLowerInvariant().Replace('-', ' ').Replace("'", string.Empty, StringComparison.Ordinal)
            .Replace("’", string.Empty, StringComparison.Ordinal);
        text = NotWord().Replace(text, " ");
        text = Polite().Replace($" {text} ", " ");
        text = Misheard().Replace(text, m => MisheardAs[m.Value.Trim()]);
        return string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>One regex for a list of phrases, each matched as whole words.</summary>
    private static Regex Words(params string[] phrases) =>
        new($"(?<![a-z0-9])(?:{string.Join('|', phrases)})(?![a-z0-9])", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Dictionary<string, int> NumberWords = new(StringComparer.Ordinal)
    {
        ["zero"] = 0, ["one"] = 1, ["two"] = 2, ["three"] = 3, ["four"] = 4, ["five"] = 5,
        ["six"] = 6, ["seven"] = 7, ["eight"] = 8, ["nine"] = 9, ["ten"] = 10, ["eleven"] = 11,
        ["twelve"] = 12, ["thirteen"] = 13, ["fourteen"] = 14, ["fifteen"] = 15, ["sixteen"] = 16,
        ["seventeen"] = 17, ["eighteen"] = 18, ["nineteen"] = 19, ["twenty"] = 20, ["thirty"] = 30,
        ["forty"] = 40, ["fourty"] = 40, ["fifty"] = 50, ["sixty"] = 60, ["seventy"] = 70,
        ["eighty"] = 80, ["ninety"] = 90, ["hundred"] = 100
    };

    // Words around an output's name that aren't the name: "switch the sound over to my headphones".
    private static readonly HashSet<string> OutputFiller = new(StringComparer.Ordinal)
    {
        "the", "my", "audio", "sound", "output", "device", "it", "over", "please", "now", "instead"
    };

    // What Whisper writes for short commands said fast: "Bobo, mute me" came out "meet me".
    private static readonly Dictionary<string, string> MisheardAs = new(StringComparer.Ordinal)
    {
        ["meet me"] = "mute me",
        ["paz"] = "pause",
        ["paws"] = "pause",
        ["clubs"] = "clips",
        ["defen"] = "deafen",
        ["undefen"] = "undeafen"
    };

    [GeneratedRegex(@"(?<= )(?:meet me|paz|paws|clubs|undefen|defen)(?= )")]
    private static partial Regex Misheard();

    [GeneratedRegex(@"[^a-z0-9% ]")]
    private static partial Regex NotWord();

    // Politeness and filler that carry no meaning: "can you please", "go ahead and".
    [GeneratedRegex(@" (?:can|could|would|will) you(?: please)?(?= )| please(?= )| for me(?= )| real quick(?= )| go ahead and(?= )| i (?:want|need) you to(?= )")]
    private static partial Regex Polite();

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    [GeneratedRegex(@"\b(?:song|songs|spotify|music|track)\b")]
    private static partial Regex SongWords();

    [GeneratedRegex(@"\b(?:pc|computer|sound|speakers|audio|everything|system|volume)\b")]
    private static partial Regex PcWords();

    [GeneratedRegex(@"\b(?:headphones|headphone|headset|earbuds|earphones|buds|speakers|speaker|monitor|tv)\b")]
    private static partial Regex DeviceWords();

    [GeneratedRegex(@"\b(?:to|on|through|use|onto)\s+(?<name>.+)$")]
    private static partial Regex OutputName();

    [GeneratedRegex(@"\b(?:off|disable|disconnect|kill|only|one|single|main|just)\b")]
    private static partial Regex MainOnlyWords();

    [GeneratedRegex(@"\b(?:both|two|2|on|extend|enable)\b")]
    private static partial Regex BothWords();

    [GeneratedRegex(@"\b(?:texts?|messages?) from (?<name>[a-z ]+)$")]
    private static partial Regex TextsFrom();

    [GeneratedRegex(@"\b(?:did|has) (?<name>[a-z ]+?) (?:texted|text|message|messaged) me\b")]
    private static partial Regex DidText();

    [GeneratedRegex(@"\b(?:louder|raise|increase|higher|crank|cranked|boost|pump|bump|up|more)\b")]
    private static partial Regex UpWords();

    [GeneratedRegex(@"\b(?:quieter|softer|lower|decrease|reduce|drop|down|less)\b")]
    private static partial Regex DownWords();

    [GeneratedRegex(@"\ball the way\b")]
    private static partial Regex AllTheWay();

    [GeneratedRegex(@"\b(?:max|maxed|maximum|full blast|blast|full volume|full)\b")]
    private static partial Regex MaxWords();

    [GeneratedRegex(@"(?<![a-z])(?:yes|yeah|yea|yep|yup|ya|sure|do it|go ahead|go for it|confirm|confirmed|ok|okay|affirmative|absolutely|correct|please do)(?![a-z])")]
    private static partial Regex YesWords();

    [GeneratedRegex(@"(?<![a-z])(?:no|nope|nah|dont|do not|cancel|never ?mind|stop|wait|negative|not now|hold on)(?![a-z])")]
    private static partial Regex NoWords();

    [GeneratedRegex(@"^(?:(?:go|take me|bring me|head|switch|get|jump)(?: back)? (?:to |back )?|back to |show (?:me )?|open )?(?:the |my )?(?<page>home|main|start|settings?|music|spotify|player|now playing|playback)(?: page| screen| tab)?$")]
    private static partial Regex HubPage();

    [GeneratedRegex(@"^(?:close|exit|shut)(?: out)? (?:of )?(?:this |the |that |my |current |the current )?(?:browser )?tab$")]
    private static partial Regex CloseTab();

    [GeneratedRegex(@"^(?:close|quit|exit|close out of|close out|exit out of)(?![a-z0-9])")]
    private static partial Regex CloseVerb();

    [GeneratedRegex(@"(?<![a-z0-9])(?:all|every|my|the|of|out|tabs?|windows?|game|app|application|please)(?![a-z0-9])")]
    private static partial Regex CloseFiller();

    [GeneratedRegex(@"\bphones?\b.*\bper ?cent|\bper ?cent\b.*\bphones?\b")]
    private static partial Regex PhonePercent();

    [GeneratedRegex(@"^(?:(?:turn |switch )?shuffle off|turn off (?:the )?shuffle|(?:stop|quit|no more|dont) shuffl\w*|(?:no|without) shuffle|unshuffle)$")]
    private static partial Regex ShuffleOff();

    [GeneratedRegex(@"^(?:(?:turn |switch |put )?shuffle(?: on)?|turn on (?:the )?shuffle|shuffle (?:it|this|that|the music|the songs|my music|this playlist|the playlist|this album|the album))$")]
    private static partial Regex ShuffleOn();

    [GeneratedRegex(@"^(?:stop (?:repeating|looping)(?: \w+)*|repeat off|loop off|turn (?:off )?(?:the )?repeat(?: off)?|no (?:more )?repeat\w*|dont repeat(?: \w+)*)$")]
    private static partial Regex RepeatOff();

    [GeneratedRegex(@"^(?:repeat|loop) (?:this |the |my )?(?:playlist|album)$")]
    private static partial Regex RepeatContext();

    [GeneratedRegex(@"^(?:repeat|loop|put (?:this|it|the song) on repeat|turn on repeat|repeat on)(?: (?:this|the|that|it))?(?: (?:song|track|one))?$")]
    private static partial Regex RepeatTrack();

    [GeneratedRegex(@"(?:what|which) (?:playlist|album)|whats this playlist|what am i listening to right now")]
    private static partial Regex WhatContext();

    [GeneratedRegex(@"^(?<verb>play|shuffle|put on|throw on|start playing|queue up)(?: me| us| some of)? (?<rest>.+)$")]
    private static partial Regex PlayThing();

    [GeneratedRegex(@"(?: on spotify| for me| please| right now| now)+$")]
    private static partial Regex PlayTrailing();

    [GeneratedRegex(@"^(?:it|this|that|music|the music|some music|my music|something|anything|spotify|songs|some songs|the song|a song|this song|that song|again|it again|that again|this again|the songs|this playlist|the playlist|this album|the album|my playlist|some tunes|tunes|a tune|it on .+|that on .+|the music on .+)$")]
    private static partial Regex NotAThing();

    [GeneratedRegex(@"^(?:some(?:thing)?|some songs|songs|music|some music|anything|stuff) (?:by|from) (?<q>.+)$")]
    private static partial Regex ByArtistOnly();

    [GeneratedRegex(@"^(?:the )?(?:artist|band|rapper|singer) (?<q>.+)$")]
    private static partial Regex NamedArtist();

    [GeneratedRegex(@"^(?:the )?album (?<q>.+?)(?: by (?<a>.+))?$")]
    private static partial Regex AlbumFirst();

    [GeneratedRegex(@"^(?:my |the )?(?<q>.+?) album(?: by (?<a>.+))?$")]
    private static partial Regex AlbumLast();

    [GeneratedRegex(@"^(?:my |the )?(?:playlist (?<q>.+)|(?<q>.+?) playlist)$")]
    private static partial Regex PlaylistNamed();

    [GeneratedRegex(@"^(?:the )?(?:song|track) (?<q>.+?)(?: by (?<a>.+))?$")]
    private static partial Regex SongNamed();

    [GeneratedRegex(@"^(?<q>.+?) by (?<a>.+)$")]
    private static partial Regex SongBy();

    [GeneratedRegex(@"^my (?<q>.+)$")]
    private static partial Regex MyThing();

    [GeneratedRegex(@"^(?:open|launch|run|start|load|go to|pull up|bring up|fire up|boot up)(?![a-z0-9])")]
    private static partial Regex OpenVerb();

    [GeneratedRegex(@"\bhalf\b")]
    private static partial Regex Half();

    [GeneratedRegex(@"\b(?:to|at) (?<n>\d+|(?:[a-z]+ ?){1,3})(?: ?%| percent)?\b")]
    private static partial Regex SetTo();

    [GeneratedRegex(@"\bby (?<n>\d+|(?:[a-z]+ ?){1,3})")]
    private static partial Regex By();

    [GeneratedRegex(@"^(?:up )?(?:the |my )?")]
    private static partial Regex LeadingThe();
}
