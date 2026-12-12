namespace PcHubAgent.Voice;

/// <summary>
/// The last few seconds of mic audio, overwritten as it goes, so a command said just
/// before "Bobo" ("clip that, Bobo") can still be transcribed. Lives in memory only.
/// </summary>
public sealed class AudioRing
{
    private readonly short[] Buffer;
    private int Next;
    private int Count;

    /// <summary>
    /// Initializes a new instance of the <see cref="AudioRing"/> class.
    /// </summary>
    /// <param name="capacity">How many samples it keeps.</param>
    public AudioRing(int capacity)
    {
        Buffer = new short[capacity];
    }

    /// <summary>How many samples it holds now.</summary>
    public int Length => Count;

    /// <summary>
    /// Adds samples, dropping the oldest beyond the capacity.
    /// </summary>
    /// <param name="samples">The new samples.</param>
    public void Write(ReadOnlySpan<short> samples)
    {
        if (samples.Length >= Buffer.Length)
        {
            samples[^Buffer.Length..].CopyTo(Buffer);
            Next = 0;
            Count = Buffer.Length;
            return;
        }

        var first = Math.Min(samples.Length, Buffer.Length - Next);
        samples[..first].CopyTo(Buffer.AsSpan(Next));
        samples[first..].CopyTo(Buffer);
        Next = (Next + samples.Length) % Buffer.Length;
        Count = Math.Min(Buffer.Length, Count + samples.Length);
    }

    /// <summary>
    /// Copies out the newest samples, oldest first.
    /// </summary>
    /// <param name="count">How many; at most <see cref="Length"/> are returned.</param>
    /// <returns>A new array.</returns>
    public short[] Last(int count)
    {
        count = Math.Clamp(count, 0, Count);
        var result = new short[count];
        var start = (Next - count + Buffer.Length) % Buffer.Length;
        var first = Math.Min(count, Buffer.Length - start);
        Buffer.AsSpan(start, first).CopyTo(result);
        Buffer.AsSpan(0, count - first).CopyTo(result.AsSpan(first));
        return result;
    }

    /// <summary>Forgets everything.</summary>
    public void Clear()
    {
        Next = 0;
        Count = 0;
    }
}
