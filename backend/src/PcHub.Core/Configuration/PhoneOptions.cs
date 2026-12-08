namespace PcHub.Core.Configuration;

/// <summary>
/// iPhone notifications, relayed from the phone over Bluetooth (Apple Notification
/// Center Service) by ancs4linux and the bridge in <c>deploy/phone-bridge.py</c>.
/// </summary>
public class PhoneOptions
{
    /// <summary>
    /// The configuration section name in appsettings.json.
    /// </summary>
    public const string SectionName = "Phone";

    /// <summary>
    /// Whether phone notifications are accepted and shown.
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// The app shown when <see cref="AllowedApps"/> is empty: Messages (texts and iMessages).
    /// </summary>
    public const string MessagesAppId = "com.apple.MobileSMS";

    /// <summary>
    /// The iOS bundle ids whose notifications are shown; everything else is dropped on
    /// arrival. Empty means Messages only. (Left empty rather than defaulted here: the
    /// configuration binder appends to an array's default instead of replacing it.)
    /// </summary>
    public string[] AllowedApps { get; set; } = [];

    /// <summary>
    /// The apps actually allowed, with the Messages default applied.
    /// </summary>
    public IReadOnlyCollection<string> EffectiveAllowedApps =>
        AllowedApps.Length > 0 ? AllowedApps : [MessagesAppId];

    /// <summary>
    /// Whether calls are shown, from any app that rings through iOS's call screen (Phone,
    /// FaceTime, WhatsApp...): a full-screen ring while the phone rings, and missed calls
    /// alongside the texts. Independent of <see cref="AllowedApps"/>.
    /// </summary>
    public bool ShowCalls { get; set; } = true;

    /// <summary>
    /// Folder of contact photos, with a <c>contacts.json</c> mapping each contact name to
    /// a photo file in it: <c>{ "kit ♡": "kit.png" }</c>. Relative paths resolve against
    /// the app's folder. Keep it on the Pi only — the repository is public.
    /// </summary>
    public string ContactPhotosDirectory { get; set; } = "contacts";

    /// <summary>
    /// The address a phone on the LAN uses to reach the hub, for the "add a contact
    /// photo" QR code, e.g. <c>http://10.0.0.49:5000</c>. Empty means work it out: the
    /// Pi's own LAN address and the port the screen is using.
    /// </summary>
    public string? PublicBaseUrl { get; set; }

    /// <summary>
    /// Whether the browser stream requires a logged-in session. Texts are private, and
    /// Kestrel listens on every interface; turn this off only for local testing.
    /// </summary>
    public bool RequireSpotifySession { get; set; } = true;
}
