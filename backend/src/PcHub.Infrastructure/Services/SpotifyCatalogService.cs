using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using PcHub.Core.Constants;
using PcHub.Core.Interfaces;

namespace PcHub.Infrastructure.Services;

/// <summary>
/// <see cref="ISpotifyCatalogService"/> over Spotify's Web API, with a typed HttpClient.
/// </summary>
public sealed class SpotifyCatalogService : ISpotifyCatalogService
{
    /// <summary>How many of each kind a search asks for.</summary>
    private const int SearchLimit = 5;

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private readonly HttpClient HttpClient;
    private readonly ILogger<SpotifyCatalogService> Logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="SpotifyCatalogService"/> class.
    /// </summary>
    /// <param name="httpClient">The HTTP client injected via typed client registration.</param>
    /// <param name="logger">The logger instance.</param>
    public SpotifyCatalogService(HttpClient httpClient, ILogger<SpotifyCatalogService> logger)
    {
        HttpClient = httpClient;
        Logger = logger;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SpotifyItem>> SearchAsync(
        string accessToken, string query, IReadOnlyCollection<SpotifyItemKind> kinds, CancellationToken cancellationToken)
    {
        var types = string.Join(',', kinds.Select(k => k.ToString().ToLowerInvariant()));
        var url = $"{SpotifyConstants.ApiBaseUrl}/search?q={Uri.EscapeDataString(query)}&type={types}&limit={SearchLimit}";
        using var response = await HttpClient.SendAsync(Request(HttpMethod.Get, url, accessToken), cancellationToken);
        await SpotifyResponseGuard.EnsureSuccessAsync(response, "Search", Logger, cancellationToken);
        var page = await response.Content.ReadFromJsonAsync<SearchDto>(JsonOptions, cancellationToken);

        var found = new List<SpotifyItem>();
        found.AddRange((page?.Artists?.Items ?? []).Where(Usable).Select(a => new SpotifyItem(SpotifyItemKind.Artist, a!.Uri!, a.Name!)));
        found.AddRange((page?.Albums?.Items ?? []).Where(Usable).Select(a => new SpotifyItem(SpotifyItemKind.Album, a!.Uri!, a.Name!, FirstArtist(a.Artists))));
        found.AddRange((page?.Tracks?.Items ?? []).Where(Usable).Select(t => new SpotifyItem(SpotifyItemKind.Track, t!.Uri!, t.Name!, FirstArtist(t.Artists))));
        return found;
    }

    /// <inheritdoc />
    public async Task PlayItemAsync(string accessToken, SpotifyItem item, CancellationToken cancellationToken)
    {
        object body = item.Kind == SpotifyItemKind.Track ? new { uris = new[] { item.Uri } } : new { context_uri = item.Uri };
        var request = Request(HttpMethod.Put, SpotifyConstants.PlayUrl, accessToken);
        request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        using var response = await HttpClient.SendAsync(request, cancellationToken);
        await SpotifyResponseGuard.EnsureSuccessAsync(response, "Play item", Logger, cancellationToken);
    }

    /// <inheritdoc />
    public async Task SetShuffleAsync(string accessToken, bool on, CancellationToken cancellationToken)
    {
        var url = $"{SpotifyConstants.ShuffleUrl}?state={(on ? "true" : "false")}";
        using var response = await HttpClient.SendAsync(Request(HttpMethod.Put, url, accessToken), cancellationToken);
        await SpotifyResponseGuard.EnsureSuccessAsync(response, "Set shuffle", Logger, cancellationToken);
    }

    /// <inheritdoc />
    public async Task SetRepeatAsync(string accessToken, string mode, CancellationToken cancellationToken)
    {
        if (mode is not ("track" or "context" or "off"))
        {
            throw new ArgumentException("Repeat is track, context or off.", nameof(mode));
        }

        var url = $"{SpotifyConstants.PlayerBaseUrl}/repeat?state={mode}";
        using var response = await HttpClient.SendAsync(Request(HttpMethod.Put, url, accessToken), cancellationToken);
        await SpotifyResponseGuard.EnsureSuccessAsync(response, "Set repeat", Logger, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<SpotifyItem?> GetContextAsync(string accessToken, string contextUri, CancellationToken cancellationToken)
    {
        // "spotify:playlist:id", "spotify:album:id", "spotify:artist:id".
        var parts = contextUri.Split(':');
        if (parts.Length != 3 || parts[0] != "spotify" || parts[2].Length == 0 || !parts[2].All(char.IsLetterOrDigit))
        {
            return null;
        }

        var kind = parts[1] switch
        {
            "playlist" => SpotifyItemKind.Playlist,
            "album" => SpotifyItemKind.Album,
            "artist" => SpotifyItemKind.Artist,
            _ => (SpotifyItemKind?)null
        };
        if (kind == null)
        {
            return null;
        }

        var url = $"{SpotifyConstants.ApiBaseUrl}/{parts[1]}s/{parts[2]}" + (kind == SpotifyItemKind.Playlist ? "?fields=name" : string.Empty);
        using var response = await HttpClient.SendAsync(Request(HttpMethod.Get, url, accessToken), cancellationToken);
        await SpotifyResponseGuard.EnsureSuccessAsync(response, "Get context", Logger, cancellationToken);
        var named = await response.Content.ReadFromJsonAsync<NamedDto>(JsonOptions, cancellationToken);
        return string.IsNullOrWhiteSpace(named?.Name) ? null : new SpotifyItem(kind.Value, contextUri, named.Name);
    }

    private static bool Usable(NamedDto? item) => !string.IsNullOrEmpty(item?.Uri) && !string.IsNullOrEmpty(item.Name);

    private static string? FirstArtist(List<NamedDto?>? artists) => artists?.FirstOrDefault(a => !string.IsNullOrEmpty(a?.Name))?.Name;

    private static HttpRequestMessage Request(HttpMethod method, string url, string accessToken)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return request;
    }

    private sealed class SearchDto
    {
        public PageDto? Artists { get; set; }

        public PageDto? Albums { get; set; }

        public PageDto? Tracks { get; set; }
    }

    private sealed class PageDto
    {
        // Spotify can put nulls in search pages.
        public List<NamedDto?>? Items { get; set; }
    }

    private sealed class NamedDto
    {
        public string? Name { get; set; }

        public string? Uri { get; set; }

        [JsonPropertyName("artists")]
        public List<NamedDto?>? Artists { get; set; }
    }
}
