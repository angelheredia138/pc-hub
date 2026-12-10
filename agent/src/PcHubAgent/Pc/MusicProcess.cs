using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PcHubAgent.Pc;

/// <summary>
/// Finds the process playing the music the hub shows, so <see cref="AppAudioCapture"/>
/// hears that app and nothing else. Only an app whose sound is playing right now counts,
/// and only one whose process matches the media app's name: never a game.
/// </summary>
public static class MusicProcess
{
    /// <summary>Media apps whose process is named differently.</summary>
    private static readonly Dictionary<string, string> ProcessNames = new(StringComparer.Ordinal)
    {
        ["edge"] = "msedge",
        ["mediaplayer"] = "microsoftmediaplayer",
        ["filmstv"] = "videoui"
    };

    /// <summary>
    /// Whether a process is the media app's.
    /// </summary>
    /// <param name="appName">The media app's name, as the hub shows it ("Spotify", "Chrome").</param>
    /// <param name="processName">A process name ("Spotify", "chrome").</param>
    /// <returns>True when they're the same app.</returns>
    public static bool Matches(string appName, string processName)
    {
        var app = Normalize(appName);
        var process = Normalize(processName);
        if (app.Length == 0 || process.Length == 0)
        {
            return false;
        }

        return process == app || process == ProcessNames.GetValueOrDefault(app);
    }

    /// <summary>
    /// The process of the media app, among those playing sound on the default output.
    /// </summary>
    /// <param name="appName">The media app's name.</param>
    /// <returns>Its process id; null when it isn't playing sound.</returns>
    public static int? Find(string appName)
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        IAudioSessionManager2? manager = null;
        IAudioSessionEnumerator? sessions = null;
        try
        {
            enumerator = CoreAudio.CreateEnumerator();
            if (enumerator.GetDefaultAudioEndpoint(EDataFlow.Render, ERole.Console, out device) != CoreAudio.SOk)
            {
                return null;
            }

            var iid = typeof(IAudioSessionManager2).GUID;
            if (device.Activate(ref iid, CoreAudio.ClsctxAll, IntPtr.Zero, out var instance) != CoreAudio.SOk)
            {
                return null;
            }

            manager = (IAudioSessionManager2)instance;
            if (manager.GetSessionEnumerator(out sessions) != CoreAudio.SOk)
            {
                return null;
            }

            sessions.GetCount(out var count);
            for (var i = 0; i < count; i++)
            {
                if (sessions.GetSession(i, out var session) != CoreAudio.SOk)
                {
                    continue;
                }

                try
                {
                    var control = (IAudioSessionControl2)session;
                    if (control.GetState(out var state) != CoreAudio.SOk || state != CoreAudio.SessionStateActive
                        || control.GetProcessId(out var pid) != CoreAudio.SOk || pid == 0)
                    {
                        continue;
                    }

                    var name = ProcessName(pid);
                    if (name != null && Matches(appName, name))
                    {
                        return pid;
                    }
                }
                finally
                {
                    CoreAudio.Release(session);
                }
            }

            return null;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
        finally
        {
            CoreAudio.Release(sessions);
            CoreAudio.Release(manager);
            CoreAudio.Release(device);
            CoreAudio.Release(enumerator);
        }
    }

    private static string Normalize(string name)
    {
        var trimmed = name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
        return new string(trimmed.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
    }

    private static string? ProcessName(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return null; // exited
        }
    }
}
