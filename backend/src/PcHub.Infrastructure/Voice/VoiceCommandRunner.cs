using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using PcHub.Core.Exceptions;
using PcHub.Core.Interfaces;
using PcHub.Core.Models;
using PcHub.Infrastructure.Discord;

namespace PcHub.Infrastructure.Voice;

/// <summary>Bobo's answer to a command.</summary>
/// <param name="Text">What he says, short: "Paused", "Phone battery 62%".</param>
/// <param name="Ok">False for a failure or "I didn't catch that".</param>
/// <param name="Texts">For "texts from …": the texts, newest first.</param>
public sealed record VoiceReply(string Text, bool Ok = true, List<PcBoboText>? Texts = null)
{
    /// <summary>What the command was understood as, for the voice history.</summary>
    public string? Intent { get; init; }

    /// <summary>True when nothing should show: the moment just ends ("never mind").</summary>
    public bool Cancelled { get; init; }

    /// <summary>
    /// Set when the answer is a question ("Shut down the PC?"): the hub listens once more
    /// for yes or no, then <see cref="VoiceCommandRunner.ConfirmAsync"/> does it.
    /// </summary>
    public ConfirmAction? Confirm { get; init; }

    /// <summary>For "go home": the hub page the screens open with this answer.</summary>
    public string? Navigate { get; init; }

    /// <summary>How the answer is given: said, shown, or neither. Worked out from the intent.</summary>
    public ReplyKind Kind { get; init; } = ReplyKind.Done;

    /// <summary>The answer to "never mind": no caption, nothing done.</summary>
    public static VoiceReply Cancel { get; } = new(string.Empty) { Cancelled = true };
}

/// <summary>How Bobo gives an answer, once he can talk.</summary>
public enum ReplyKind
{
    /// <summary>He did it ("Paused", "Opening Spotify"): the action is the answer, nothing said or shown.</summary>
    Done,

    /// <summary>He tells something (battery, time, what's playing): said, not shown.</summary>
    Answer,

    /// <summary>He couldn't ("Firefox isn't open"): said, worried face, not shown.</summary>
    Problem,

    /// <summary>He didn't understand: said, and shown with what he heard.</summary>
    NotUnderstood,

    /// <summary>He asks ("Are you sure?"): said and shown while he waits.</summary>
    Question
}

/// <summary>What Bobo asks "Are you sure?" about before doing it.</summary>
public enum ConfirmAction
{
    /// <summary>Lock the PC.</summary>
    Lock,

    /// <summary>Restart the PC.</summary>
    Restart,

    /// <summary>Shut the PC down.</summary>
    ShutDown,

    /// <summary>Shut the PC down, then the Pi.</summary>
    Goodnight
}

/// <summary>
/// Carries out what was said to Bobo, through the same services the screen's buttons use,
/// and words his answer.
/// </summary>
public sealed class VoiceCommandRunner
{
    /// <summary>How many texts an answer shows.</summary>
    public const int MaxTexts = 3;

    private readonly AgentStateStore Store;
    private readonly IPcService Pc;
    private readonly IDiscordService Discord;
    private readonly IPhoneNotificationHub Phone;
    private readonly ISpotifyPlaybackService Spotify;
    private readonly IHubSpotifyToken SpotifyToken;
    private readonly IHubSettingsStore Settings;
    private readonly ISpotifyPlaylistService Playlists;
    private readonly ISpotifyCatalogService Catalog;
    private readonly TimeProvider Clock;
    private readonly ILogger<VoiceCommandRunner> Logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="VoiceCommandRunner"/> class.
    /// </summary>
    /// <param name="store">The PC's state: volume, clips, the app allowlist.</param>
    /// <param name="pc">PC commands.</param>
    /// <param name="discord">Discord commands.</param>
    /// <param name="phone">Battery and texts.</param>
    /// <param name="spotify">Spotify playback.</param>
    /// <param name="spotifyToken">A Spotify token without a browser.</param>
    /// <param name="settings">The hub's settings: "do not disturb" turns listening off there.</param>
    /// <param name="playlists">The user's playlists, for "play my … playlist".</param>
    /// <param name="catalog">Spotify search and playing one thing.</param>
    /// <param name="logger">The logger instance.</param>
    /// <param name="clock">For "today". Defaults to the system clock.</param>
    public VoiceCommandRunner(
        AgentStateStore store,
        IPcService pc,
        IDiscordService discord,
        IPhoneNotificationHub phone,
        ISpotifyPlaybackService spotify,
        IHubSpotifyToken spotifyToken,
        IHubSettingsStore settings,
        ISpotifyPlaylistService playlists,
        ISpotifyCatalogService catalog,
        ILogger<VoiceCommandRunner> logger,
        TimeProvider? clock = null)
    {
        Store = store;
        Pc = pc;
        Discord = discord;
        Phone = phone;
        Spotify = spotify;
        SpotifyToken = spotifyToken;
        Settings = settings;
        Playlists = playlists;
        Catalog = catalog;
        Clock = clock ?? TimeProvider.System;
        Logger = logger;
    }

