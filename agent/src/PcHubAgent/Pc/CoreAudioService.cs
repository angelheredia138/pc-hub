using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using PcHubAgent.Configuration;
using PcHubAgent.Models;
using PcHubAgent.State;
using Microsoft.Extensions.Options;

namespace PcHubAgent.Pc;

/// <summary>
/// The PC's outputs, master volume and mixer, over Windows Core Audio.
/// <para>
/// Nothing is polled. Windows calls back when an output comes or goes, the default
/// changes, or the default's volume moves (from the keyboard, an app, or the hub). The
/// callbacks only raise a flag; a loop here waits a moment for a burst to settle, reads
/// the whole audio state again and hands it to <see cref="PcStateTracker"/>, which
/// publishes it only if something changed. Reading everything is a few milliseconds and
/// keeps the state impossible to get out of step.
/// </para>
/// <para>
/// All COM work happens under one lock, on thread-pool (MTA) threads, so the objects
/// held here are safe to use from both the loop and the Pi's commands.
/// </para>
/// </summary>
public sealed class CoreAudioService : BackgroundService, IAudioControl
{
    /// <summary>A volume drag fires dozens of callbacks; one state read covers them.</summary>
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(40);

    private readonly PcStateTracker Tracker;
    private readonly AudioOptions Options;
    private readonly ILogger<CoreAudioService> Logger;
    private readonly object AudioGate = new();
    private readonly Channel<bool> Changes = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });

    /// <summary>App names already resolved, by session key; reading a file description is slow.</summary>
    private readonly Dictionary<string, string> AppNames = new(StringComparer.Ordinal);

    private IMMDeviceEnumerator? Enumerator;
    private AudioNotificationClient? DeviceCallback;
    private EndpointVolumeCallback? VolumeCallback;
    private IAudioEndpointVolume? DefaultVolume;
    private string? DefaultId;
    private string? LastFailure;

    /// <summary>
    /// Initializes a new instance of the <see cref="CoreAudioService"/> class.
    /// </summary>
    /// <param name="tracker">Where the audio state goes.</param>
    /// <param name="options">The output labels.</param>
    /// <param name="logger">The logger instance.</param>
    public CoreAudioService(PcStateTracker tracker, IOptions<AudioOptions> options, ILogger<CoreAudioService> logger)
    {
        Tracker = tracker;
        Options = options.Value;
        Logger = logger;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Off the host's start-up thread, onto the thread pool's MTA threads.
        await Task.Yield();

        try
        {
            lock (AudioGate)
            {
                Enumerator = CoreAudio.CreateEnumerator();
                DeviceCallback = new AudioNotificationClient(Signal);
                Marshal.ThrowExceptionForHR(Enumerator.RegisterEndpointNotificationCallback(DeviceCallback));
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            Logger.LogError(ex, "Windows audio is unavailable; the hub's Audio tile will say so");
            Tracker.SetAudio(null);
            return;
        }

        Refresh();

        try
        {
            while (await Changes.Reader.WaitToReadAsync(stoppingToken))
            {
                Changes.Reader.TryRead(out _);
                await Task.Delay(Settle, stoppingToken);
                Changes.Reader.TryRead(out _);
                Refresh();
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        finally
        {
            lock (AudioGate)
            {
                DropDefaultVolumeLocked();
                if (Enumerator != null && DeviceCallback != null)
                {
                    Enumerator.UnregisterEndpointNotificationCallback(DeviceCallback);
                }

                CoreAudio.Release(Enumerator);
                Enumerator = null;
            }
        }
    }

    /// <inheritdoc />
    public void SetVolume(int volume)
    {
        lock (AudioGate)
        {
            var context = Guid.Empty;
            Marshal.ThrowExceptionForHR(RequireDefaultVolumeLocked().SetMasterVolumeLevelScalar(volume / 100f, ref context));
        }

        Refresh();
    }

    /// <inheritdoc />
    public void SetMute(bool mute)
    {
        lock (AudioGate)
        {
            var context = Guid.Empty;
            Marshal.ThrowExceptionForHR(RequireDefaultVolumeLocked().SetMute(mute, ref context));
        }

        Refresh();
    }

    /// <inheritdoc />
    public void SetDefaultOutput(string deviceId)
    {
        lock (AudioGate)
        {
            var enumerator = RequireEnumeratorLocked();
            if (enumerator.GetDevice(deviceId, out var device) != CoreAudio.SOk)
            {
                throw new PcControlException(AgentErrorCodes.NotFound, "That output is no longer connected.");
            }

            try
            {
                if (device.GetState(out var state) != CoreAudio.SOk || state != CoreAudio.DeviceStateActive)
                {
                    throw new PcControlException(AgentErrorCodes.NotFound, "That output is no longer connected.");
                }
            }
            finally
            {
                CoreAudio.Release(device);
            }

            var policy = CoreAudio.CreatePolicyConfig();
            try
            {
                // Every role, so apps that follow the "communications" default (Discord set
                // to "Default") move along with everything else.
                foreach (var role in new[] { ERole.Console, ERole.Multimedia, ERole.Communications })
                {
                    Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(deviceId, role));
                }
            }
            finally
            {
                CoreAudio.Release(policy);
            }

            Logger.LogInformation("Default output switched from the hub");
        }

        Refresh();
    }

    /// <inheritdoc />
    public IReadOnlyList<AudioSessionDto> GetSessions()
    {
        lock (AudioGate)
        {
            var sessions = new List<RawAudioSession>();
            VisitSessionsLocked((session, volume) =>
            {
                volume.GetMasterVolume(out var level);
                volume.GetMute(out var muted);
                sessions.Add(new RawAudioSession(session.Key, session.Name, level, muted, session.IsActive));
            });

            return AudioSessions.Group(sessions);
        }
    }

    /// <inheritdoc />
    public void SetSessionVolume(string sessionId, int volume)
    {
        ForEachSessionOf(sessionId, control =>
        {
            var context = Guid.Empty;
            Marshal.ThrowExceptionForHR(control.SetMasterVolume(volume / 100f, ref context));
        });
    }

    /// <inheritdoc />
    public void SetSessionMute(string sessionId, bool mute)
    {
        ForEachSessionOf(sessionId, control =>
        {
            var context = Guid.Empty;
            Marshal.ThrowExceptionForHR(control.SetMute(mute, ref context));
        });
    }

    private void Signal() => Changes.Writer.TryWrite(true);

    /// <summary>
    /// Reads the whole audio state and hands it to the tracker. A failure keeps the last
    /// state rather than blanking the tile over what is usually a device mid-unplug; the
    /// next callback tries again.
    /// </summary>
    private void Refresh()
    {
        AudioStateDto state;
        lock (AudioGate)
        {
            if (Enumerator == null)
            {
                return;
            }

            try
            {
                state = ReadStateLocked(Enumerator);
                LastFailure = null;
            }
            catch (COMException ex)
            {
                if (ex.Message != LastFailure)
                {
                    Logger.LogWarning("Could not read the PC's audio state: {Message}", ex.Message);
                    LastFailure = ex.Message;
                }

                return;
            }
        }

        Tracker.SetAudio(state);
    }

    private AudioStateDto ReadStateLocked(IMMDeviceEnumerator enumerator)
    {
        var devices = new List<RawAudioOutput>();
        Marshal.ThrowExceptionForHR(enumerator.EnumAudioEndpoints(EDataFlow.Render, CoreAudio.DeviceStateActive, out var collection));
        try
        {
            collection.GetCount(out var count);
            for (var i = 0; i < count; i++)
            {
                if (collection.Item(i, out var device) != CoreAudio.SOk)
                {
                    continue;
                }

                try
                {
                    if (device.GetId(out var id) == CoreAudio.SOk)
                    {
                        devices.Add(new RawAudioOutput(id, ReadFriendlyName(device) ?? id));
                    }
                }
                finally
                {
                    CoreAudio.Release(device);
                }
            }
        }
        finally
        {
            CoreAudio.Release(collection);
        }

        string? defaultId = null;
        if (enumerator.GetDefaultAudioEndpoint(EDataFlow.Render, ERole.Console, out var defaultDevice) == CoreAudio.SOk)
        {
            try
            {
                defaultDevice.GetId(out defaultId);
                WatchDefaultVolumeLocked(defaultDevice, defaultId);
            }
            finally
            {
                CoreAudio.Release(defaultDevice);
            }
        }
        else
        {
            // Nothing plugged in at all.
            DropDefaultVolumeLocked();
        }

        var volume = 0;
        var muted = false;
        if (DefaultVolume != null)
        {
            Marshal.ThrowExceptionForHR(DefaultVolume.GetMasterVolumeLevelScalar(out var level));
            Marshal.ThrowExceptionForHR(DefaultVolume.GetMute(out muted));
            volume = AudioOutputs.ToPercent(level);
        }

        return new AudioStateDto(AudioOutputs.Build(devices, defaultId, Options.Outputs), volume, muted);
    }

    /// <summary>
    /// Follows the default output's volume: when the default changes, the callback moves
    /// to the new one.
    /// </summary>
    private void WatchDefaultVolumeLocked(IMMDevice device, string id)
    {
        if (DefaultVolume != null && string.Equals(DefaultId, id, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        DropDefaultVolumeLocked();

        var iid = typeof(IAudioEndpointVolume).GUID;
        Marshal.ThrowExceptionForHR(device.Activate(ref iid, CoreAudio.ClsctxAll, IntPtr.Zero, out var instance));
        var volume = (IAudioEndpointVolume)instance;
        VolumeCallback ??= new EndpointVolumeCallback(Signal);
        Marshal.ThrowExceptionForHR(volume.RegisterControlChangeNotify(VolumeCallback));

        DefaultVolume = volume;
        DefaultId = id;
    }

    private void DropDefaultVolumeLocked()
    {
        if (DefaultVolume != null)
        {
            if (VolumeCallback != null)
            {
                DefaultVolume.UnregisterControlChangeNotify(VolumeCallback);
            }

            CoreAudio.Release(DefaultVolume);
        }

        DefaultVolume = null;
        DefaultId = null;
    }

    private IAudioEndpointVolume RequireDefaultVolumeLocked()
    {
        return DefaultVolume ?? throw new PcControlException(AgentErrorCodes.AudioUnavailable, "The PC has no output device.");
    }

    private IMMDeviceEnumerator RequireEnumeratorLocked()
    {
        return Enumerator ?? throw new PcControlException(AgentErrorCodes.AudioUnavailable, "The PC's audio isn't available.");
    }

    private static string? ReadFriendlyName(IMMDevice device) => CoreAudio.ReadFriendlyName(device);

    private void ForEachSessionOf(string sessionId, Action<ISimpleAudioVolume> action)
    {
        lock (AudioGate)
        {
            var found = false;
            VisitSessionsLocked((session, volume) =>
            {
                if (session.Key == sessionId)
                {
                    found = true;
                    action(volume);
                }
            });

            if (!found)
            {
                throw new PcControlException(AgentErrorCodes.NotFound, "That app is no longer playing.");
            }
        }
    }

    private sealed record SessionInfo(string Key, string Name, bool IsActive);

    /// <summary>
    /// Visits every live session on the default output that can be put down to an app.
    /// </summary>
    private void VisitSessionsLocked(Action<SessionInfo, ISimpleAudioVolume> visit)
    {
        var enumerator = RequireEnumeratorLocked();
        if (enumerator.GetDefaultAudioEndpoint(EDataFlow.Render, ERole.Console, out var device) != CoreAudio.SOk)
        {
            throw new PcControlException(AgentErrorCodes.AudioUnavailable, "The PC has no output device.");
        }

        IAudioSessionManager2? manager = null;
        IAudioSessionEnumerator? sessions = null;
        try
        {
            var iid = typeof(IAudioSessionManager2).GUID;
            Marshal.ThrowExceptionForHR(device.Activate(ref iid, CoreAudio.ClsctxAll, IntPtr.Zero, out var instance));
            manager = (IAudioSessionManager2)instance;
            Marshal.ThrowExceptionForHR(manager.GetSessionEnumerator(out sessions));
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
                    if (control.GetState(out var state) != CoreAudio.SOk || state == CoreAudio.SessionStateExpired)
                    {
                        continue;
                    }

                    var isSystem = control.IsSystemSoundsSession() == CoreAudio.SOk;
                    control.GetProcessId(out var pid);
                    var process = isSystem ? null : ProcessName(pid);
                    var key = AudioSessions.KeyFor(isSystem, process);
                    if (key == null)
                    {
                        continue;
                    }

                    var name = AppName(key, control, pid, process);
                    visit(new SessionInfo(key, name, state == CoreAudio.SessionStateActive), (ISimpleAudioVolume)session);
                }
                finally
                {
                    CoreAudio.Release(session);
                }
            }
        }
        finally
        {
            CoreAudio.Release(sessions);
            CoreAudio.Release(manager);
            CoreAudio.Release(device);
        }
    }

    private static string? ProcessName(int pid)
    {
        if (pid == 0)
        {
            return null;
        }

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

    /// <summary>
    /// The name the Windows mixer would show: the session's own display name, else the
    /// executable's description ("Google Chrome"), else the process name.
    /// </summary>
    private string AppName(string key, IAudioSessionControl2 control, int pid, string? process)
    {
        if (AppNames.TryGetValue(key, out var cached))
        {
            return cached;
        }

        string name;
        if (key == AudioSessions.SystemKey)
        {
            name = "System sounds";
        }
        else if (control.GetDisplayName(out var display) == CoreAudio.SOk
                 && !string.IsNullOrWhiteSpace(display)
                 && !display.StartsWith('@'))
        {
            // "@%SystemRoot%\…,-123" is a resource reference, not a name.
            name = display;
        }
        else
        {
            name = FileDescription(pid) ?? process ?? key;
        }

        AppNames[key] = name;
        return name;
    }

    private static string? FileDescription(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            var description = process.MainModule?.FileVersionInfo.FileDescription;
            return string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException
                                       or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            // Elevated processes refuse to be inspected; the process name will do.
            return null;
        }
    }
}

/// <summary>
/// Windows' callback for outputs coming, going and changing default. Only raises a flag.
/// </summary>
[ComVisible(true)]
public sealed class AudioNotificationClient : IMMNotificationClient
{
    private readonly Action Changed;

    /// <summary>
    /// Initializes a new instance of the <see cref="AudioNotificationClient"/> class.
    /// </summary>
    /// <param name="changed">Called on any relevant change, on a Windows thread.</param>
    public AudioNotificationClient(Action changed)
    {
        Changed = changed;
    }

    /// <inheritdoc />
    public void OnDeviceStateChanged(string deviceId, int newState) => Changed();

    /// <inheritdoc />
    public void OnDeviceAdded(string deviceId) => Changed();

    /// <inheritdoc />
    public void OnDeviceRemoved(string deviceId) => Changed();

    /// <inheritdoc />
    public void OnDefaultDeviceChanged(EDataFlow flow, ERole role, string? defaultDeviceId)
    {
        if (flow == EDataFlow.Render && role == ERole.Console)
        {
            Changed();
        }
    }

    /// <inheritdoc />
    public void OnPropertyValueChanged(string deviceId, PropertyKey key)
    {
        // Endpoints change dozens of properties; only a rename shows in the hub.
        if (key.FormatId == CoreAudio.FriendlyName.FormatId && key.PropertyId == CoreAudio.FriendlyName.PropertyId)
        {
            Changed();
        }
    }
}

/// <summary>
/// Windows' callback for the default output's volume and mute. Only raises a flag.
/// </summary>
[ComVisible(true)]
public sealed class EndpointVolumeCallback : IAudioEndpointVolumeCallback
{
    private readonly Action Changed;

    /// <summary>
    /// Initializes a new instance of the <see cref="EndpointVolumeCallback"/> class.
    /// </summary>
    /// <param name="changed">Called on every change, on a Windows thread.</param>
    public EndpointVolumeCallback(Action changed)
    {
        Changed = changed;
    }

    /// <inheritdoc />
    public int OnNotify(IntPtr notifyData)
    {
        Changed();
        return 0;
    }
}
