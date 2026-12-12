using System.Diagnostics;
using System.Globalization;
using PcHubAgent.Voice;

namespace PcHubAgent;

/// <summary>
/// <c>PcHubAgent --hear-bobo [seconds] [--threshold 0.3] [--mic name] [--models folder]</c>:
/// listens on the headset mic for "Bobo" the way the agent will, printing every score
/// above 0.01, the mic's level each second, a line for each wake, and the CPU it cost.
/// <c>--record file.wav</c> also saves what the mic heard, for debugging. For tuning the wake word's
/// threshold on a real voice. Nothing is recorded.
/// <c>--wav file</c> scores a 16 kHz mono wav instead, and also prints what Whisper hears
/// in it and the command Bobo would take from that (with <c>ggml-base.en.bin</c> in the
/// models folder, or <c>--whisper file</c>).
/// </summary>
public static class HearBoboCommand
{
    /// <summary>Where the wake word's models live unless <c>--models</c> says otherwise.</summary>
    public static readonly string DefaultModels =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PcHubAgent", "voice");

    /// <summary>
    /// Runs the command.
    /// </summary>
    /// <param name="args">The command line.</param>
    /// <returns>The process exit code.</returns>
    public static async Task<int> RunAsync(string[] args)
    {
        var rest = args.SkipWhile(a => !a.Equals("--hear-bobo", StringComparison.OrdinalIgnoreCase)).Skip(1).ToList();
        var threshold = float.Parse(Option(rest, "--threshold") ?? "0.3", CultureInfo.InvariantCulture);
        var mic = Option(rest, "--mic");
        var models = Option(rest, "--models") ?? DefaultModels;
        var wav = Option(rest, "--wav");
        var record = Option(rest, "--record");
        var seconds = rest.Select(a => int.TryParse(a, out var n) ? n : 0).FirstOrDefault(n => n > 0, 60);

        var wakeModel = Path.Combine(models, "bobo.onnx");
        foreach (var file in new[] { wakeModel, Path.Combine(models, "melspectrogram.onnx"), Path.Combine(models, "embedding_model.onnx") })
        {
            if (!File.Exists(file))
            {
                Console.WriteLine($"Missing {file}.");
                return 1;
            }
        }

        using var detector = new WakeWordDetector(models, wakeModel);
        var clock = Stopwatch.StartNew();
        var gate = new object();
        var peak = 0f;
        var wakes = 0;
        var lastWake = TimeSpan.FromSeconds(-10);

        void OnScore(float score)
        {
            lock (gate)
            {
                peak = Math.Max(peak, score);
                var now = clock.Elapsed;
                if (score >= threshold && now - lastWake > TimeSpan.FromSeconds(1.5))
                {
                    lastWake = now;
                    wakes++;
                    Console.WriteLine($"{now.TotalSeconds,6:F1} s  {score:F3}  <<< BOBO (wake {wakes})");
                }
                else if (score >= 0.01f)
                {
                    Console.WriteLine($"{now.TotalSeconds,6:F1} s  {score:F3}");
                }
            }
        }

        if (wav != null)
        {
            // A 16 kHz mono 16-bit wav instead of the mic, padded with a second of quiet so
            // a word at the very end still gets scored. For checking against openWakeWord.
            var bytes = await File.ReadAllBytesAsync(wav);
            var samples = new short[((bytes.Length - 44) / 2) + MicCapture.SampleRate];
            Buffer.BlockCopy(bytes, 44, samples, 0, bytes.Length - 44);
            var best = 0f;
            detector.Add(samples, samples.Length, score => best = Math.Max(best, score));
            Console.WriteLine($"{best:F4}  {Path.GetFileName(wav)}");

            var whisper = Option(rest, "--whisper") ?? Path.Combine(models, "ggml-base.en.bin");
            if (!File.Exists(whisper))
            {
                Console.WriteLine($"No Whisper model at {whisper}: not transcribing.");
                return 0;
            }

            using var transcriber = new WhisperTranscriber(whisper, Math.Max(1, Environment.ProcessorCount / 2));
            var started = Stopwatch.StartNew();
            var text = await transcriber.TranscribeAsync(samples, CancellationToken.None);
            var command = BoboPhrase.Extract(text);
            Console.WriteLine($"Heard ({started.ElapsedMilliseconds} ms): \"{text.Trim()}\"");
            Console.WriteLine(command == null ? "No \"Bobo\" in it: ignored." : $"Command: \"{command}\"");
            return 0;
        }

        // For debugging: how loud the mic is each second, and (with --record) the audio
        // itself, so it can be scored and transcribed again afterwards. Written as it comes,
        // so stopping early keeps everything up to then.
        await using var recorded = record == null ? null : StartWav(record);
        var recordingDone = false;
        long levelSum = 0;
        var levelCount = 0;
        var levelPeak = 0;
        var nextLevel = TimeSpan.FromSeconds(1);

        void OnAudio(short[] samples, int count)
        {
            if (recorded != null)
            {
                lock (recorded)
                {
                    if (!recordingDone)
                    {
                        recorded.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(samples.AsSpan(0, count)));
                        recorded.Flush();
                    }
                }
            }
            for (var i = 0; i < count; i++)
            {
                var v = Math.Abs((int)samples[i]);
                levelSum += (long)v * v;
                levelPeak = Math.Max(levelPeak, v);
            }

            levelCount += count;
            if (clock.Elapsed >= nextLevel && levelCount > 0)
            {
                nextLevel = clock.Elapsed + TimeSpan.FromSeconds(1);
                var rms = Math.Sqrt((double)levelSum / levelCount);
                lock (gate)
                {
                    Console.WriteLine($"{clock.Elapsed.TotalSeconds,6:F1} s  level {Db(rms),6:F1} dB  peak {Db(levelPeak),6:F1} dB");
                }

                levelSum = 0;
                levelCount = 0;
                levelPeak = 0;
            }

            detector.Add(samples, count, OnScore);
        }

