using PcHubAgent.Pc;
using Xunit;

namespace PcHubAgent.Tests;

public class LevelMeterTests
{
    private const int Rate = 44100;

    private static float[] Tone(double hz, double seconds, double amplitude = 0.3)
    {
        var samples = new float[(int)(Rate * seconds)];
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = (float)(amplitude * Math.Sin(2 * Math.PI * hz * i / Rate));
        }

        return samples;
    }

    private static List<int[]> Measure(params float[][] parts)
    {
        var readings = new List<int[]>();
        var meter = new LevelMeter(Rate, readings.Add);
        foreach (var part in parts)
        {
            meter.Add(part);
        }

        return readings;
    }

    [Fact]
    public void ReadsThirtyTimesASecond()
    {
        Assert.Equal(30, Measure(Tone(440, 1)).Count);
    }

    [Fact]
    public void SendsEveryBandLowestFirst()
    {
        Assert.All(Measure(Tone(440, 0.2)), r => Assert.Equal(LevelMeter.Bands, r.Length));
    }

    [Fact]
    public void ABassNoteFillsTheBassBarsOnly()
    {
        var last = Measure(Tone(60, 1)).Last();
        Assert.True(last[0] > 80, $"bass {last[0]}");
        Assert.True(last[^1] < 10, $"treble {last[^1]}");
        Assert.True(last[4] < 10, string.Join("/", last));
    }

    [Fact]
    public void AHighNoteFillsTheTrebleBarsOnly()
    {
        var last = Measure(Tone(8000, 1)).Last();
        Assert.True(last[^1] > 80, $"treble {last[^1]}");
        Assert.True(last[0] < 10, $"bass {last[0]}");
    }

    [Fact]
    public void AMiddleNoteFillsAMiddleBar()
    {
        var last = Measure(Tone(1000, 1)).Last();
        var loudest = Array.IndexOf(last, last.Max());
        Assert.InRange(loudest, 3, 5);
        Assert.True(last[0] < 10 && last[^1] < 10, string.Join("/", last));
    }

    [Fact]
    public void TheBarsFollowTheMusicWhateverTheVolume()
    {
        // Spotify turned right down: the bars still fill.
        Assert.True(Measure(Tone(60, 1, amplitude: 0.003)).Last()[0] > 80);
    }

    [Fact]
    public void AQuietBeatAfterALoudOneShowsLower()
    {
        var readings = Measure(Tone(60, 0.5), Tone(60, 0.5, amplitude: 0.03));
        Assert.True(readings.Last()[0] < readings[10][0] - 50, $"{readings[10][0]} then {readings.Last()[0]}");
    }

    [Fact]
    public void ANearSilentStreamIsSilence()
    {
        // Spotify playing on another device: a stream of near-silence, not the music.
        var readings = Measure(Tone(60, 0.5), Tone(60, 1, amplitude: 0.0002));
        Assert.Single(readings, r => r.All(level => level == 0));
        Assert.All(readings.Last(), level => Assert.Equal(0, level));
    }

    [Fact]
    public void SilenceIsZerosOnce()
    {
        var readings = Measure(Tone(60, 0.5), new float[Rate]);
        Assert.All(readings.Last(), level => Assert.Equal(0, level));
        Assert.Single(readings, r => r.All(level => level == 0));
    }

    [Fact]
    public void HushingSendsZerosOnce()
    {
        var readings = new List<int[]>();
        var meter = new LevelMeter(Rate, readings.Add);
        meter.Add(Tone(60, 0.2));
        meter.Hush();
        meter.Hush();
        Assert.Single(readings, r => r.All(level => level == 0));
    }
}
