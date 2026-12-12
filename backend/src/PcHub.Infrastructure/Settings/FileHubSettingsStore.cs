using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PcHub.Core.Configuration;
using PcHub.Core.Interfaces;
using PcHub.Core.Models;
using PcHub.Infrastructure.Session;

namespace PcHub.Infrastructure.Settings;

/// <summary>
/// The hub's settings in <c>settings.json</c> in the data folder (next to the session
/// store), so a deploy, which replaces the app's files, leaves them alone.
/// </summary>
public sealed partial class FileHubSettingsStore : IHubSettingsStore
{
    /// <summary>The settings file's name inside the data folder.</summary>
    public const string FileName = "settings.json";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly string FilePath;
    private readonly ILogger<FileHubSettingsStore> Logger;
    private readonly object Gate = new();
    private HubSettings? Current;

    /// <summary>
    /// Initializes a new instance of the <see cref="FileHubSettingsStore"/> class.
    /// </summary>
    /// <param name="sessionOptions">The session options, which name the data folder.</param>
    /// <param name="logger">The logger instance.</param>
    public FileHubSettingsStore(IOptions<SessionSettings> sessionOptions, ILogger<FileHubSettingsStore> logger)
        : this(Path.Combine(SessionPaths.ResolveDataDirectory(sessionOptions.Value), FileName), logger)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="FileHubSettingsStore"/> class with
    /// an explicit file, for tests.
    /// </summary>
    internal FileHubSettingsStore(string filePath, ILogger<FileHubSettingsStore> logger)
    {
        FilePath = filePath;
        Logger = logger;
    }

    /// <inheritdoc />
    public HubSettings Get()
    {
        lock (Gate)
        {
            return Current ??= Load();
        }
    }

    /// <inheritdoc />
    public HubSettings Save(HubSettings settings)
    {
        var normalized = Normalize(settings);
        lock (Gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);

            // Written beside, then moved over, so a power cut mid-write leaves the old file.
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(normalized, Json));
            File.Move(temp, FilePath, overwrite: true);
            Current = normalized;
        }

        return normalized;
    }

    /// <summary>
    /// Makes settings safe to keep: a theme id that looks like one (else the default),
    /// known tiles only, each once, with any missing ones added at the end, shown, and an
    /// ambient delay from the offered choices (else the default).
    /// </summary>
    internal static HubSettings Normalize(HubSettings settings)
    {
        var theme = settings.Theme is { } themeId && ThemeIdPattern().IsMatch(themeId) ? themeId : HubSettings.DefaultTheme;

        var tiles = new List<TileSetting>();
        foreach (var tile in settings.Tiles ?? [])
        {
            if (tile is not null && HubSettings.KnownTiles.Contains(tile.Id) && tiles.All(t => t.Id != tile.Id))
            {
                tiles.Add(new TileSetting { Id = tile.Id, Visible = tile.Visible });
            }
        }

        foreach (var id in HubSettings.KnownTiles)
        {
            if (tiles.All(t => t.Id != id))
            {
                tiles.Add(new TileSetting { Id = id, Visible = true });
            }
        }

        var ambient = HubSettings.AmbientChoices.Contains(settings.AmbientMinutes)
            ? settings.AmbientMinutes
            : HubSettings.DefaultAmbientMinutes;

        return new HubSettings
        {
            Theme = theme,
            AlbumTint = settings.AlbumTint && !settings.CoverBackground,
            CoverBackground = settings.CoverBackground,
            Bobo = settings.Bobo,
            BoboHeadphones = HubSettings.BoboHeadphoneChoices.Contains(settings.BoboHeadphones)
                ? settings.BoboHeadphones
                : HubSettings.DefaultBoboHeadphones,
            Tiles = tiles,
            AmbientMinutes = ambient,
            PcSounds = settings.PcSounds,
            BoboVoice = settings.BoboVoice,
            BoboTalks = settings.BoboTalks,
            HeartContacts = (settings.HeartContacts ?? [])
                .Select(name => name?.Trim() ?? string.Empty)
                .Where(name => name.Length > 0)
                .Select(name => name.Length > 60 ? name[..60] : name)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(HubSettings.MaxHeartContacts)
                .ToList(),
        };
    }

    private HubSettings Load()
    {
        if (!File.Exists(FilePath))
        {
            return new HubSettings();
        }

        try
        {
            var saved = JsonSerializer.Deserialize<HubSettings>(File.ReadAllText(FilePath), Json);
            return Normalize(saved ?? new HubSettings());
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Logger.LogWarning(ex, "Could not read {File}; using the default settings", FilePath);
            return new HubSettings();
        }
    }

    [GeneratedRegex("^[a-z][a-z0-9-]{0,31}$")]
    private static partial Regex ThemeIdPattern();
}
