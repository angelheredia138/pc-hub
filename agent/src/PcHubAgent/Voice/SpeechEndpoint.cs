namespace PcHubAgent.Voice;

/// <summary>
/// Decides when a command after "Bobo" has ended, by loudness in 20 ms frames: speech is
/// anything well above the room's own noise, which it learns while nobody is talking to
/// Bobo. A command ends after a short quiet that follows speech, at the time cap, or when
/// nothing is said for a while.
/// </summary>
public sealed class SpeechEndpoint
{
    /// <summary>How much louder than the noise floor counts as speech.</summary>
    public const double SpeechFactor = 3.0;

    /// <summary>The quietest level (RMS, 16-bit) that can count as speech, whatever the floor.</summary>
    public const double MinSpeechRms = 250;

    private const int FrameMs = 20;
    private const int LearnFrames = 1000 / FrameMs;

    private readonly int FrameSamples;
    private readonly int WaitFrames;
    private readonly int EndFrames;
    private readonly int MaxFrames;
    private readonly short[] Pending;
    private int PendingCount;
    private double NoiseFloor = MinSpeechRms / SpeechFactor;
    private bool Active;
    private bool HeardSpeech;
    private bool MaybeSpeech;
    private int EchoFrames;
    private int EchoEndFrames;
    private int Frames;
    private int QuietFrames;
    private int IdleFrames;

    /// <summary>
    /// Initializes a new instance of the <see cref="SpeechEndpoint"/> class.
    /// </summary>
    /// <param name="sampleRate">Samples per second.</param>
    /// <param name="waitForSpeech">How long to wait for the command to start.</param>
    /// <param name="endSilence">The quiet after speech that ends it.</param>
    /// <param name="max">The longest a command may run.</param>
    public SpeechEndpoint(int sampleRate, TimeSpan waitForSpeech, TimeSpan endSilence, TimeSpan max)
    {
        FrameSamples = sampleRate * FrameMs / 1000;
        Pending = new short[FrameSamples];
        WaitFrames = (int)(waitForSpeech.TotalMilliseconds / FrameMs);
        EndFrames = (int)(endSilence.TotalMilliseconds / FrameMs);
        MaxFrames = (int)(max.TotalMilliseconds / FrameMs);
    }

    /// <summary>The learned noise floor (RMS, 16-bit).</summary>
    public double Floor => NoiseFloor;

    /// <summary>Whether any speech was heard since <see cref="Begin"/> (counting sound under the chime).</summary>
    public bool HeardAnySpeech => HeardSpeech || MaybeSpeech;

    /// <summary>The level above which a frame is speech.</summary>
    public double SpeechLevel => Math.Max(MinSpeechRms, NoiseFloor * SpeechFactor);

    /// <summary>
    /// Starts timing a command. <paramref name="speaking"/> is true when the wake word was
    /// just said, so the quiet straight after it can already end a command of nothing but
    /// trailing words.
    /// </summary>
    /// <param name="speaking">Whether the user is mid-speech right now.</param>
    /// <param name="echo">
    /// How long the listening chime plays. A desk mic hears it, so sound in that time may be
    /// the chime rather than the user: it can't start the short end-of-command quiet on its
    /// own. When nothing louder follows, the command ends after a longer quiet instead (the
    /// user said it over the chime, or said nothing).
    /// </param>
    public void Begin(bool speaking = false, TimeSpan echo = default)
    {
        Active = true;
        HeardSpeech = speaking;
        MaybeSpeech = false;
        EchoFrames = (int)(echo.TotalMilliseconds / FrameMs);
        EchoEndFrames = EndFrames + (400 / FrameMs);
        Frames = 0;
        QuietFrames = 0;
        PendingCount = 0;
    }

    /// <summary>
    /// Feeds audio in. While idle it only learns the noise floor.
    /// </summary>
    /// <param name="samples">The new samples.</param>
    /// <returns>True once the command has ended; call <see cref="Begin"/> for the next.</returns>
    public bool Add(ReadOnlySpan<short> samples)
    {
        var done = false;
        foreach (var sample in samples)
        {
            Pending[PendingCount++] = sample;
            if (PendingCount < FrameSamples)
            {
                continue;
            }

            PendingCount = 0;
            if (Frame(Rms(Pending)))
            {
                done = true;
            }
        }

        return done;
    }

    private bool Frame(double rms)
    {
        if (!Active)
        {
            // The first second just learns the room. After that: follow the noise down
            // quickly, up within a second or so, and hardly at all for anything as loud
            // as speech, so talking (to Discord, say) doesn't raise it much.
            var weight = IdleFrames++ < LearnFrames ? 0.1
                : rms < NoiseFloor ? 0.1
                : rms < NoiseFloor * SpeechFactor ? 0.02
                : 0.001;
            NoiseFloor = Math.Max(1, (NoiseFloor * (1 - weight)) + (rms * weight));
            return false;
        }

        Frames++;
        if (rms >= SpeechLevel)
        {
            if (Frames <= EchoFrames)
            {
                MaybeSpeech = true;
            }
            else
            {
                HeardSpeech = true;
            }

            QuietFrames = 0;
        }
        else
        {
            QuietFrames++;
        }

        var ended = Frames >= MaxFrames
            || (HeardSpeech && QuietFrames >= EndFrames)
            || (!HeardSpeech && MaybeSpeech && Frames > EchoFrames && QuietFrames >= EchoEndFrames)
            || (!HeardSpeech && Frames >= WaitFrames);
        if (ended)
        {
            Active = false;
        }

        return ended;
    }

    /// <summary>
    /// Whether there's speech (at least 100 ms above <paramref name="level"/>) between two
    /// points of some audio.
    /// </summary>
    /// <param name="audio">The audio.</param>
    /// <param name="start">The first sample.</param>
    /// <param name="end">The sample after the last; nothing is checked when not after <paramref name="start"/>.</param>
    /// <param name="sampleRate">Samples per second.</param>
    /// <param name="level">The level that counts as speech (<see cref="SpeechLevel"/>).</param>
    /// <returns>True if someone was talking.</returns>
    public static bool HasSpeech(short[] audio, int start, int end, int sampleRate, double level)
    {
        var frame = sampleRate * FrameMs / 1000;
        var loud = 0;
        var buffer = new short[frame];
        for (var at = Math.Max(0, start); at + frame <= Math.Min(end, audio.Length); at += frame)
        {
            Array.Copy(audio, at, buffer, 0, frame);
            if (Rms(buffer) >= level && ++loud >= 100 / FrameMs)
            {
                return true;
            }
        }

        return false;
    }

    private static double Rms(short[] frame)
    {
        double sum = 0;
        foreach (var s in frame)
        {
            sum += (double)s * s;
        }

        return Math.Sqrt(sum / frame.Length);
    }
}