    /// <summary>The allowlisted apps, as the parser matches them.</summary>
    public IReadOnlyList<VoiceApp> Apps =>
        Store.BoboState?.Apps.Select(a => new VoiceApp(a.Key, a.Label, a.Aliases)).ToList() ?? (IReadOnlyList<VoiceApp>)Array.Empty<VoiceApp>();

    /// <summary>
    /// Understands and carries out a command.
    /// </summary>
    /// <param name="command">What was said, without Bobo's name.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Bobo's answer.</returns>
    public async Task<VoiceReply> RunAsync(string? command, CancellationToken cancellationToken)
    {
        var intent = VoiceIntentParser.Parse(command, Apps);
        Logger.LogInformation("Bobo: {Intent}", intent);
        var reply = await TryRunAsync(intent, cancellationToken);
        return reply with { Intent = intent.ToString(), Kind = KindOf(intent, reply) };
    }

    /// <summary>
    /// How an answer is given: questions he answers are said; things he just did are
    /// neither said nor shown, except "Playing …" for a search (it says which he picked).
    /// </summary>
    /// <param name="intent">What was asked.</param>
    /// <param name="reply">His answer.</param>
    /// <returns>The kind.</returns>
    public static ReplyKind KindOf(VoiceIntent intent, VoiceReply reply) => (intent, reply) switch
    {
        (_, { Confirm: not null }) => ReplyKind.Question,
        (UnknownIntent, _) => ReplyKind.NotUnderstood,
        (_, { Ok: false }) => ReplyKind.Problem,
        (NowPlayingIntent or TimeIntent or DateIntent or DiscordStatusIntent or PhoneBatteryIntent or TextsIntent
            or ClipsTodayIntent or VolumeQueryIntent or WhatContextIntent or SpotifyPlayIntent, _) => ReplyKind.Answer,
        _ => ReplyKind.Done
    };

    /// <summary>
    /// Carries out what Bobo asked about, if the answer was a clear yes.
    /// </summary>
    /// <param name="action">What he asked about.</param>
    /// <param name="answer">What was said back; null when nothing was.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>His answer.</returns>
    public async Task<VoiceReply> ConfirmAsync(ConfirmAction action, string? answer, CancellationToken cancellationToken)
    {
        var yes = VoiceIntentParser.ReadAnswer(answer);
        Logger.LogInformation("Bobo: {Action}? {Answer}", action, yes switch { true => "yes", false => "no", _ => "unclear" });
        var intent = $"Confirm {{ {action} = {yes?.ToString() ?? "unclear"} }}";
        if (yes != true)
        {
            return new VoiceReply(yes == false ? "Okay, I won't" : "No clear yes, so I won't", Ok: yes == false) { Intent = intent, Kind = ReplyKind.Answer };
        }

        try
        {
            switch (action)
            {
                case ConfirmAction.Lock:
                    await Pc.LockAsync(cancellationToken);
                    return new VoiceReply("PC locked") { Intent = intent };
                case ConfirmAction.Restart:
                    await Pc.RestartAsync(cancellationToken);
                    return new VoiceReply("Restarting the PC") { Intent = intent };
                case ConfirmAction.ShutDown:
                    await Pc.ShutDownAsync(cancellationToken);
                    return new VoiceReply("Shutting down the PC") { Intent = intent };
                default:
                    await Pc.GoodnightAsync(cancellationToken);
                    return new VoiceReply("Goodnight") { Intent = intent, Kind = ReplyKind.Answer };
            }
        }
        catch (PcCommandException ex)
        {
            return new VoiceReply(ex.Message, Ok: false) { Intent = intent, Kind = ReplyKind.Problem };
        }
    }

