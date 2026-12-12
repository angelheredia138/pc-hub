using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using PcHubAgent.Configuration;
using PcHubAgent.Pc;

namespace PcHubAgent.Voice;

/// <summary>Bobo's voice: says a short line out loud on the PC.</summary>
public interface IBoboSpeaker
{
    /// <summary>Whether he can speak (speech on, Piper and the voice found).</summary>
    bool IsAvailable { get; }

    /// <summary>
    /// Says <paramref name="text"/>, cutting off whatever he was saying. Returns at once;
    /// <paramref name="done"/> runs when he finished (true) or couldn't (false).
    /// </summary>
    /// <param name="text">What to say.</param>
    /// <param name="done">Called once, on a background thread.</param>
    void Say(string text, Action<bool>? done = null);
}

/// <summary>
/// <see cref="IBoboSpeaker"/> with Piper: one <c>piper.exe --json-input</c> kept running
/// (the voice loads once, then a line takes ~0.1 s), each line written to a WAV file and
/// played. While he talks, Spotify is turned down and the wake word is deaf, so his own
/// voice can't wake him.
/// </summary>
public sealed partial class BoboSpeaker : IBoboSpeaker, IDisposable
{
    private const uint SndSync = 0x0000;
    private const uint SndFilename = 0x00020000;
    private const uint SndNoDefault = 0x0002;

    /// <summary>The wake word stays deaf this long after he stops.</summary>
    private static readonly TimeSpan DeafAfter = TimeSpan.FromMilliseconds(400);

    private readonly SpeechOptions Options;
    private readonly IAudioControl Audio;
    private readonly IVoiceControl Voice;
    private readonly ILogger<BoboSpeaker> Logger;
    private readonly object Gate = new();
    private readonly string Folder = Path.Combine(Path.GetTempPath(), "PcHubAgent-speech");
    private Process? Piper;
    private int Turn;

    /// <summary>
    /// Initializes a new instance of the <see cref="BoboSpeaker"/> class.
    /// </summary>
    /// <param name="options">Where Piper and the voice are.</param>
    /// <param name="audio">To turn Spotify down while he talks.</param>
    /// <param name="voice">To keep the wake word deaf while he talks.</param>
    /// <param name="logger">The logger.</param>
    public BoboSpeaker(IOptions<VoiceOptions> options, IAudioControl audio, IVoiceControl voice, ILogger<BoboSpeaker> logger)
    {
        Options = options.Value.Speech;
        Audio = audio;
        Voice = voice;
        Logger = logger;
    }

    /// <inheritdoc />
    public bool IsAvailable => Options.Enabled && File.Exists(Options.PiperPath) && File.Exists(Options.ModelPath);

    /// <inheritdoc />
    public void Say(string text, Action<bool>? done = null)
    {
        var line = Clean(text);
        if (!IsAvailable || line.Length == 0)
        {
            done?.Invoke(false);
            return;
        }

        var turn = Interlocked.Increment(ref Turn);
        _ = Task.Run(() =>
        {
            var ok = false;
            try
            {
                ok = Speak(turn, line);
            }
            catch (Exception ex)
            {
                Logger.LogWarning(ex, "Bobo couldn't speak");
            }
            finally
            {
                done?.Invoke(ok);
            }
        });
    }

    /// <summary>
    /// What he says, made speakable: no quotes or emoji, "%" said as "percent", at most a
    /// couple of sentences.
    /// </summary>
    /// <param name="text">The reply.</param>
    /// <returns>The line to speak.</returns>
    public static string Clean(string text)
    {
        var s = text.Replace("%", " percent", StringComparison.Ordinal)
            .Replace("°", " degrees", StringComparison.Ordinal)
            .Replace("&", " and ", StringComparison.Ordinal);
        s = new string(s.Where(c => char.IsLetterOrDigit(c) || char.IsWhiteSpace(c) || ".,!?'’:-;".Contains(c)).ToArray());
        s = Spaces().Replace(s, " ").Trim();
        return s.Length <= 220 ? s : s[..220].TrimEnd() + ".";
    }

