namespace PcHub.Core.Models;

/// <summary>
/// Everything the kiosk needs to show the PC itself: its outputs, master volume and
/// what's playing. Returned by <c>GET /api/pc/state</c> and pushed whole over
/// <c>/api/pc/events</c> whenever it changes.
/// </summary>
public class PcStateResponse
{
    /// <summary>
    /// The link to the agent on the PC.
    /// </summary>
    public PcAgentStatus Agent { get; set; } = new();

    /// <summary>
    /// True when the agent is not connected: everything below is the last known state,
    /// which must never be shown as live.
    /// </summary>
    public bool IsStale { get; set; }

    /// <summary>
    /// The PC's outputs and master volume; null if never received, or the agent can't
    /// read them.
    /// </summary>
    public PcAudio? Audio { get; set; }

    /// <summary>
    /// What's playing on the PC; null when nothing is, or the PC is not connected.
    /// </summary>
    public PcMedia? Media { get; set; }

    /// <summary>
    /// The second monitor; null when none is set up on the PC.
    /// </summary>
    public PcDisplay? Display { get; set; }

    /// <summary>
    /// Turning the PC on from the Pi.
    /// </summary>
    public PcPower Power { get; set; } = new();

    /// <summary>
    /// GamingAutomation's recent clips; null until an agent that knows about clips has
    /// connected.
    /// </summary>
    public PcClips? Clips { get; set; }

    /// <summary>
    /// Talking to Bobo: whether the PC listens for his name, and what he's doing with
    /// the latest thing said to him. Null until an agent that can listen has connected.
    /// </summary>
    public PcBobo? Bobo { get; set; }
}

/// <summary>
/// Listening for "Bobo" on the PC's mic, and the moment in progress.
/// </summary>
public class PcBobo
{
    /// <summary>Whether listening is turned on.</summary>
    public bool IsEnabled { get; set; }

    /// <summary>Whether the PC's mic is open and listening for his name right now.</summary>
    public bool IsListening { get; set; }

    /// <summary>Why it isn't listening although turned on; null otherwise.</summary>
    public string? Problem { get; set; }

    /// <summary>The latest time someone talked to Bobo, while it's still worth showing.</summary>
    public PcBoboMoment? Moment { get; set; }
}

/// <summary>
/// One time someone talked to Bobo, from his name to his answer.
/// </summary>
public class PcBoboMoment
{
    /// <summary>The same for every phase of one moment.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>One of <see cref="PcBoboPhases"/>.</summary>
    public string Phase { get; set; } = PcBoboPhases.Listening;

    /// <summary>What was heard (the command, without his name), once known.</summary>
    public string? Heard { get; set; }

    /// <summary>Bobo's answer, with <see cref="PcBoboPhases.Reply"/>.</summary>
    public string? Reply { get; set; }

    /// <summary>False when the answer is a failure or "I didn't catch that".</summary>
    public bool IsOk { get; set; } = true;

    /// <summary>For "texts from …": the texts themselves, newest first.</summary>
    public List<PcBoboText>? Texts { get; set; }

    /// <summary>
    /// For "go home", "go to settings": the hub page the screens should open (<c>home</c>,
    /// <c>settings</c> or <c>music</c>), once, with this answer.
    /// </summary>
    public string? Navigate { get; set; }

    /// <summary>Whether the hub shows the reply as a caption; false when Bobo says it instead (or it needs no words).</summary>
    public bool Caption { get; set; } = true;

    /// <summary>When this phase began.</summary>
    public DateTimeOffset At { get; set; }
}

/// <summary>
/// The values of <see cref="PcBoboMoment.Phase"/>.
/// </summary>
public static class PcBoboPhases
{
    /// <summary>He heard his name; the chime played and he's taking the command.</summary>
    public const string Listening = "listening";

    /// <summary>Working out what was said, or doing it.</summary>
    public const string Thinking = "thinking";

