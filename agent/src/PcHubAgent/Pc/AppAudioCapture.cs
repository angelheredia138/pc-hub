using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PcHubAgent.Pc;

/// <summary>
/// A copy of one app's sound, the way screen recorders capture a single window's audio
/// (Windows' per-process loopback, Windows 10 2004 and later). It hears only that app and
/// its child processes: never the game, Discord or anything else playing. It takes a copy
/// of what the app sends to Windows, so it adds no delay and changes nothing you hear;
/// the master volume and mute don't affect it, the app's own volume does.
/// <para>
/// Runs on its own below-normal thread, waking every 20 ms to collect what arrived, and
/// hands it on as mono samples with the time the last of them played.
/// </para>
/// </summary>
public sealed class AppAudioCapture : IDisposable
{
    /// <summary>The sample rate asked for; Windows converts the app's sound to it.</summary>
    public const int SampleRate = 44100;

    private const int Channels = 2;
    private const int PollMs = 20;

    private readonly Thread Worker;
    private readonly Action<float[], int, double> OnSound;
    private readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile bool Stopping;

    private AppAudioCapture(int processId, Action<float[], int, double> onSound)
    {
        ProcessId = processId;
        OnSound = onSound;
        Worker = new Thread(() => Run(processId))
        {
            Name = "Music capture",
            IsBackground = true,
            Priority = ThreadPriority.BelowNormal
        };
    }

    /// <summary>The process (and its children) being heard.</summary>
    public int ProcessId { get; }

    /// <summary>Whether it stopped on its own: the app closed, or Windows refused.</summary>
    public bool HasFailed { get; private set; }