        static double Db(double value) => 20 * Math.Log10(Math.Max(value, 1) / 32768.0);

        using var capture = await MicCapture.StartAsync(mic, OnAudio);
        Console.WriteLine($"Listening on \"{capture.DeviceName}\" for {seconds} s, wake at {threshold:F2}. Say \"Bobo\" now and then.");

        var process = Process.GetCurrentProcess();
        var cpuBefore = process.TotalProcessorTime;
        clock.Restart();
        while (clock.Elapsed.TotalSeconds < seconds && !capture.HasFailed)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(250));
        }

        if (recorded != null)
        {
            lock (recorded)
            {
                recordingDone = true;
                FinishWav(recorded);
            }
            Console.WriteLine($"Recorded {(recorded.Length - 44) / 2 / MicCapture.SampleRate} s to {record}");
        }

        process.Refresh();
        var cpu = (process.TotalProcessorTime - cpuBefore).TotalMilliseconds;
        Console.WriteLine($"Wakes: {wakes}. Highest score: {peak:F3}.");
        Console.WriteLine($"CPU: {cpu:F0} ms over {clock.Elapsed.TotalSeconds:F0} s = {cpu / clock.Elapsed.TotalMilliseconds * 100:F2}% of one core");
        return capture.HasFailed ? 1 : 0;
    }

    /// <summary>A 16 kHz mono wav whose sizes say "as long as the file" until <see cref="FinishWav"/>.</summary>
    private static FileStream StartWav(string path)
    {
        var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
        var writer = new BinaryWriter(file);
        writer.Write("RIFF"u8);
        writer.Write(int.MaxValue);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(MicCapture.SampleRate);
        writer.Write(MicCapture.SampleRate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(int.MaxValue - 36);
        writer.Flush();
        return file;
    }

    /// <summary>Puts the real sizes in the header.</summary>
    private static void FinishWav(FileStream file)
    {
        var length = (int)file.Length;
        file.Position = 4;
        file.Write(BitConverter.GetBytes(length - 8));
        file.Position = 40;
        file.Write(BitConverter.GetBytes(length - 44));
        file.Flush();
    }

    private static string? Option(List<string> rest, string name)
    {
        var index = rest.FindIndex(a => a.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (index < 0 || index + 1 >= rest.Count)
        {
            return null;
        }

        var value = rest[index + 1];
        rest.RemoveRange(index, 2);
        return value;
    }
}
