using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using PcHub.Core.Models;
using PcHub.Infrastructure.Phone;
using PcHub.Infrastructure.Settings;
using Xunit;

namespace PcHub.Tests;

/// <summary>
/// Covers the settings file (defaults, normalizing, surviving a restart) and the photo
/// upload links that gate the phone's page.
/// </summary>
public sealed class HubSettingsTests : IDisposable
{
    private readonly string Folder = Path.Combine(Path.GetTempPath(), "hub-settings-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(Folder))
        {
            Directory.Delete(Folder, recursive: true);
        }
    }

    private FileHubSettingsStore CreateStore() =>
        new(Path.Combine(Folder, FileHubSettingsStore.FileName), NullLogger<FileHubSettingsStore>.Instance);

    [Fact]
    public void DefaultsWhenNothingWasSaved()
    {
        var settings = CreateStore().Get();

        Assert.Equal("classic", settings.Theme);
        Assert.False(settings.AlbumTint);
        Assert.Equal(HubSettings.KnownTiles, settings.Tiles.Select(t => t.Id));
        Assert.All(settings.Tiles, t => Assert.True(t.Visible));
    }

    [Fact]
    public void SavedSettingsSurviveARestart()
    {
        CreateStore().Save(new HubSettings
        {
            Theme = "ocean",
            AlbumTint = true,
            Tiles =
            [
                new TileSetting { Id = "power", Visible = true },
                new TileSetting { Id = "music", Visible = false },
            ],
        });

        var reloaded = CreateStore().Get();

        Assert.Equal("ocean", reloaded.Theme);
        Assert.True(reloaded.AlbumTint);
        Assert.Equal(["power", "music", "discord", "audio", "display", "clips"], reloaded.Tiles.Select(t => t.Id));
        Assert.False(reloaded.Tiles[1].Visible);
    }

    [Fact]
    public void AFileFromBeforeBoboShowsBoboAndNoCover()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(
            Path.Combine(Folder, FileHubSettingsStore.FileName),
            """{ "theme": "ocean", "albumTint": true, "ambientMinutes": 5, "pcSounds": true }""");

        var settings = CreateStore().Get();

        Assert.True(settings.Bobo);
        Assert.False(settings.CoverBackground);
        Assert.True(settings.AlbumTint);
    }

    [Fact]
    public void BoboOffAndTheCoverBackgroundSurviveARestart()
    {
        CreateStore().Save(new HubSettings { Bobo = false, CoverBackground = true });

        var reloaded = CreateStore().Get();

        Assert.False(reloaded.Bobo);
        Assert.True(reloaded.CoverBackground);
    }

    [Fact]
    public void HeartContactsAreTrimmedDeduplicatedAndCapped()
    {
        CreateStore().Save(new HubSettings { HeartContacts = [" Sam ", "", "sam", "B", "C", "D", "E", "F"] });

        var reloaded = CreateStore().Get();

        Assert.Equal(["Sam", "B", "C", "D", "E"], reloaded.HeartContacts);
        Assert.Empty(new HubSettings().HeartContacts);
    }

    [Fact]
    public void AnUnknownHeadphoneColourBecomesTheDefault()
    {
        Assert.Equal("white", FileHubSettingsStore.Normalize(new HubSettings { BoboHeadphones = "white" }).BoboHeadphones);
        Assert.Equal("charcoal", FileHubSettingsStore.Normalize(new HubSettings { BoboHeadphones = "gold" }).BoboHeadphones);
        Assert.Equal("charcoal", FileHubSettingsStore.Normalize(new HubSettings { BoboHeadphones = null! }).BoboHeadphones);
    }

    [Fact]
    public void TheCoverBackgroundTakesThePlaceOfTheTint()
    {
        var saved = FileHubSettingsStore.Normalize(new HubSettings { AlbumTint = true, CoverBackground = true });

        Assert.True(saved.CoverBackground);
        Assert.False(saved.AlbumTint);
    }

    [Fact]
    public void DropsUnknownAndRepeatedTilesAndAddsMissingOnes()
    {
        var saved = FileHubSettingsStore.Normalize(new HubSettings
        {
            Tiles =
            [
                new TileSetting { Id = "audio", Visible = false },
                new TileSetting { Id = "lights", Visible = true },
                new TileSetting { Id = "audio", Visible = true },
            ],
        });

        Assert.Equal(["audio", "music", "discord", "display", "clips", "power"], saved.Tiles.Select(t => t.Id));
        Assert.False(saved.Tiles[0].Visible);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Ocean")]
    [InlineData("../../etc")]
    [InlineData("a-very-long-theme-name-that-goes-on-and-on")]
    public void ReplacesAThemeIdThatDoesNotLookLikeOne(string theme)
    {
        Assert.Equal("classic", FileHubSettingsStore.Normalize(new HubSettings { Theme = theme }).Theme);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(5, 5)]
    [InlineData(3, 2)]
    [InlineData(-1, 2)]
    public void KeepsOnlyAnOfferedAmbientDelay(int chosen, int saved)
    {
        Assert.Equal(saved, FileHubSettingsStore.Normalize(new HubSettings { AmbientMinutes = chosen }).AmbientMinutes);
    }

    [Fact]
    public void AFileFromBeforeAmbientModeGetsTheDefaultDelay()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(Path.Combine(Folder, FileHubSettingsStore.FileName), """{ "theme": "rose", "albumTint": false }""");

        Assert.Equal(HubSettings.DefaultAmbientMinutes, CreateStore().Get().AmbientMinutes);
    }

    [Fact]
    public void AFileFromBeforePcSoundsHasThemOn()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(Path.Combine(Folder, FileHubSettingsStore.FileName), """{ "theme": "rose", "albumTint": false }""");

        Assert.True(CreateStore().Get().PcSounds);
    }

    [Fact]
    public void TurningPcSoundsOffIsKept()
    {
        Assert.False(FileHubSettingsStore.Normalize(new HubSettings { PcSounds = false }).PcSounds);
    }

    [Fact]
    public void FallsBackToDefaultsWhenTheFileIsBroken()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(Path.Combine(Folder, FileHubSettingsStore.FileName), "{ not json");

        Assert.Equal("classic", CreateStore().Get().Theme);
    }

    [Fact]
    public void AnUploadLinkWorksUntilItExpires()
    {
        var clock = new FakeTimeProvider();
        var links = new PhotoUploadLinks(clock);
        var (token, expiresAt) = links.Open();

        Assert.Equal(expiresAt, links.ExpiresAt(token));
        Assert.Null(links.ExpiresAt("0123456789abcdef0123456789abcdef"));

        clock.Advance(links.Lifetime);
        Assert.Null(links.ExpiresAt(token));
    }

    [Fact]
    public void OpeningOrClosingALinkEndsTheLastOne()
    {
        var links = new PhotoUploadLinks();
        var (first, _) = links.Open();
        var (second, _) = links.Open();

        Assert.Null(links.ExpiresAt(first));
        Assert.NotNull(links.ExpiresAt(second));

        links.Close();
        Assert.Null(links.ExpiresAt(second));
    }
}
