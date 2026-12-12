namespace PcHub.Core.Models;

/// <summary>
/// The hub's own settings, changed from its settings screen and kept on the Pi in
/// <c>data/settings.json</c>. Appliance settings, not per-browser ones: the kiosk's
/// profile can be reset, and these must survive it.
/// </summary>
public sealed record HubSettings
{
    /// <summary>The colour theme's id, such as <c>"classic"</c> or <c>"ocean"</c>.</summary>
    public string Theme { get; init; } = DefaultTheme;

    /// <summary>Whether the home background takes its colour from what's playing.</summary>
    public bool AlbumTint { get; init; }

    /// <summary>
    /// Whether the home background, while a song plays, is a blurred copy of its cover
    /// instead of the theme. Takes the place of <see cref="AlbumTint"/> when both are on.
    /// </summary>
    public bool CoverBackground { get; init; }

    /// <summary>
    /// Whether Bobo, the hub's little face, shows on the home and ambient screens. On
    /// unless turned off (a settings file from before Bobo has no value: on).
    /// </summary>
    public bool Bobo { get; init; } = true;

    /// <summary>
    /// The colour of Bobo's headphones while music plays: one of
    /// <see cref="BoboHeadphoneChoices"/>.
    /// </summary>
    public string BoboHeadphones { get; init; } = DefaultBoboHeadphones;

    /// <summary>The headphone colour when nothing has been chosen.</summary>
    public const string DefaultBoboHeadphones = "charcoal";

    /// <summary>The headphone colours the settings screen offers.</summary>
    public static readonly IReadOnlyList<string> BoboHeadphoneChoices = ["charcoal", "white", "deep"];

    /// <summary>The home tiles in display order, each shown or hidden.</summary>
    public IReadOnlyList<TileSetting> Tiles { get; init; } = DefaultTiles;

    /// <summary>
    /// Minutes without a touch before the home screen turns ambient (album art, or a big
    /// clock); 0 is off. One of <see cref="AmbientChoices"/>.
    /// </summary>
    public int AmbientMinutes { get; init; } = DefaultAmbientMinutes;

    /// <summary>
    /// Whether the PC plays a ding for a text and a ringtone for a call, through the
    /// agent. On unless turned off.
    /// </summary>
    public bool PcSounds { get; init; } = true;

    /// <summary>
    /// Whether the PC listens for "Bobo" on its mic (voice commands). On unless turned off;
    /// a settings file from before voice has no value: on.
    /// </summary>
    public bool BoboVoice { get; init; } = true;

    /// <summary>
    /// Whether Bobo answers out loud on the PC (questions, problems, "didn't catch that");
    /// off: every answer is a caption, as before he could talk.
    /// </summary>
    public bool BoboTalks { get; init; } = true;

    /// <summary>
    /// Senders whose texts make little hearts float around Bobo. Kept only in the Pi's
    /// settings file, never in the repo. At most <see cref="MaxHeartContacts"/>.
    /// </summary>
    public List<string> HeartContacts { get; init; } = [];

    /// <summary>How many heart contacts are kept.</summary>
    public const int MaxHeartContacts = 5;

    /// <summary>The ambient delay when nothing has been chosen.</summary>
    public const int DefaultAmbientMinutes = 2;

    /// <summary>The ambient delays the settings screen offers (0 is off).</summary>
    public static readonly IReadOnlyList<int> AmbientChoices = [0, 1, 2, 5, 10];

    /// <summary>The theme when nothing has been chosen: the original look.</summary>
    public const string DefaultTheme = "classic";

    /// <summary>The home tiles the hub knows, in their original order.</summary>
    public static readonly IReadOnlyList<string> KnownTiles = ["music", "discord", "audio", "display", "clips", "power"];

    /// <summary>Every known tile, shown, in the original order.</summary>
    public static IReadOnlyList<TileSetting> DefaultTiles { get; } =
        KnownTiles.Select(id => new TileSetting { Id = id, Visible = true }).ToArray();
}

/// <summary>One home tile: which, and whether it shows.</summary>
public sealed record TileSetting
{
    /// <summary>The tile's id, one of <see cref="HubSettings.KnownTiles"/>.</summary>
    public string Id { get; init; } = "";

    /// <summary>Whether the tile shows on the home screen.</summary>
    public bool Visible { get; init; } = true;
}
