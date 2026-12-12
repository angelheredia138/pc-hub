using System.Runtime.InteropServices;
using Microsoft.Extensions.Options;
using PcHubAgent.Configuration;
using PcHubAgent.Models;

namespace PcHubAgent.Pc;

/// <summary>
/// Plays the phone's sounds on the PC: a ding for a text, a ringtone while a call rings.
/// </summary>
public interface ISoundControl
{
    /// <summary>
    /// Plays one of <see cref="SoundNames"/>: a text once, a ring on a loop until
    /// <see cref="Stop"/> or the ring cap.
    /// </summary>
    /// <param name="name">The sound.</param>
    void Play(string name);

    /// <summary>Stops whatever is playing.</summary>
    void Stop();
}

/// <summary>
/// <see cref="ISoundControl"/> through winmm's <c>PlaySound</c>: asynchronous, on the
/// default output, so it reaches the headset over a game, and costs nothing while idle.
/// One sound plays at a time; a new one replaces the last.
/// </summary>
public sealed class SoundService : ISoundControl, IDisposable
{
    private const uint SndAsync = 0x0001;
    private const uint SndNoDefault = 0x0002;
    private const uint SndLoop = 0x0008;
    private const uint SndFilename = 0x00020000;

    private readonly SoundOptions Options;
    private readonly ILogger<SoundService> Logger;
    private readonly object Gate = new();
    private Timer? RingCap;

    /// <summary>
    /// Initializes a new instance of the <see cref="SoundService"/> class.
    /// </summary>
    /// <param name="options">Which files to play.</param>
    /// <param name="logger">The logger instance.</param>
    public SoundService(IOptions<SoundOptions> options, ILogger<SoundService> logger)
    {
        Options = options.Value;
        Logger = logger;
    }

    /// <inheritdoc />
    public void Play(string name)
    {
        var ring = name == SoundNames.Ring;
        var file = name switch
        {
            SoundNames.Ring => Options.Ring,
            SoundNames.Listen => Options.Listen,
            _ => Options.Text
        };
        if (string.IsNullOrWhiteSpace(file))
        {
            // Turned off in the agent's settings.
            return;
        }

        if (!File.Exists(file))
        {
            throw new PcControlException(AgentErrorCodes.NotFound, $"The {name} sound file doesn't exist.");
        }

        lock (Gate)
        {
            CancelRingCap();
            if (!PlaySound(file, IntPtr.Zero, SndFilename | SndAsync | SndNoDefault | (ring ? SndLoop : 0)))
            {
                throw new PcControlException(AgentErrorCodes.AudioUnavailable, "Windows couldn't play the sound.");
            }

            if (ring)
            {
                // A stop that never arrives (the Pi lost the phone mid-ring) mustn't ring forever.
                RingCap = new Timer(_ => Stop(), null, Options.MaxRing, Timeout.InfiniteTimeSpan);
            }
        }

        Logger.LogInformation("Playing the {Sound} sound", name);
    }

    /// <inheritdoc />
    public void Stop()
    {
        lock (Gate)
        {
            CancelRingCap();
            PlaySound(null, IntPtr.Zero, 0);
        }
    }

    /// <inheritdoc />
    public void Dispose() => Stop();

    private void CancelRingCap()
    {
        RingCap?.Dispose();
        RingCap = null;
    }

    [DllImport("winmm.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PlaySound(string? sound, IntPtr module, uint flags);
}
