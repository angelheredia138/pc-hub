using System.Diagnostics;
using PcHubAgent.Pc;

namespace PcHubAgent;

/// <summary>
/// <c>PcHubAgent --hear-levels [app] [seconds] [--every]</c>: listens to an app (Spotify
/// unless named) the way the agent does for Bobo, printing the levels it would send every
/// half second (with <c>--every</c>, every reading, 30 a second) and the CPU it cost. For checking the levels follow the music, and that it
/// stays cheap.
/// </summary>
public static class HearLevelsCommand
{
    /// <summary>
    /// Runs the command.
    /// </summary>
    /// <param name="args">The command line.</param>
    /// <returns>The process exit code.</returns>
    public static async Task<int> RunAsync(string[] args)
    {
        var rest = args.SkipWhile(a => !a.Equals("--hear-levels", StringComparison.OrdinalIgnoreCase)).Skip(1).ToArray();
        var every = rest.Contains("--every", StringComparer.OrdinalIgnoreCase);
        rest = rest.Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToArray();
        var app = rest.FirstOrDefault(a => !int.TryParse(a, out _)) ?? "Spotify";
        var seconds = rest.Select(a => int.TryParse(a, out var n) ? n : 0).FirstOrDefault(n => n > 0, 10);

        var pid = MusicProcess.Find(app);
        if (pid == null)
        {
            Console.WriteLine($"{app} isn't playing sound right now.");
            return 1;
        }

        var levels = Array.Empty<int>();
        var clock = Stopwatch.StartNew();
        var meter = new LevelMeter(AppAudioCapture.SampleRate, next =>
        {
            levels = next;
            if (every)
            {
                Console.WriteLine($"{clock.Elapsed.TotalMilliseconds,7:F0} ms  {string.Join("/", next)}");
            }
        });
        using var capture = await AppAudioCapture.StartAsync(pid.Value, (samples, count, _) => meter.Add(samples.AsSpan(0, count)));

        Console.WriteLine($"Listening to {app} (process {pid}) for {seconds} s…");
        var process = Process.GetCurrentProcess();
        var cpuBefore = process.TotalProcessorTime;
        clock.Restart();
        while (clock.Elapsed.TotalSeconds < seconds)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(500));
            if (!every)
            {
                Console.WriteLine($"{clock.Elapsed.TotalSeconds,5:F1} s  {string.Join("/", levels)}");
            }
        }

        process.Refresh();
        var cpu = (process.TotalProcessorTime - cpuBefore).TotalMilliseconds;
        Console.WriteLine($"CPU: {cpu:F0} ms over {clock.Elapsed.TotalSeconds:F0} s = {cpu / clock.Elapsed.TotalMilliseconds * 100:F2}% of one core");
        return capture.HasFailed ? 1 : 0;
    }
}
