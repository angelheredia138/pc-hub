using System.ComponentModel.DataAnnotations;

namespace PcHubAgent.Configuration;

/// <summary>
/// The Discord application this agent authorizes as.
/// </summary>
public class DiscordAppOptions
{
    /// <summary>
    /// The configuration section name.
    /// </summary>
    public const string SectionName = "Discord";

    /// <summary>
    /// The Discord application's client ID.
    /// </summary>
    [Required(AllowEmptyStrings = false, ErrorMessage = "Discord:ClientId is required.")]
    public string ClientId { get; set; } = string.Empty;

    /// <summary>
    /// The Discord application's client secret. Set it in appsettings.Local.json, never
    /// in appsettings.json.
    /// </summary>
    [Required(AllowEmptyStrings = false, ErrorMessage = "Discord:ClientSecret is required.")]
    public string ClientSecret { get; set; } = string.Empty;

    /// <summary>
    /// The redirect URI registered on the application. The RPC flow never actually
    /// redirects, but the token exchange requires it to match.
    /// </summary>
    [Required(AllowEmptyStrings = false)]
    public string RedirectUri { get; set; } = "http://127.0.0.1";

    /// <summary>
    /// Refresh the access token once it is this close to expiry. Tokens last 7 days.
    /// </summary>
    [Range(typeof(TimeSpan), "00:05:00", "7.00:00:00")]
    public TimeSpan RefreshMargin { get; set; } = TimeSpan.FromDays(1);

    /// <summary>
    /// How long Discord rings. Discord sends no event when a ring stops, so the ring is
    /// ended on the Pi, and an ignored ring unmuted, this long after it started. Measured
    /// live (2026-11-27): Discord stops ringing about 30–31.5 s after its notification.
    /// </summary>
    [Range(typeof(TimeSpan), "00:00:10", "00:10:00")]
    public TimeSpan IncomingCallTimeout { get; set; } = TimeSpan.FromSeconds(33);

    /// <summary>
    /// Log every RPC event Discord sends, with message text redacted. For diagnosing
    /// what Discord does and doesn't report; off by default because it is noisy.
    /// </summary>
    public bool LogRawEvents { get; set; }

    /// <summary>
    /// Pass Discord's message notifications to the Pi, which shows them as toasts with
    /// their images and GIFs. Off keeps message text from leaving the PC.
    /// </summary>
    public bool ForwardMessageNotifications { get; set; } = true;
}

/// <summary>
/// The link from this agent to the Pi.
/// </summary>
public class PiLinkOptions : IValidatableObject
{
    /// <inheritdoc />
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!string.IsNullOrWhiteSpace(CertificateSha256) && Transport.CertificatePin.Parse(CertificateSha256) == null)
        {
            yield return new ValidationResult(
                "Pi:CertificateSha256 must be a SHA-256 fingerprint (64 hex digits, colons optional).",
                new[] { nameof(CertificateSha256) });
        }
    }

    /// <summary>
    /// The configuration section name.
    /// </summary>
    public const string SectionName = "Pi";

    /// <summary>
    /// The Pi's agent endpoint: <c>wss://10.0.0.49:5001/api/discord/agent</c> with TLS,
    /// or <c>ws://…:5000/…</c> without (which sends the token in the clear).
    /// </summary>
    [Required(AllowEmptyStrings = false, ErrorMessage = "Pi:Url is required.")]
    [RegularExpression(@"^wss?://.+", ErrorMessage = "Pi:Url must be a ws:// or wss:// URL.")]
    public string Url { get; set; } = string.Empty;

    /// <summary>
    /// The SHA-256 fingerprint of the Pi's self-signed certificate, for <c>wss://</c>
    /// URLs. When set, that exact certificate is accepted and nothing else; when empty,
    /// ordinary certificate validation applies (which a self-signed certificate fails).
    /// </summary>
    public string CertificateSha256 { get; set; } = string.Empty;

    /// <summary>
    /// The shared bearer token. Must match <c>DiscordAgent:AgentToken</c> on the Pi.
    /// </summary>
    [Required(AllowEmptyStrings = false, ErrorMessage = "Pi:AgentToken is required.")]
    [MinLength(32, ErrorMessage = "Pi:AgentToken must be at least 32 characters.")]
    public string AgentToken { get; set; } = string.Empty;

    /// <summary>
    /// Reconnect if nothing arrives from the Pi for this long. The Pi pings every 15 s.
    /// </summary>
    [Range(typeof(TimeSpan), "00:00:10", "00:10:00")]
    public TimeSpan ReceiveTimeout { get; set; } = TimeSpan.FromSeconds(45);

    /// <summary>
    /// The first reconnect delay after the link drops.
    /// </summary>
    [Range(typeof(TimeSpan), "00:00:00.100", "00:01:00")]
    public TimeSpan ReconnectInitialDelay { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The longest reconnect delay.
    /// </summary>
    [Range(typeof(TimeSpan), "00:00:01", "00:10:00")]
    public TimeSpan ReconnectMaxDelay { get; set; } = TimeSpan.FromSeconds(30);
}

