using System.Runtime.InteropServices;
using Microsoft.Extensions.Options;
using PcHubAgent.Configuration;
using PcHubAgent.Models;
using PcHubAgent.State;

namespace PcHubAgent.Pc;

/// <summary>
/// Told by the Pi (<c>levels.watch</c>) that the hub's screen is watching the music.
/// </summary>
public interface ILevelsWatch
{
    /// <summary>
    /// The screen is watching: listen to Spotify for the next two minutes.
    /// </summary>
    void Watch();
}

/// <summary>
/// Listens to the song Spotify is playing, for Bobo. While the hub's screen watches (the
/// Pi says so every 30 s) and Spotify is making sound on this PC, it listens to Spotify
/// alone (<see cref="AppAudioCapture"/>) and sends how loud each band is, 30 times a
/// second (<see cref="LevelMeter"/>): Bobo bops to it, and the equalizer behind him
/// shows it. It stops 10 s after Spotify goes quiet, or 2 minutes after the Pi last said
/// the screen was watching, and never runs with <see cref="LevelsOptions.Enabled"/> off.
/// </summary>
public sealed class LevelsService : BackgroundService, ILevelsWatch
{
    /// <summary>The app it listens to: the hub shows Spotify's songs.</summary>
    private const string MusicApp = "Spotify";

    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(2);

    /// <summary>A pause shorter than this keeps the capture running.</summary>
    private static readonly TimeSpan PauseGrace = TimeSpan.FromSeconds(10);

    /// <summary>After Windows refuses to capture Spotify, wait this long before asking again.</summary>
    private static readonly TimeSpan RetryAfterRefusal = TimeSpan.FromMinutes(1);

    /// <summary>The Pi says the screen is watching every 30 s; this long without it, it's stopped.</summary>
    private static readonly TimeSpan WatchGrace = TimeSpan.FromMinutes(2);

    private readonly LevelMeter Levels;
    private readonly LevelsOptions Options;
    private readonly ILogger<LevelsService> Logger;
    private readonly object Gate = new();

    // Under Gate: when the Pi last said the screen was watching.
    private DateTimeOffset WatchedAt = DateTimeOffset.MinValue;

    private AppAudioCapture? Capture;
    private DateTimeOffset LastSoundAt;
    private DateTimeOffset RetryAt;

    /// <summary>
    /// Initializes a new instance of the <see cref="LevelsService"/> class.
    /// </summary>
    /// <param name="events">Where the levels go: straight to the Pi.</param>
    /// <param name="options">Whether it's on.</param>
    /// <param name="logger">The logger instance.</param>
    public LevelsService(IAgentEventSink events, IOptions<LevelsOptions> options, ILogger<LevelsService> logger)
    {
        Levels = new LevelMeter(AppAudioCapture.SampleRate, levels => events.Publish(new AudioLevelsEvent(0, levels)));
        Options = options.Value;
        Logger = logger;
    }

    /// <inheritdoc />
    public void Watch()
    {
        lock (Gate)
        {
            WatchedAt = DateTimeOffset.UtcNow;
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!Options.Enabled)
        {
            Logger.LogInformation("Music levels are off; Bobo stands still to music");
            return;
        }

        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
        {
            Logger.LogInformation("Music levels need Windows 10 2004 or later");
            return;
        }

        using var timer = new PeriodicTimer(Tick);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await CheckAsync();
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        finally
        {
            StopListening();
        }
    }

    private async Task CheckAsync()
    {
        var now = DateTimeOffset.UtcNow;
        bool watched;
        lock (Gate)
        {
            watched = now - WatchedAt < WatchGrace;
        }

        if (!watched)
        {
            StopListening();
            return;
        }

        var pid = MusicProcess.Find(MusicApp);
        if (pid != null)
        {
            LastSoundAt = now;
        }

        if (Capture != null && (Capture.HasFailed || HasExited(Capture.ProcessId)))
        {
            StopListening();
        }

        if (Capture == null)
        {
            if (pid != null && now >= RetryAt)
            {
                await StartListeningAsync(pid.Value, now);
            }
        }
        else if (now - LastSoundAt > PauseGrace)
        {
            StopListening();
        }
    }

    private async Task StartListeningAsync(int pid, DateTimeOffset now)
    {
        try
        {
            Levels.Reset();
            Capture = await AppAudioCapture.StartAsync(pid, (samples, count, _) => Levels.Add(samples.AsSpan(0, count)));
            Logger.LogInformation("Listening to Spotify for Bobo");
        }
        catch (Exception ex) when (ex is COMException or TimeoutException or InvalidCastException)
        {
            Logger.LogWarning(ex, "Windows wouldn't let the agent hear Spotify; trying again in a minute");
            RetryAt = now + RetryAfterRefusal;
        }
    }

    private static bool HasExited(int pid)
    {
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(pid);
            return process.HasExited;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return true; // Spotify restarted: hear the new one
        }
    }

    private void StopListening()
    {
        if (Capture == null)
        {
            return;
        }

        Capture.Dispose();
        Capture = null;
        Levels.Hush(); // bars down, Bobo still
        Logger.LogInformation("Stopped listening to Spotify");
    }
}
