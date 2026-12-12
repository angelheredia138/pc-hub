using System.Runtime.InteropServices;
using PcHubAgent.Pc;

namespace PcHubAgent.Voice;

/// <summary>
/// The headset mic as 16 kHz mono 16-bit samples, for hearing "Bobo". Shared mode, so
/// Discord, OBS and clip naming keep using the same mic; Windows converts its format.
/// Runs on its own below-normal thread, waking every 20 ms; nothing is stored.
/// </summary>
public sealed class MicCapture : IDisposable
{
    /// <summary>The sample rate handed on.</summary>
    public const int SampleRate = 16000;

    private const int PollMs = 20;

    private readonly Thread Worker;
    private readonly string? NameMatch;
    private readonly Action<short[], int> OnSamples;
    private readonly TaskCompletionSource<string> Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile bool Stopping;

    private MicCapture(string? nameMatch, Action<short[], int> onSamples)
    {
        NameMatch = string.IsNullOrWhiteSpace(nameMatch) ? null : nameMatch;
        OnSamples = onSamples;
        Worker = new Thread(Run)
        {
            Name = "Mic capture",
            IsBackground = true,
            Priority = ThreadPriority.BelowNormal
        };
    }

    /// <summary>The mic's name, as Windows shows it.</summary>
    public string DeviceName { get; private set; } = string.Empty;

    /// <summary>Whether it stopped on its own: the mic went away, or Windows refused.</summary>
    public bool HasFailed { get; private set; }

    /// <summary>
    /// Starts hearing a mic: the first active one whose name contains
    /// <paramref name="nameMatch"/>, or the default communications mic.
    /// </summary>
    /// <param name="nameMatch">Part of the mic's name; empty for the default.</param>
    /// <param name="onSamples">
    /// Called on the capture thread with a reused buffer and how many samples in it are new.
    /// </param>
    /// <returns>The running capture.</returns>
    public static async Task<MicCapture> StartAsync(string? nameMatch, Action<short[], int> onSamples)
    {
        var capture = new MicCapture(nameMatch, onSamples);
        capture.Worker.Start();
        capture.DeviceName = await capture.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        return capture;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Stopping = true;
        if (Thread.CurrentThread != Worker)
        {
            Worker.Join(TimeSpan.FromSeconds(1));
        }
    }

    private void Run()
    {
        IMMDevice? device = null;
        AppAudioCapture.IAudioClient? client = null;
        AppAudioCapture.IAudioCaptureClient? capture = null;
        try
        {
            device = FindDevice(NameMatch, out var name);
            var clientIid = typeof(AppAudioCapture.IAudioClient).GUID;
            Marshal.ThrowExceptionForHR(device.Activate(ref clientIid, CoreAudio.ClsctxAll, IntPtr.Zero, out var instance));
            client = (AppAudioCapture.IAudioClient)instance;

            var format = new AppAudioCapture.WaveFormatEx
            {
                FormatTag = 1, // PCM
                Channels = 1,
                SamplesPerSec = SampleRate,
                AvgBytesPerSec = SampleRate * 2,
                BlockAlign = 2,
                BitsPerSample = 16
            };
            Marshal.ThrowExceptionForHR(client.Initialize(0, AutoConvertPcm | SrcDefaultQuality, BufferDuration, 0, ref format, IntPtr.Zero));

            var iid = typeof(AppAudioCapture.IAudioCaptureClient).GUID;
            Marshal.ThrowExceptionForHR(client.GetService(ref iid, out var service));
            capture = (AppAudioCapture.IAudioCaptureClient)service;
            Marshal.ThrowExceptionForHR(client.Start());
            Started.TrySetResult(name);

            Collect(capture);
            client.Stop();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidOperationException)
        {
            HasFailed = true;
            Started.TrySetException(ex);
        }
        finally
        {
            CoreAudio.Release(capture);
            CoreAudio.Release(client);
            CoreAudio.Release(device);
        }
    }

    private void Collect(AppAudioCapture.IAudioCaptureClient capture)
    {
        var buffer = new short[SampleRate / 10];
        while (!Stopping)
        {
            Thread.Sleep(PollMs);
            while (capture.GetNextPacketSize(out var frames) == CoreAudio.SOk && frames > 0)
            {
                if (capture.GetBuffer(out var data, out frames, out var flags, out _, out _) != CoreAudio.SOk)
                {
                    HasFailed = true;
                    return;
                }

                if (buffer.Length < frames)
                {
                    buffer = new short[frames];
                }

                if ((flags & BufferSilent) != 0 || data == IntPtr.Zero)
                {
                    Array.Clear(buffer, 0, (int)frames);
                }
                else
                {
                    Marshal.Copy(data, buffer, 0, (int)frames);
                }

                capture.ReleaseBuffer(frames);
                OnSamples(buffer, (int)frames);
            }
        }
    }

    private static IMMDevice FindDevice(string? nameMatch, out string name)
    {
        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
        try
        {
            if (nameMatch == null)
            {
                Marshal.ThrowExceptionForHR(enumerator.GetDefaultAudioEndpoint(EDataFlow.Capture, ERole.Communications, out var fallback));
                name = CoreAudio.ReadFriendlyName(fallback) ?? "default mic";
                return fallback;
            }

            Marshal.ThrowExceptionForHR(enumerator.EnumAudioEndpoints(EDataFlow.Capture, CoreAudio.DeviceStateActive, out var devices));
            try
            {
                devices.GetCount(out var count);
                for (var i = 0; i < count; i++)
                {
                    devices.Item(i, out var candidate);
                    var candidateName = CoreAudio.ReadFriendlyName(candidate) ?? string.Empty;
                    if (candidateName.Contains(nameMatch, StringComparison.OrdinalIgnoreCase))
                    {
                        name = candidateName;
                        return candidate;
                    }

                    CoreAudio.Release(candidate);
                }
            }
            finally
            {
                CoreAudio.Release(devices);
            }

            throw new InvalidOperationException($"No active mic matches \"{nameMatch}\".");
        }
        finally
        {
            CoreAudio.Release(enumerator);
        }
    }

    private const int AutoConvertPcm = unchecked((int)0x80000000);
    private const int SrcDefaultQuality = 0x08000000;
    private const int BufferSilent = 0x2;

    /// <summary>200 ms, in 100 ns units: room for ten polls.</summary>
    private const long BufferDuration = 2_000_000;
}