/// <summary>
/// Where the agent keeps its token store, key ring and logs.
/// </summary>
public class AgentStorageOptions
{
    /// <summary>
    /// The configuration section name.
    /// </summary>
    public const string SectionName = "Storage";

    /// <summary>
    /// The data directory. Empty means <c>%LOCALAPPDATA%\PcHubAgent</c>.
    /// </summary>
    public string DataDirectory { get; set; } = string.Empty;

    /// <summary>
    /// Resolves the data directory.
    /// </summary>
    /// <returns>An absolute path.</returns>
    public string ResolveDataDirectory()
    {
        return string.IsNullOrWhiteSpace(DataDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PcHubAgent")
            : Path.GetFullPath(Environment.ExpandEnvironmentVariables(DataDirectory));
    }
}

/// <summary>
/// The PC's audio: which outputs the hub's one-tap switch flips between, and what to
/// call them.
/// </summary>
public class AudioOptions
{
    /// <summary>
    /// The configuration section name.
    /// </summary>
    public const string SectionName = "Audio";

    /// <summary>
    /// The labelled outputs, in the order the hub shows them. Windows names outputs after
    /// the hardware ("XV240Y X1 (NVIDIA High Definition Audio)"), which says nothing about
    /// which one is the speakers, so each gets a short label here. Outputs that aren't
    /// listed still appear in the hub's Audio view under Windows' name.
    /// </summary>
    public List<AudioOutputLabel> Outputs { get; set; } = new();
}

/// <summary>
/// A short name for one output.
/// </summary>
public class AudioOutputLabel
{
    /// <summary>
    /// What the hub calls it, such as "Speakers".
    /// </summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>
    /// Part of Windows' name for it, matched ignoring case, such as "XV240Y". The first
    /// active output whose name contains it gets the label.
    /// </summary>
    public string Match { get; set; } = string.Empty;
}

/// <summary>
/// The PC's monitors: which one is the second monitor, the one the hub's Display tile
/// detaches for gaming.
/// </summary>
public class DisplayOptions
{
    /// <summary>
    /// The configuration section name.
    /// </summary>
    public const string SectionName = "Display";

    /// <summary>
    /// Part of the second monitor's name, matched ignoring case, such as "24G1WG4". Empty
    /// turns the Display tile off. <c>--list-outputs</c> prints the monitors' names.
    /// </summary>
    public string SecondMonitor { get; set; } = string.Empty;
}

/// <summary>
/// Listening to the music playing, so Bobo bops to it.
/// </summary>
public class LevelsOptions
{
    /// <summary>
    /// The configuration section name.
    /// </summary>
    public const string SectionName = "Levels";

    /// <summary>
    /// Whether the agent listens to Spotify's sound and sends how loud it is. Off, Bobo
    /// stands still with his headphones on and the equalizer stays hidden.
    /// </summary>
    public bool Enabled { get; set; } = true;
}

/// <summary>
/// The phone's sounds on the PC. Paths to .wav files; empty turns that sound off.
/// </summary>
public class SoundOptions
{
    /// <summary>
    /// The configuration section name.
    /// </summary>
    public const string SectionName = "Sounds";

    /// <summary>Played once for a text.</summary>
    public string Text { get; set; } = @"C:\Windows\Media\Windows Notify Messaging.wav";

    /// <summary>Looped while the phone rings.</summary>
    public string Ring { get; set; } = @"C:\Windows\Media\Ring06.wav";

    /// <summary>The longest the ring loops if the Pi never says the call stopped.</summary>
    public TimeSpan MaxRing { get; set; } = TimeSpan.FromSeconds(45);
}
