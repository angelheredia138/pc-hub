namespace PcHubAgent.Pc;

/// <summary>
/// How loud the music is in <see cref="Bands"/> bands, from the deepest bass (about
/// 60 Hz) to the top of the treble (about 10 kHz), 30 times a second, for the equalizer
/// behind Bobo on the hub. Each band follows its own recent loudest, so the bars move
/// whatever Spotify's volume is and the quieter treble still shows; a band far below the
/// loudest one stays down. Silence reads as zeros, sent once.
/// </summary>
public sealed class LevelMeter
{
    /// <summary>Readings per second.</summary>
    public const int ReadingsPerSecond = 30;

    /// <summary>How many bands, lowest first.</summary>
    public const int Bands = 8;

    /// <summary>The lowest and highest bands' centres (Hz); the rest are spaced evenly in pitch between.</summary>
    private const double LowestHz = 60;
    private const double HighestHz = 10_000;

    /// <summary>How narrow each band's filters are: two in a row make a band about an octave wide.</summary>
    private const double BandQ = 1.0;

    /// <summary>A bar is full at a band's recent loudest, empty this far (dB) below it.</summary>
    private const double RangeDb = 24;

    /// <summary>How fast (dB a second) a band's recent loudest falls when the music gets quieter.</summary>
    private const double PeakFallDbPerSecond = 4;

    /// <summary>
    /// A band's top is never set lower than this far (dB) below the loudest band's, so a
    /// band only fills when it's loud for real, not just loud for itself.
    /// </summary>
    private const double BelowLoudestDb = 12;

    /// <summary>Nor below this (dB), so hiss never fills the bars.</summary>
    private const double QuietestTopDb = -70;

    /// <summary>
    /// Quieter than this (RMS, −70 dB) is silence: no song you can hear is this quiet,
    /// but Spotify sends a near-silent stream while it plays on another device.
    /// </summary>
    private const double SilenceRms = 3e-4;

    private readonly object Gate = new();
    private readonly Action<int[]> OnLevels;
    private readonly int WindowSamples;
    private readonly double PeakFallPerWindow;
    // Each band is two filters in a row, so a loud bass note doesn't light up the mids.
    private readonly Biquad[] Filters = new Biquad[Bands];
    private readonly Biquad[] Again = new Biquad[Bands];
    private readonly double[] Sums = new double[Bands];
    private readonly double[] Tops = Enumerable.Repeat(double.NegativeInfinity, Bands).ToArray();
    private double SumAll;
    private int Count;
    private bool WasSilent;

    /// <summary>
    /// Initializes a new instance of the <see cref="LevelMeter"/> class.
    /// </summary>
    /// <param name="sampleRate">Samples a second.</param>
    /// <param name="onLevels">Called with each band's level (0–100, lowest band first) for each reading, on the caller's thread.</param>
    public LevelMeter(int sampleRate, Action<int[]> onLevels)
    {
        OnLevels = onLevels;
        WindowSamples = sampleRate / ReadingsPerSecond;
        PeakFallPerWindow = PeakFallDbPerSecond / ReadingsPerSecond;
        var step = Math.Pow(HighestHz / LowestHz, 1.0 / (Bands - 1));
        for (var band = 0; band < Bands; band++)
        {
            var hz = LowestHz * Math.Pow(step, band);
            // The ends take everything beyond them: all the sub-bass, all the air.
            Biquad Make() => band == 0 ? Biquad.LowPass(hz * 1.5, sampleRate)
                : band == Bands - 1 ? Biquad.HighPass(hz / 1.5, sampleRate)
                : Biquad.BandPass(hz, BandQ, sampleRate);
            Filters[band] = Make();
            Again[band] = Make();
        }
    }

    /// <summary>
    /// More sound: mono samples, −1 to 1.
    /// </summary>
    /// <param name="samples">The samples.</param>
    public void Add(ReadOnlySpan<float> samples)
    {
        lock (Gate)
        {
            foreach (var sample in samples)
            {
                for (var band = 0; band < Bands; band++)
                {
                    var y = Again[band].Next(Filters[band].Next(sample));
                    Sums[band] += y * y;
                }

                SumAll += sample * sample;
                if (++Count == WindowSamples)
                {
                    Read();
                }
            }
        }
    }