    /// <summary>"Shut down the PC?": the question, which the hub then listens to the answer to.</summary>
    private static VoiceReply Ask(ConfirmAction action) => new(action switch
    {
        ConfirmAction.Lock => "Lock the PC?",
        ConfirmAction.Restart => "Restart the PC?",
        ConfirmAction.ShutDown => "Shut down the PC?",
        _ => "Goodnight? That turns off the PC and the hub"
    })
    {
        Confirm = action
    };

    private static ConfirmAction PowerAction(string said) =>
        said.Contains("good", StringComparison.Ordinal) ? ConfirmAction.Goodnight
        : said.Contains("restart", StringComparison.Ordinal) || said.Contains("reboot", StringComparison.Ordinal) ? ConfirmAction.Restart
        : ConfirmAction.ShutDown;

    /// <summary>
    /// The output a spoken name means: its label or Windows name contains the words said
    /// ("arctis"), or both are the same kind of thing ("headphones" finds "Headset
    /// Earphone"). A label match beats a Windows name match.
    /// </summary>
    /// <param name="spoken">The output as said.</param>
    /// <param name="outputs">The PC's outputs.</param>
    /// <returns>The output, or null.</returns>
    internal static PcAudioOutput? FindOutput(string spoken, IReadOnlyList<PcAudioOutput> outputs)
    {
        var wanted = spoken.Trim().ToLowerInvariant();
        if (wanted.Length == 0)
        {
            return null;
        }

        var kind = OutputKinds.FirstOrDefault(k => k.Any(w => Contains(wanted, w)));
        PcAudioOutput? best = null;
        var bestScore = 0;
        foreach (var output in outputs)
        {
            var score = Math.Max(Score(output.Label, wanted, kind) * 2, Score(output.Name, wanted, kind));
            if (score > bestScore)
            {
                best = output;
                bestScore = score;
            }
        }

        return best;
    }

    // Words that name the same kind of output.
    private static readonly string[][] OutputKinds =
    [
        ["headphones", "headphone", "headset", "earphones", "earphone", "earbuds", "buds", "cans"],
        ["speakers", "speaker"],
        ["monitor", "screen", "display", "tv", "hdmi", "displayport", "nvidia", "lg", "samsung"]
    ];