    /// <summary>His answer is in <see cref="PcBoboMoment.Reply"/>.</summary>
    public const string Reply = "reply";
}

/// <summary>
/// A text, shown in Bobo's answer to "texts from …".
/// </summary>
public class PcBoboText
{
    /// <summary>Who sent it.</summary>
    public string From { get; set; } = string.Empty;

    /// <summary>The group chat it was sent to; null for a one-to-one text.</summary>
    public string? Group { get; set; }

    /// <summary>What it says.</summary>
    public string Body { get; set; } = string.Empty;

    /// <summary>When it arrived.</summary>
    public DateTimeOffset ReceivedAt { get; set; }

    /// <summary>The sender's photo, if the hub has one.</summary>
    public string? PhotoUrl { get; set; }
}

/// <summary>
/// The OBS replays GamingAutomation saved, newest first.
/// </summary>
public class PcClips
{
    /// <summary>
    /// Whether GamingAutomation is connected to the agent. Without it the list is the last
    /// known one, and star, retry and undo can't work.
    /// </summary>
    public bool IsConnected { get; set; }

    /// <summary>
    /// The clips, newest first.
    /// </summary>
    public List<PcClip> Items { get; set; } = new();
}

/// <summary>
/// One clip.
/// </summary>
public class PcClip
{
    /// <summary>
    /// The clip's original file name without the extension; stays the same through
    /// renames and stars. Pass it to the clip endpoints.
    /// </summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>
    /// The file's name now.
    /// </summary>
    public string FileName { get; set; } = string.Empty;

    /// <summary>
    /// The name said for it; null if none.
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// The game running when it was saved, such as "VALORANT"; null if none or unknown.
    /// </summary>
    public string? Game { get; set; }

    /// <summary>
    /// When OBS saved it.
    /// </summary>
    public DateTimeOffset SavedAt { get; set; }

    /// <summary>
    /// Its size, once saved.
    /// </summary>
    public long? Bytes { get; set; }

    /// <summary>
    /// Whether it's starred (in the Starred folder).
    /// </summary>
    public bool IsStarred { get; set; }

    /// <summary>
    /// <c>saving</c>, <c>saved</c> or <c>failed</c>.
    /// </summary>
    public string Save { get; set; } = "saved";

    /// <summary>
    /// <c>listening</c> (waiting for a name to start), <c>talking</c> or
    /// <c>transcribing</c> while naming by voice is busy with it; null otherwise.
    /// </summary>
    public string? Naming { get; set; }

    /// <summary>
    /// While listening: how long it waits for the name to start, for the countdown.
    /// </summary>
    public int? ListenMs { get; set; }

    /// <summary>
    /// Where to load its thumbnail from; it changes with the picture. Null until there is one.
    /// </summary>
    public string? ThumbnailUrl { get; set; }
}

/// <summary>
/// The second monitor, the one "Main only" detaches.
/// </summary>
public class PcDisplay
{
    /// <summary>
    /// Its name, such as "24G1WG4".
    /// </summary>
    public string SecondName { get; set; } = string.Empty;

    /// <summary>
    /// Whether Windows sees it plugged in.
    /// </summary>
    public bool IsConnected { get; set; }

    /// <summary>
    /// Whether Windows is driving it: false while detached ("Main only").
    /// </summary>
    public bool IsActive { get; set; }
}

/// <summary>
/// Turning the PC on from the Pi.
/// </summary>
public class PcPower
{
    /// <summary>
    /// Whether "Turn on PC" is set up (the PC's MAC address is configured).
    /// </summary>
    public bool CanWake { get; set; }

    /// <summary>
    /// When the last wake packet went out, while the PC hasn't connected since and the
    /// wait hasn't run out; null otherwise. The kiosk shows "Waking…" while it's set.
    /// </summary>
    public DateTimeOffset? WakeSentAt { get; set; }
}