    /// <summary>
    /// The music stopped: zeros, unless they were the last thing sent.
    /// </summary>
    public void Hush()
    {
        lock (Gate)
        {
            if (!WasSilent)
            {
                WasSilent = true;
                OnLevels(new int[Bands]);
            }
        }
    }

    /// <summary>
    /// Forgets the song: the next one's loudness starts fresh.
    /// </summary>
    public void Reset()
    {
        lock (Gate)
        {
            foreach (var filter in Filters.Concat(Again))
            {
                filter.Reset();
            }

            Array.Clear(Sums);
            Array.Fill(Tops, double.NegativeInfinity);
            SumAll = 0;
            Count = 0;
            WasSilent = false;
        }
    }

    private void Read()
    {
        var silent = Math.Sqrt(SumAll / Count) < SilenceRms;
        var db = new double[Bands];
        for (var band = 0; band < Bands; band++)
        {
            db[band] = 10 * Math.Log10((Sums[band] / Count) + 1e-20);
        }

        Array.Clear(Sums);
        SumAll = 0;
        Count = 0;

        if (silent)
        {
            if (!WasSilent)
            {
                WasSilent = true;
                OnLevels(new int[Bands]);
            }

            return;
        }

        WasSilent = false;
        for (var band = 0; band < Bands; band++)
        {
            Tops[band] = Math.Max(db[band], Tops[band] - PeakFallPerWindow);
        }

        var loudest = Tops.Max();
        var levels = new int[Bands];
        for (var band = 0; band < Bands; band++)
        {
            var top = Math.Max(Tops[band], Math.Max(loudest - BelowLoudestDb, QuietestTopDb));
            var level = (db[band] - (top - RangeDb)) / RangeDb;
            levels[band] = (int)Math.Round(Math.Clamp(level, 0, 1) * 100);
        }

        OnLevels(levels);
    }

    /// <summary>A Butterworth biquad (the Audio EQ Cookbook's form).</summary>
    private sealed class Biquad
    {
        private readonly double B0, B1, B2, A1, A2;
        private double X1, X2, Y1, Y2;

        private Biquad(double b0, double b1, double b2, double a0, double a1, double a2)
        {
            B0 = b0 / a0;
            B1 = b1 / a0;
            B2 = b2 / a0;
            A1 = a1 / a0;
            A2 = a2 / a0;
        }

        public static Biquad LowPass(double hz, int sampleRate)
        {
            var (cos, alpha) = Shape(hz, sampleRate);
            return new Biquad((1 - cos) / 2, 1 - cos, (1 - cos) / 2, 1 + alpha, -2 * cos, 1 - alpha);
        }

        public static Biquad HighPass(double hz, int sampleRate)
        {
            var (cos, alpha) = Shape(hz, sampleRate);
            return new Biquad((1 + cos) / 2, -(1 + cos), (1 + cos) / 2, 1 + alpha, -2 * cos, 1 - alpha);
        }

        public static Biquad BandPass(double hz, double q, int sampleRate)
        {
            var w0 = 2 * Math.PI * hz / sampleRate;
            var alpha = Math.Sin(w0) / (2 * q);
            return new Biquad(alpha, 0, -alpha, 1 + alpha, -2 * Math.Cos(w0), 1 - alpha);
        }

        public double Next(double x)
        {
            var y = (B0 * x) + (B1 * X1) + (B2 * X2) - (A1 * Y1) - (A2 * Y2);
            X2 = X1;
            X1 = x;
            Y2 = Y1;
            Y1 = y;
            return y;
        }

        public void Reset() => X1 = X2 = Y1 = Y2 = 0;

        private static (double Cos, double Alpha) Shape(double hz, int sampleRate)
        {
            var w0 = 2 * Math.PI * hz / sampleRate;
            return (Math.Cos(w0), Math.Sin(w0) / (2 * Math.Sqrt(0.5)));
        }
    }
}
