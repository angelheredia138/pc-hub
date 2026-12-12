using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;

namespace PcHubAgent.Voice;

/// <summary>
/// Presses "Play" in the Riot Client, so "open Valorant" starts the game and not just the
/// client: the same local call the client's own button makes. The client writes its port
/// and password to a lockfile; the API only listens on this PC.
/// </summary>
public static class RiotPlay
{
    /// <summary>How long to keep trying while the client starts (and maybe updates).</summary>
    private static readonly TimeSpan GiveUpAfter = TimeSpan.FromSeconds(90);

    private static readonly TimeSpan Every = TimeSpan.FromSeconds(2);

    private static string LockfilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Riot Games", "Riot Client", "Config", "lockfile");

    /// <summary>
    /// Keeps asking the Riot Client to launch <paramref name="product"/> until it says yes,
    /// the game is running, or it gives up. Runs in the background; never throws.
    /// </summary>
    /// <param name="product">The product ("valorant").</param>
    /// <param name="gameProcesses">The game's process names: once one runs, it's done.</param>
    /// <param name="log">Where to say what happened.</param>
    public static void InBackground(string product, IReadOnlyCollection<string> gameProcesses, Action<string> log) =>
        _ = Task.Run(async () =>
        {
            try
            {
                log(await PressAsync(product, gameProcesses));
            }
            catch (Exception ex)
            {
                log($"Riot Play failed: {ex.Message}");
            }
        });

    private static async Task<string> PressAsync(string product, IReadOnlyCollection<string> gameProcesses)
    {
        using var handler = new HttpClientHandler
        {
            // The client's certificate is its own, for 127.0.0.1 only.
            ServerCertificateCustomValidationCallback = (request, _, _, _) => request.RequestUri?.IsLoopback == true
        };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(5) };
        var until = DateTime.UtcNow + GiveUpAfter;
        while (DateTime.UtcNow < until)
        {
            if (gameProcesses.Any(n => Process.GetProcessesByName(n).Length > 0))
            {
                return $"{product} is running";
            }

            if (ReadLockfile() is { } door)
            {
                try
                {
                    using var request = new HttpRequestMessage(
                        HttpMethod.Post, $"https://127.0.0.1:{door.Port}/product-launcher/v1/products/{product}/patchlines/live");
                    request.Headers.Authorization = new AuthenticationHeaderValue(
                        "Basic", Convert.ToBase64String(Encoding.ASCII.GetBytes($"riot:{door.Password}")));
                    using var response = await http.SendAsync(request);
                    if (response.IsSuccessStatusCode)
                    {
                        return $"Pressed Play on {product}";
                    }
                }
                catch (HttpRequestException)
                {
                    // Still starting, or an old lockfile: try again.
                }
                catch (TaskCanceledException)
                {
                }
            }

            await Task.Delay(Every);
        }

        return $"Gave up pressing Play on {product}";
    }

    /// <summary>"Riot Client:pid:port:password:https".</summary>
    private static (int Port, string Password)? ReadLockfile()
    {
        try
        {
            using var stream = new FileStream(LockfilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            var parts = reader.ReadToEnd().Trim().Split(':');
            return parts.Length >= 4 && int.TryParse(parts[2], out var port) ? (port, parts[3]) : null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }
}