    private bool Speak(int turn, string line)
    {
        Directory.CreateDirectory(Folder);
        var file = Path.Combine(Folder, $"say-{turn % 4}.wav");
        lock (Gate)
        {
            if (turn != Volatile.Read(ref Turn))
            {
                return false;
            }

            Synthesize(line, file);
        }

        if (turn != Volatile.Read(ref Turn))
        {
            return false;
        }

        var ducked = Duck();
        try
        {
            Voice.QuietFor(TimeSpan.FromSeconds(30));
            Logger.LogInformation("Bobo says \"{Line}\"", line);

            // Blocks until played; a newer line stops this one (PlaySound plays one at a time).
            return PlaySound(file, IntPtr.Zero, SndFilename | SndSync | SndNoDefault);
        }
        finally
        {
            if (turn == Volatile.Read(ref Turn))
            {
                Voice.QuietFor(DeafAfter);
                Restore(ducked);
            }
        }
    }

    /// <summary>Writes <paramref name="line"/> to <paramref name="file"/> with the running Piper (started if needed).</summary>
    private void Synthesize(string line, string file)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var piper = Piper is { HasExited: false } ? Piper : StartPiper();
            File.Delete(file);
            piper.StandardInput.WriteLine(JsonSerializer.Serialize(new { text = line, output_file = file }));
            piper.StandardInput.Flush();

            // Piper prints the file's path once it's written.
            var wrote = piper.StandardOutput.ReadLine();
            if (wrote != null && File.Exists(file))
            {
                return;
            }

            Logger.LogWarning("Piper stopped; starting it again");
            KillPiper();
        }

        throw new InvalidOperationException("Piper didn't write the speech.");
    }

    private Process StartPiper()
    {
        var info = new ProcessStartInfo(Options.PiperPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetDirectoryName(Options.PiperPath)!
        };
        info.ArgumentList.Add("--model");
        info.ArgumentList.Add(Options.ModelPath);
        info.ArgumentList.Add("--length_scale");
        info.ArgumentList.Add(Options.LengthScale.ToString(System.Globalization.CultureInfo.InvariantCulture));
        info.ArgumentList.Add("--json-input");
        Piper = Process.Start(info) ?? throw new InvalidOperationException("Piper didn't start.");

        // Its log goes to stderr; drain it so it never blocks.
        Piper.ErrorDataReceived += (_, _) => { };
        Piper.BeginErrorReadLine();
        Logger.LogInformation("Piper started for Bobo's voice");
        return Piper;
    }

    /// <summary>Turns Spotify down; returns what to put back.</summary>
    private List<(string Id, int Was, int Set)> Duck()
    {
        var ducked = new List<(string, int, int)>();
        if (Options.DuckTo >= 100)
        {
            return ducked;
        }

        try
        {
            foreach (var session in Audio.GetSessions().Where(s => s.IsActive && s.Name.Contains("Spotify", StringComparison.OrdinalIgnoreCase)))
            {
                var set = session.Volume * Math.Clamp(Options.DuckTo, 0, 100) / 100;
                Audio.SetSessionVolume(session.Id, set);
                ducked.Add((session.Id, session.Volume, set));
            }
        }
        catch (Exception ex)
        {
            Logger.LogDebug(ex, "Couldn't turn Spotify down");
        }

        return ducked;
    }

    /// <summary>Puts Spotify back, unless someone changed its volume meanwhile.</summary>
    private void Restore(List<(string Id, int Was, int Set)> ducked)
    {
        if (ducked.Count == 0)
        {
            return;
        }

        try
        {
            var now = Audio.GetSessions().ToDictionary(s => s.Id, s => s.Volume);
            foreach (var (id, was, set) in ducked)
            {
                if (now.TryGetValue(id, out var volume) && Math.Abs(volume - set) <= 1)
                {
                    Audio.SetSessionVolume(id, was);
                }
            }
        }
        catch (Exception ex)
        {
            Logger.LogDebug(ex, "Couldn't turn Spotify back up");
        }
    }

    private void KillPiper()
    {
        try
        {
            if (Piper is { HasExited: false })
            {
                Piper.Kill();
            }
        }
        catch (InvalidOperationException)
        {
        }

        Piper?.Dispose();
        Piper = null;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (Gate)
        {
            KillPiper();
        }
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [DllImport("winmm.dll", EntryPoint = "PlaySoundW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PlaySound(string? sound, IntPtr module, uint flags);
}