    /// <summary>
    /// Starts hearing an app.
    /// </summary>
    /// <param name="processId">The app's process.</param>
    /// <param name="onSound">
    /// Called on the capture thread with a buffer of mono samples (−1 to 1), how many of
    /// them are new, and when the last one played, in Unix ms. The buffer is reused.
    /// </param>
    /// <returns>The running capture.</returns>
    /// <exception cref="COMException">Windows refused to capture the app.</exception>
    public static async Task<AppAudioCapture> StartAsync(int processId, Action<float[], int, double> onSound)
    {
        var capture = new AppAudioCapture(processId, onSound);
        capture.Worker.Start();
        await capture.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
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

    private void Run(int processId)
    {
        IAudioClient? client = null;
        IAudioCaptureClient? capture = null;
        try
        {
            client = Activate(processId);

            var format = new WaveFormatEx
            {
                FormatTag = 1, // PCM
                Channels = Channels,
                SamplesPerSec = SampleRate,
                AvgBytesPerSec = SampleRate * Channels * 2,
                BlockAlign = Channels * 2,
                BitsPerSample = 16
            };
            const int flags = Loopback | AutoConvertPcm | SrcDefaultQuality;
            Marshal.ThrowExceptionForHR(client.Initialize(0, flags, BufferDuration, 0, ref format, IntPtr.Zero));

            var iid = typeof(IAudioCaptureClient).GUID;
            Marshal.ThrowExceptionForHR(client.GetService(ref iid, out var service));
            capture = (IAudioCaptureClient)service;
            Marshal.ThrowExceptionForHR(client.Start());
            Started.TrySetResult();

            Collect(capture);
            client.Stop();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or TimeoutException)
        {
            HasFailed = true;
            Started.TrySetException(ex);
        }
        finally
        {
            CoreAudio.Release(capture);
            CoreAudio.Release(client);
        }
    }

    private void Collect(IAudioCaptureClient capture)
    {
        var mono = new float[SampleRate / 10];
        var pcm = new short[SampleRate / 10 * Channels];
        var qpcTo100ns = 10_000_000.0 / Stopwatch.Frequency;

        while (!Stopping)
        {
            Thread.Sleep(PollMs);
            while (capture.GetNextPacketSize(out var frames) == CoreAudio.SOk && frames > 0)
            {
                if (capture.GetBuffer(out var data, out frames, out var bufferFlags, out _, out var qpc) != CoreAudio.SOk)
                {
                    HasFailed = true;
                    return;
                }

                // When the first frame of the packet played, by the performance counter,
                // turned into wall-clock time.
                var nowMs = (DateTime.UtcNow - DateTime.UnixEpoch).TotalMilliseconds;
                var ageMs = qpc == 0 ? 0 : ((Stopwatch.GetTimestamp() * qpcTo100ns) - qpc) / 10_000.0;
                var endMs = nowMs - ageMs + (frames * 1000.0 / SampleRate);

                if (mono.Length < frames)
                {
                    mono = new float[frames];
                    pcm = new short[frames * Channels];
                }

                if ((bufferFlags & BufferSilent) != 0 || data == IntPtr.Zero)
                {
                    Array.Clear(mono, 0, (int)frames);
                }
                else
                {
                    Marshal.Copy(data, pcm, 0, (int)frames * Channels);
                    for (var i = 0; i < frames; i++)
                    {
                        mono[i] = (pcm[2 * i] + pcm[(2 * i) + 1]) / 65536f;
                    }
                }

                capture.ReleaseBuffer(frames);
                OnSound(mono, (int)frames, endMs);
            }
        }
    }

    /// <summary>
    /// Asks Windows for an audio client that hears only <paramref name="processId"/>'s tree.
    /// The call completes on another thread; this waits for it.
    /// </summary>
    private static IAudioClient Activate(int processId)
    {
        // AUDIOCLIENT_ACTIVATION_PARAMS: process loopback, the process, including its children.
        var parameters = Marshal.AllocHGlobal(12);
        var variant = Marshal.AllocHGlobal(24); // a PROPVARIANT holding a VT_BLOB
        try
        {
            Marshal.WriteInt32(parameters, 0, 1); // AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK
            Marshal.WriteInt32(parameters, 4, processId);
            Marshal.WriteInt32(parameters, 8, 0); // PROCESS_LOOPBACK_MODE_INCLUDE_TARGET_PROCESS_TREE

            for (var i = 0; i < 24; i += 8)
            {
                Marshal.WriteInt64(variant, i, 0);
            }

            Marshal.WriteInt16(variant, 0, 65); // VT_BLOB
            Marshal.WriteInt32(variant, 8, 12);
            Marshal.WriteIntPtr(variant, 16, parameters);

            var handler = new ActivationHandler();
            var iid = typeof(IAudioClient).GUID;
            Marshal.ThrowExceptionForHR(ActivateAudioInterfaceAsync(ProcessLoopbackDevice, ref iid, variant, handler, out var operation));
            try
            {
                if (!handler.Done.Wait(TimeSpan.FromSeconds(5)))
                {
                    throw new TimeoutException("Windows didn't answer the request to hear the app.");
                }

                Marshal.ThrowExceptionForHR(operation.GetActivateResult(out var result, out var instance));
                Marshal.ThrowExceptionForHR(result);
                return (IAudioClient)instance;
            }
            finally
            {
                CoreAudio.Release(operation);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(variant);
            Marshal.FreeHGlobal(parameters);
        }
    }

    // ── Interop (audioclient.h, audioclientactivationparams.h, mmdeviceapi.h) ──

    private const string ProcessLoopbackDevice = "VAD\\Process_Loopback";
    private const int Loopback = 0x00020000;
    private const int AutoConvertPcm = unchecked((int)0x80000000);
    private const int SrcDefaultQuality = 0x08000000;
    private const int BufferSilent = 0x2;

    /// <summary>200 ms, in 100 ns units: room for ten polls.</summary>
    private const long BufferDuration = 2_000_000;

    [DllImport("Mmdevapi.dll", ExactSpelling = true)]
    private static extern int ActivateAudioInterfaceAsync(
        [MarshalAs(UnmanagedType.LPWStr)] string deviceInterfacePath,
        ref Guid riid,
        IntPtr activationParams,
        IActivateAudioInterfaceCompletionHandler completionHandler,
        out IActivateAudioInterfaceAsyncOperation activationOperation);

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    internal struct WaveFormatEx
    {
        public short FormatTag;
        public short Channels;
        public int SamplesPerSec;
        public int AvgBytesPerSec;
        public short BlockAlign;
        public short BitsPerSample;
        public short Size;
    }

#pragma warning disable SA1600, CS1591 // Interop declarations mirror the SDK; its docs apply.
    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioClient
    {
        [PreserveSig]
        int Initialize(int shareMode, int streamFlags, long bufferDuration, long periodicity, ref WaveFormatEx format, IntPtr sessionGuid);

        [PreserveSig]
        int GetBufferSize(out uint frames);

        [PreserveSig]
        int GetStreamLatency(out long latency);

        [PreserveSig]
        int GetCurrentPadding(out uint frames);

        [PreserveSig]
        int IsFormatSupported(int shareMode, IntPtr format, IntPtr closestMatch);

        [PreserveSig]
        int GetMixFormat(out IntPtr format);

        [PreserveSig]
        int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);

        [PreserveSig]
        int Start();

        [PreserveSig]
        int Stop();

        [PreserveSig]
        int Reset();

        [PreserveSig]
        int SetEventHandle(IntPtr handle);

        [PreserveSig]
        int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioCaptureClient
    {
        [PreserveSig]
        int GetBuffer(out IntPtr data, out uint frames, out int flags, out ulong devicePosition, out ulong qpcPosition);

        [PreserveSig]
        int ReleaseBuffer(uint frames);

        [PreserveSig]
        int GetNextPacketSize(out uint frames);
    }

    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IActivateAudioInterfaceAsyncOperation
    {
        [PreserveSig]
        int GetActivateResult(out int activateResult, [MarshalAs(UnmanagedType.IUnknown)] out object activatedInterface);
    }

    [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IActivateAudioInterfaceCompletionHandler
    {
        [PreserveSig]
        int ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation);
    }

    /// <summary>Marks the handler as callable from any thread, which Windows requires.</summary>
    [ComImport, Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAgileObject
    {
    }
#pragma warning restore SA1600, CS1591

    [ComVisible(true)]
    private sealed class ActivationHandler : IActivateAudioInterfaceCompletionHandler, IAgileObject
    {
        public ManualResetEventSlim Done { get; } = new();

        public int ActivateCompleted(IActivateAudioInterfaceAsyncOperation operation)
        {
            Done.Set();
            return 0;
        }
    }
}