    /// <summary>2 for the whole spoken name, 1 for the same kind of output, else 0.</summary>
    private static int Score(string? name, string wanted, string[]? kind)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return 0;
        }

        var lower = name.ToLowerInvariant();
        if (Contains(lower, wanted))
        {
            return 2;
        }

        return kind != null && kind.Any(w => Contains(lower, w)) ? 1 : 0;
    }

    /// <summary>Whether <paramref name="word"/> starts a word in <paramref name="text"/>.</summary>
    private static bool Contains(string text, string word) =>
        Regex.IsMatch(text, $@"(?<![a-z0-9]){Regex.Escape(word)}");

    private async Task<VoiceReply> TryRunAsync(VoiceIntent intent, CancellationToken cancellationToken)
    {
        try
        {
            return await RunAsync(intent, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (PcCommandException ex)
        {
            return new VoiceReply(ex.Message, Ok: false);
        }
        catch (DiscordAgentException ex)
        {
            return new VoiceReply(ex.Message, Ok: false);
        }
        catch (SpotifyApiException ex)
        {
            Logger.LogInformation("Spotify refused a voice command: {Message}", ex.Message);
            return new VoiceReply("Spotify didn't do that.", Ok: false);
        }
        catch (HttpRequestException)
        {
            return new VoiceReply("I can't reach Spotify.", Ok: false);
        }
    }

    private async Task<VoiceReply> RunAsync(VoiceIntent intent, CancellationToken cancellationToken)
    {
        switch (intent)
        {
            case SpotifyPlayIntent play:
                return await PlaySomethingAsync(play, cancellationToken);

            case ShuffleIntent shuffle:
                return await WithSpotifyAsync(
                    token => Catalog.SetShuffleAsync(token, shuffle.On, cancellationToken),
                    shuffle.On ? "Shuffle on" : "Shuffle off",
                    cancellationToken);

            case RepeatIntent repeat:
                return await WithSpotifyAsync(
                    token => Catalog.SetRepeatAsync(token, repeat.Mode, cancellationToken),
                    repeat.Mode switch { "track" => "Repeating this song", "context" => "Repeating this", _ => "Repeat off" },
                    cancellationToken);

            case WhatContextIntent:
                return await WhatContextAsync(cancellationToken);

            case CloseAppIntent close:
                try
                {
                    await Pc.CloseAppAsync(close.Key, cancellationToken);
                    return new VoiceReply($"Closing {close.Label}");
                }
                catch (PcCommandException ex) when (ex.Kind == PcFailureKind.NotFound)
                {
                    return new VoiceReply($"{close.Label} isn't open", Ok: false);
                }

            case CloseUnknownIntent unknown:
                return new VoiceReply($"I can't close \"{unknown.What}\"", Ok: false);

            case CloseTabIntent:
                try
                {
                    await Pc.CloseBrowserTabAsync(cancellationToken);
                    return new VoiceReply("Tab closed");
                }
                catch (PcCommandException ex) when (ex.Kind == PcFailureKind.NotFound)
                {
                    return new VoiceReply("No browser in front", Ok: false);
                }

            case NavigateIntent navigate:
                return new VoiceReply(navigate.Page switch
                {
                    "home" => "Home",
                    "settings" => "Settings",
                    _ => "Music"
                })
                {
                    Navigate = navigate.Page
                };
            case DoNotDisturbIntent:
                // The setting, so it stays off (the sync loop would turn it back on) and
                // the switch in Settings shows it; then the mic, at once.
                Settings.Save(Settings.Get() with { BoboVoice = false });
                await Pc.SetVoiceEnabledAsync(false, cancellationToken);
                return new VoiceReply("Not listening. Turn me back on in Settings");
            case CancelIntent:
                return VoiceReply.Cancel;
            case StopIntent:
                return Store.GetPcState().Media is { IsPlaying: true }
                    ? await SpotifyAsync(SpotifyAction.Pause, cancellationToken)
                    : VoiceReply.Cancel;
            case SpotifyIntent spotify:
                return await SpotifyAsync(spotify.Action, cancellationToken);

            case VolumeIntent { Target: VolumeTarget.Pc } volume:
                var current = Store.GetPcState().Audio?.Volume;
                if (current == null && volume.Mode != VolumeMode.Set)
                {
                    return new VoiceReply("I can't see the PC's volume.", Ok: false);
                }

                var pcLevel = NewLevel(current ?? 0, volume);
                await Pc.SetVolumeAsync(pcLevel, cancellationToken);
                return new VoiceReply($"PC volume {pcLevel}%");

            case VolumeIntent song:
                return await SongVolumeAsync(song, cancellationToken);

            case VolumeQueryIntent { Target: VolumeTarget.Pc }:
                return Store.GetPcState().Audio is { } audio
                    ? new VoiceReply(audio.IsMuted ? $"PC volume {audio.Volume}%, muted" : $"PC volume {audio.Volume}%")
                    : new VoiceReply("I can't see the PC's volume.", Ok: false);

            case VolumeQueryIntent:
                return await SongVolumeAsync(null, cancellationToken);

            case PcMuteIntent pcMute:
                await Pc.SetMuteAsync(pcMute.Mute, cancellationToken);
                return new VoiceReply(pcMute.Mute ? "PC muted" : "PC unmuted");

            case SwitchOutputIntent output:
                return await SwitchOutputAsync(output.Spoken, cancellationToken);

            case NowPlayingIntent:
                return NowPlaying();

            case TimeIntent:
                return new VoiceReply($"It's {Clock.GetLocalNow().ToString("h:mm tt", CultureInfo.InvariantCulture)}");

            case DateIntent:
                return new VoiceReply($"It's {Clock.GetLocalNow().ToString("dddd, MMMM d", CultureInfo.InvariantCulture)}");

            case DiscordStatusIntent:
                return await DiscordStatusAsync(cancellationToken);

            case DisplayModeIntent display:
                if (Store.GetPcState().Display == null)
                {
                    return new VoiceReply("There's no second monitor set up.", Ok: false);
                }

                await Pc.SetDisplayModeAsync(display.Mode, cancellationToken);
                return new VoiceReply(display.Mode == DisplayModes.MainOnly ? "Main monitor only" : "Both monitors on");

            case LockIntent:
                return Ask(ConfirmAction.Lock);

            case PowerIntent power:
                return Ask(PowerAction(power.What));

            case DiscordMuteIntent mute:
                await Discord.SetSelfMuteAsync(mute.Mute, cancellationToken);
                return new VoiceReply(mute.Mute ? "Discord muted" : "Discord unmuted");

            case DiscordDeafenIntent deafen:
                await Discord.SetSelfDeafenAsync(deafen.Deafen, cancellationToken);
                return new VoiceReply(deafen.Deafen ? "Discord deafened" : "Discord undeafened");

            case PhoneBatteryIntent:
                return Phone.Battery is { } battery
                    ? new VoiceReply($"Phone battery {battery}%")
                    : new VoiceReply("I can't see your phone's battery.", Ok: false);

            case TextsIntent texts:
                return Texts(texts.From);

            case ClipsTodayIntent:
                return ClipsToday();

            case ClipThatIntent:
                await Pc.SaveClipAsync(cancellationToken);
                return new VoiceReply("Clipped!");

            case OpenAppIntent open:
                await Pc.OpenAppAsync(open.Key, cancellationToken);
                return new VoiceReply($"Opening {open.Label}");

            case OpenUnknownIntent unknown:
                return new VoiceReply($"I can't open {unknown.What}.", Ok: false);

            case UnknownIntent { Text.Length: 0 }:
                return new VoiceReply("I'm listening — say it with my name.", Ok: false);

            case UnknownIntent unknown:
                // What was heard shows under it on the hub.
                return new VoiceReply("I didn't quite catch that", Ok: false);

            default:
                return new VoiceReply("I can't do that yet.", Ok: false);
        }
    }

    private async Task<VoiceReply> SpotifyAsync(SpotifyAction action, CancellationToken cancellationToken)
    {
        var token = await SpotifyToken.GetAsync(cancellationToken);
        if (token == null)
        {
            return new VoiceReply("Spotify isn't signed in.", Ok: false);
        }

        switch (action)
        {
            case SpotifyAction.Pause:
                await Spotify.PauseAsync(token, null, cancellationToken);
                return new VoiceReply("Paused");
            case SpotifyAction.Play:
                return await PlayAsync(token, cancellationToken);
            case SpotifyAction.Next:
                await Spotify.SkipNextAsync(token, null, cancellationToken);
                return new VoiceReply("Skipped");
            default:
                await Spotify.SkipPreviousAsync(token, null, cancellationToken);
                return new VoiceReply("Back one");
        }
    }

    /// <summary>A good enough name match: below it, Bobo says he couldn't find it.</summary>
    internal const double FoundAt = 0.55;

    /// <summary>A playlist of the user's wins over a search from this score on, when the words didn't say what it is.</summary>
    internal const double OwnPlaylistAt = 0.8;

    /// <summary>
    /// "Play Kendrick", "shuffle my gym playlist": the user's own playlists first (when it
    /// may be one), then one Spotify search, and the best name match plays.
    /// </summary>
    private async Task<VoiceReply> PlaySomethingAsync(SpotifyPlayIntent play, CancellationToken cancellationToken)
    {
        var token = await SpotifyToken.GetAsync(cancellationToken);
        if (token == null)
        {
            return new VoiceReply("Spotify isn't signed in.", Ok: false);
        }

        SpotifyItem? pick = null;
        var score = 0d;
        if (play.Kind is null or SpotifyItemKind.Playlist)
        {
            var mine = (await Playlists.GetUserPlaylistsAsync(token, cancellationToken)).Playlists;
            var (playlist, playlistScore) = SpotifyMatcher.Best(play.Query, mine, p => p.Name);
            if (playlist != null && playlistScore >= (play.Kind == SpotifyItemKind.Playlist ? FoundAt : OwnPlaylistAt))
            {
                pick = new SpotifyItem(SpotifyItemKind.Playlist, $"spotify:playlist:{playlist.Id}", playlist.Name);
                score = playlistScore;
            }
            else if (play.Kind == SpotifyItemKind.Playlist)
            {
                return new VoiceReply($"No playlist called \"{play.Query}\"", Ok: false);
            }
        }

        if (pick == null)
        {
            (pick, score) = await SearchAsync(token, play, cancellationToken);
        }

        if (pick == null || score < FoundAt)
        {
            return new VoiceReply($"I couldn't find \"{play.Query}\" on Spotify", Ok: false);
        }

        Logger.LogInformation("Bobo: playing {Kind} {Name} ({Score:0.00})", pick.Kind, pick.Name, score);
        var chosen = pick;
        await WithDeviceAsync(token, async () =>
        {
            // Shuffle is set before playing, so a shuffled artist or album starts anywhere.
            if (chosen.Kind != SpotifyItemKind.Track && (play.Shuffle || chosen.Kind == SpotifyItemKind.Album))
            {
                await Catalog.SetShuffleAsync(token, play.Shuffle, cancellationToken);
            }

            await Catalog.PlayItemAsync(token, chosen, cancellationToken);
        }, cancellationToken);

        var name = chosen.Artist == null || chosen.Kind == SpotifyItemKind.Artist ? chosen.Name : $"{chosen.Name} by {chosen.Artist}";
        return new VoiceReply(chosen.Kind == SpotifyItemKind.Playlist
            ? $"{(play.Shuffle ? "Shuffling" : "Playing")} your {chosen.Name} playlist"
            : $"{(play.Shuffle && chosen.Kind != SpotifyItemKind.Track ? "Shuffling" : "Playing")} {name}");
    }

    /// <summary>One search; the best name match of what came back.</summary>
    private async Task<(SpotifyItem? Item, double Score)> SearchAsync(string token, SpotifyPlayIntent play, CancellationToken cancellationToken)
    {
        var kinds = play.Kind is { } kind && kind != SpotifyItemKind.Playlist
            ? new[] { kind }
            : new[] { SpotifyItemKind.Artist, SpotifyItemKind.Album, SpotifyItemKind.Track };
        var query = play.Artist == null ? play.Query
            : play.Kind == SpotifyItemKind.Album ? $"album:{play.Query} artist:{play.Artist}"
            : $"track:{play.Query} artist:{play.Artist}";
        var found = await Catalog.SearchAsync(token, query, kinds, cancellationToken);

        SpotifyItem? best = null;
        var top = 0d;
        foreach (var item in found)
        {
            var score = SpotifyMatcher.Score(play.Query, item.Name);
            if (play.Artist != null && item.Artist != null)
            {
                score = (score * 0.7) + (SpotifyMatcher.Score(play.Artist, item.Artist) * 0.3);
            }

            // On a tie the earlier kind wins: artist, then album, then song ("play Blonde"
            // is the album, "play Drake" the artist).
            if (score > top + 0.001)
            {
                best = item;
                top = score;
            }
        }

        return (best, top);
    }

    /// <summary>Runs a Spotify call, first waking a player on the PC if none is active.</summary>
    private async Task WithDeviceAsync(string token, Func<Task> work, CancellationToken cancellationToken)
    {
        try
        {
            await work();
        }
        catch (SpotifyApiException ex) when (ex.IsNoActiveDevice)
        {
            var devices = (await Spotify.GetDevicesAsync(token, cancellationToken)).Devices.Where(d => d.Id != null).ToList();
            var device = devices.FirstOrDefault(d => d.Type.Equals("Computer", StringComparison.OrdinalIgnoreCase)) ?? devices.FirstOrDefault();
            if (device == null)
            {
                throw;
            }

            await Spotify.TransferPlaybackAsync(token, device.Id!, false, cancellationToken);
            await work();
        }
    }

    private async Task<VoiceReply> WithSpotifyAsync(Func<string, Task> work, string done, CancellationToken cancellationToken)
    {
        var token = await SpotifyToken.GetAsync(cancellationToken);
        if (token == null)
        {
            return new VoiceReply("Spotify isn't signed in.", Ok: false);
        }

        await WithDeviceAsync(token, () => work(token), cancellationToken);
        return new VoiceReply(done);
    }

    private async Task<VoiceReply> WhatContextAsync(CancellationToken cancellationToken)
    {
        var token = await SpotifyToken.GetAsync(cancellationToken);
        if (token == null)
        {
            return new VoiceReply("Spotify isn't signed in.", Ok: false);
        }

        var state = await Spotify.GetPlaybackStateAsync(token, cancellationToken);
        if (string.IsNullOrEmpty(state?.ContextUri))
        {
            return new VoiceReply("Not playing from a playlist");
        }

        var context = await Catalog.GetContextAsync(token, state.ContextUri, cancellationToken);
        return context switch
        {
            null => new VoiceReply("I can't tell which playlist", Ok: false),
            { Kind: SpotifyItemKind.Playlist } => new VoiceReply($"Your {context.Name} playlist"),
            { Kind: SpotifyItemKind.Album } => new VoiceReply($"The album {context.Name}"),
            _ => new VoiceReply($"{context.Name}'s songs")
        };
    }

    /// <summary>
    /// Play. When Spotify has gone idle (no active device), it's woken on the PC's player,
    /// or else the first one it lists, rather than giving up.
    /// </summary>
    private async Task<VoiceReply> PlayAsync(string token, CancellationToken cancellationToken)
    {
        try
        {
            await Spotify.PlayAsync(token, null, cancellationToken);
            return new VoiceReply("Playing");
        }
        catch (SpotifyApiException ex) when (ex.IsNoActiveDevice)
        {
            var devices = (await Spotify.GetDevicesAsync(token, cancellationToken)).Devices.Where(d => d.Id != null).ToList();
            var device = devices.FirstOrDefault(d => d.Type.Equals("Computer", StringComparison.OrdinalIgnoreCase)) ?? devices.FirstOrDefault();
            if (device == null)
            {
                return new VoiceReply("Spotify isn't open anywhere.", Ok: false);
            }

            await Spotify.TransferPlaybackAsync(token, device.Id!, true, cancellationToken);
            return new VoiceReply($"Playing on {device.Name}");
        }
    }

    private async Task<VoiceReply> SwitchOutputAsync(string spoken, CancellationToken cancellationToken)
    {
        var outputs = Store.GetPcState().Audio?.Outputs;
        if (outputs == null || outputs.Count == 0)
        {
            return new VoiceReply("I can't see the PC's outputs.", Ok: false);
        }

        if (FindOutput(spoken, outputs) is not { } output)
        {
            // Short: it shows over Bobo on a small screen. Which there are is on the Audio page.
            return new VoiceReply(spoken.Length == 0 ? "Switch to which output?" : $"No output called \"{spoken}\"", Ok: false);
        }

        if (output.IsDefault)
        {
            return new VoiceReply($"Already on {OutputName(output)}");
        }

        await Pc.SetOutputAsync(output.Id, cancellationToken);
        return new VoiceReply($"Switched to {OutputName(output)}");
    }

    private static string OutputName(PcAudioOutput output) =>
        string.IsNullOrWhiteSpace(output.Label) ? output.Name : output.Label;

    private VoiceReply NowPlaying()
    {
        var media = Store.GetPcState().Media;
        if (media == null || string.IsNullOrWhiteSpace(media.Title))
        {
            return new VoiceReply("Nothing's playing");
        }

        var song = string.IsNullOrWhiteSpace(media.Artist) ? media.Title : $"{media.Title} by {media.Artist}";
        return new VoiceReply(media.IsPlaying ? song : $"{song} (paused)");
    }

    private async Task<VoiceReply> DiscordStatusAsync(CancellationToken cancellationToken)
    {
        var state = await Discord.GetStateAsync(cancellationToken);
        if (state.Agent.Link != DiscordAgentLinkState.Connected)
        {
            return new VoiceReply("The PC isn't connected.", Ok: false);
        }

        var problem = state.Agent.Discord switch
        {
            DiscordClientState.NotRunning => "Discord isn't running.",
            DiscordClientState.Connecting => "Discord is still connecting.",
            DiscordClientState.NeedsAuthorization or DiscordClientState.ScopeRevoked => "Discord needs approving again on the PC.",
            DiscordClientState.Ready => null,
            _ => "I can't tell how Discord is."
        };
        if (problem != null)
        {
            return new VoiceReply(problem, Ok: false);
        }

        if (state.Call is not { } call)
        {
            return new VoiceReply("Discord's fine. You're not in a call.");
        }

        var others = call.Participants.Count(p => !p.IsSelf);
        var where = string.IsNullOrWhiteSpace(call.Name) ? "a call" : call.Name;
        var muted = state.SelfDeaf == true ? ", deafened" : state.SelfMute == true ? ", muted" : string.Empty;
        return new VoiceReply($"In {where} with {others} {(others == 1 ? "other" : "others")}{muted}");
    }

    /// <summary>Changes Spotify's own volume, or with no <paramref name="volume"/> says what it is.</summary>
    private async Task<VoiceReply> SongVolumeAsync(VolumeIntent? volume, CancellationToken cancellationToken)
    {
        var token = await SpotifyToken.GetAsync(cancellationToken);
        if (token == null)
        {
            return new VoiceReply("Spotify isn't signed in.", Ok: false);
        }

        var device = (await Spotify.GetPlaybackStateAsync(token, cancellationToken))?.Device;
        if (device == null)
        {
            return new VoiceReply("Nothing's playing on Spotify.", Ok: false);
        }

        if (volume == null)
        {
            return new VoiceReply($"Song volume {device.VolumePercent}%");
        }

        if (!device.SupportsVolume)
        {
            return new VoiceReply($"{device.Name} won't let me change Spotify's volume.", Ok: false);
        }

        var level = NewLevel(device.VolumePercent, volume);
        await Spotify.SetVolumeAsync(token, level, null, cancellationToken);
        return new VoiceReply($"Song volume {level}%");
    }

    private VoiceReply Texts(string? from)
    {
        var texts = Phone.MissedTexts()
            .Where(t => t.Kind == PhoneNotificationKinds.Text && (from == null || SentBy(t, from)))
            .OrderByDescending(t => t.ReceivedAt)
            .ToList();

        var who = from == null ? string.Empty : $" from {Capitalize(from)}";
        if (texts.Count == 0)
        {
            return new VoiceReply($"No new texts{who}");
        }

        var shown = texts.Take(MaxTexts).Select(t => new PcBoboText
        {
            From = t.Title,
            Group = t.Group,
            Body = t.Body,
            ReceivedAt = t.ReceivedAt,
            PhotoUrl = t.PhotoUrl
        }).ToList();
        return new VoiceReply($"{texts.Count} {(texts.Count == 1 ? "text" : "texts")}{who}", Texts: shown);
    }

    private VoiceReply ClipsToday()
    {
        var clips = Store.ClipsState;
        if (clips == null)
        {
            return new VoiceReply("I can't see your clips.", Ok: false);
        }

        var today = Clock.GetLocalNow().Date;
        var offset = Clock.GetLocalNow().Offset;
        var count = clips.Clips.Count(c => c.SavedAt.ToOffset(offset).Date == today);
        var atLeast = count >= clips.Clips.Count && clips.Clips.Count >= AgentProtocol.MaxClips ? "At least " : string.Empty;
        return new VoiceReply(count switch
        {
            0 => "No clips today",
            1 => $"{atLeast}1 clip today",
            _ => $"{atLeast}{count} clips today"
        });
    }

    /// <summary>
    /// Whether a text is from the person named: the sender's name or the group's contains
    /// it ("mom" matches "Mom"), or it contains the sender's first name ("alex smith"
    /// matches "Alex").
    /// </summary>
    internal static bool SentBy(MissedText text, string name)
    {
        var wanted = name.Trim().ToLowerInvariant();
        var sender = text.Title.ToLowerInvariant();
        var first = sender.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? sender;
        return sender.Contains(wanted, StringComparison.Ordinal)
            || (first.Length > 1 && wanted.Contains(first, StringComparison.Ordinal))
            || (text.Group?.ToLowerInvariant().Contains(wanted, StringComparison.Ordinal) ?? false);
    }

    private static int NewLevel(int current, VolumeIntent volume) => volume.Mode switch
    {
        VolumeMode.Up => Math.Min(100, current + volume.Amount),
        VolumeMode.Down => Math.Max(0, current - volume.Amount),
        _ => Math.Clamp(volume.Amount, 0, 100)
    };

    private static string Capitalize(string value) =>
        string.Join(' ', value.Split(' ').Select(w => w.Length == 0 ? w : char.ToUpperInvariant(w[0]) + w[1..]));
}