/// <summary>
/// The body of <c>PUT /api/pc/display/mode</c>.
/// </summary>
public class PcDisplayModeRequest
{
    /// <summary>
    /// <c>both</c> or <c>mainOnly</c>.
    /// </summary>
    public string? Mode { get; set; }
}

/// <summary>
/// The link between the Pi and the agent.
/// </summary>
public class PcAgentStatus
{
    /// <summary>
    /// The link state. <see cref="DiscordAgentLinkState.Lost"/> means the PC stopped
    /// answering: it is asleep or off, or the network dropped.
    /// </summary>
    public DiscordAgentLinkState Link { get; set; } = DiscordAgentLinkState.Offline;

    /// <summary>
    /// When anything was last received from the agent, or null if never.
    /// </summary>
    public DateTimeOffset? LastSeenAt { get; set; }
}

/// <summary>
/// The PC's outputs and the default output's volume.
/// </summary>
public class PcAudio
{
    /// <summary>
    /// Every active output. Labelled ones come first, in the PC's configured order: they
    /// are the pair the one-tap switch flips between.
    /// </summary>
    public List<PcAudioOutput> Outputs { get; set; } = new();

    /// <summary>
    /// The default output's master volume, 0–100.
    /// </summary>
    public int Volume { get; set; }

    /// <summary>
    /// Whether the default output is muted.
    /// </summary>
    public bool IsMuted { get; set; }
}

/// <summary>
/// One output device.
/// </summary>
public class PcAudioOutput
{
    /// <summary>
    /// Windows' endpoint ID; pass it to <c>PUT /api/pc/audio/output</c>.
    /// </summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>
    /// Windows' name for it.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// The short name configured on the PC, such as "Speakers"; null if none.
    /// </summary>
    public string? Label { get; set; }

    /// <summary>
    /// Whether it is the default output.
    /// </summary>
    public bool IsDefault { get; set; }
}

/// <summary>
/// One app's audio, for the mixer.
/// </summary>
public class PcAudioSession
{
    /// <summary>
    /// Identifies the app while it runs.
    /// </summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>
    /// The app's name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Its volume, 0–100.
    /// </summary>
    public int Volume { get; set; }

    /// <summary>
    /// Whether it is muted.
    /// </summary>
    public bool IsMuted { get; set; }

    /// <summary>
    /// Whether it is making sound right now.
    /// </summary>
    public bool IsActive { get; set; }
}

/// <summary>
/// What's playing on the PC, in any app.
/// </summary>
public class PcMedia
{
    /// <summary>
    /// The app's name, such as "Chrome".
    /// </summary>
    public string AppName { get; set; } = string.Empty;

    /// <summary>
    /// The track or video title.
    /// </summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>
    /// The artist or channel, if given.
    /// </summary>
    public string? Artist { get; set; }

    /// <summary>
    /// The album, if given.
    /// </summary>
    public string? AlbumTitle { get; set; }

    /// <summary>
    /// Whether it is playing.
    /// </summary>
    public bool IsPlaying { get; set; }

    /// <summary>
    /// Whether play/pause works.
    /// </summary>
    public bool CanPlayPause { get; set; }

    /// <summary>
    /// Whether skipping forward works.
    /// </summary>
    public bool CanNext { get; set; }

    /// <summary>
    /// Whether skipping back works.
    /// </summary>
    public bool CanPrevious { get; set; }

    /// <summary>
    /// Whether this is the Spotify app. The kiosk then uses Spotify's own, richer state.
    /// </summary>
    public bool IsSpotify { get; set; }

    /// <summary>
    /// Where to load the artwork from; it changes with the artwork. Null if there is none.
    /// </summary>
    public string? ArtworkUrl { get; set; }
}

/// <summary>
/// The body of <c>PUT /api/pc/audio/output</c>.
/// </summary>
public class PcOutputRequest
{
    /// <summary>
    /// The output to make the default: a <see cref="PcAudioOutput.Id"/>.
    /// </summary>
    public string? DeviceId { get; set; }
}
