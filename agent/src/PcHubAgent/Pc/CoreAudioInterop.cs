using System.Runtime.InteropServices;

namespace PcHubAgent.Pc;

// Windows Core Audio interop for the PC's master volume, outputs and mixer.
//
// Members are declared in vtable order; ones the agent never calls are typed loosely
// (IntPtr) but must stay in place so the ones after them land in the right slot. IIDs
// are from the Windows SDK's mmdeviceapi.h, endpointvolume.h and audiopolicy.h.
//
// The ring silencer (Audio/CoreAudioDiscordSessions.cs) keeps its own, smaller copy of
// some of these: it is verified live and isn't worth disturbing.

#pragma warning disable SA1600, CS1591 // Interop declarations mirror the SDK; its docs apply.

public enum EDataFlow
{
    Render = 0,
    Capture = 1,
    All = 2
}

public enum ERole
{
    Console = 0,
    Multimedia = 1,
    Communications = 2
}

internal static class CoreAudio
{
    public const int DeviceStateActive = 1;
    public const int ClsctxAll = 23;
    public const int StgmRead = 0;
    public const int SOk = 0;

    /// <summary>The <c>AudioSessionStateActive</c> value of <c>AudioSessionState</c>.</summary>
    public const int SessionStateActive = 1;

    /// <summary>The <c>AudioSessionStateExpired</c> value: the app has gone.</summary>
    public const int SessionStateExpired = 2;

    /// <summary>PKEY_Device_FriendlyName: "Speakers (Realtek Audio)".</summary>
    public static readonly PropertyKey FriendlyName = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 14);

    public static IMMDeviceEnumerator CreateEnumerator() => (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();

    public static IPolicyConfig CreatePolicyConfig() => (IPolicyConfig)new PolicyConfigClientCom();

    [DllImport("ole32.dll")]
    public static extern int PropVariantClear(ref PropVariant variant);

    /// <summary>
    /// A device's name as Windows shows it ("Headset Microphone (Arctis Nova)"), or null
    /// when it can't be read.
    /// </summary>
    public static string? ReadFriendlyName(IMMDevice device)
    {
        if (device.OpenPropertyStore(StgmRead, out var store) != SOk)
        {
            return null;
        }

        try
        {
            var key = FriendlyName;
            if (store.GetValue(ref key, out var value) != SOk)
            {
                return null;
            }

            try
            {
                return value.AsString();
            }
            finally
            {
                PropVariantClear(ref value);
            }
        }
        finally
        {
            Release(store);
        }
    }

    /// <summary>
    /// Releases a COM object if it is one, ignoring nulls.
    /// </summary>
    public static void Release(object? instance)
    {
        if (instance != null && Marshal.IsComObject(instance))
        {
            Marshal.ReleaseComObject(instance);
        }
    }
}

[StructLayout(LayoutKind.Sequential)]
public readonly struct PropertyKey
{
    public readonly Guid FormatId;
    public readonly int PropertyId;

    public PropertyKey(Guid formatId, int propertyId)
    {
        FormatId = formatId;
        PropertyId = propertyId;
    }
}

/// <summary>
/// Only the string case is read: <c>VT_LPWSTR</c>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct PropVariant
{
    public const ushort VtLpwstr = 31;

    public ushort VarType;
    public ushort Reserved1;
    public ushort Reserved2;
    public ushort Reserved3;
    public IntPtr Pointer;
    public IntPtr Pointer2;

    public readonly string? AsString() => VarType == VtLpwstr ? Marshal.PtrToStringUni(Pointer) : null;
}

// Not sealed: the cast to the interface is a COM QueryInterface, which the compiler
// refuses for a sealed class that doesn't implement it.
#pragma warning disable S3260
[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
internal class MMDeviceEnumeratorCom
{
}

/// <summary>
/// The undocumented <c>CPolicyConfigClient</c>: the only way to change the default
/// output. SoundSwitch, EarTrumpet and AudioDeviceCmdlets all use it; it has been stable
/// since Windows 7, but Microsoft doesn't document it.
/// </summary>
[ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
internal class PolicyConfigClientCom
{
}
#pragma warning restore S3260

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceEnumerator
{
    [PreserveSig]
    int EnumAudioEndpoints(EDataFlow dataFlow, int stateMask, out IMMDeviceCollection devices);

    [PreserveSig]
    int GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role, out IMMDevice device);

    [PreserveSig]
    int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);

    [PreserveSig]
    int RegisterEndpointNotificationCallback(IMMNotificationClient client);

    [PreserveSig]
    int UnregisterEndpointNotificationCallback(IMMNotificationClient client);
}

[ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceCollection
{
    [PreserveSig]
    int GetCount(out int count);

    [PreserveSig]
    int Item(int index, out IMMDevice device);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDevice
{
    [PreserveSig]
    int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object instance);

    [PreserveSig]
    int OpenPropertyStore(int access, out IPropertyStore store);

    [PreserveSig]
    int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);

    [PreserveSig]
    int GetState(out int state);
}

[ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPropertyStore
{
    [PreserveSig]
    int GetCount(out int count);

    [PreserveSig]
    int GetAt(int index, out PropertyKey key);

    [PreserveSig]
    int GetValue(ref PropertyKey key, out PropVariant value);
}

/// <summary>
/// Implemented by the agent: Windows calls it when outputs come, go or change default.
/// </summary>
[ComVisible(true)]
[ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IMMNotificationClient
{
    void OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int newState);

    void OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string deviceId);

    void OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string deviceId);

    void OnDefaultDeviceChanged(EDataFlow flow, ERole role, [MarshalAs(UnmanagedType.LPWStr)] string? defaultDeviceId);

    void OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId, PropertyKey key);
}

[ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioEndpointVolume
{
    [PreserveSig]
    int RegisterControlChangeNotify(IAudioEndpointVolumeCallback callback);

    [PreserveSig]
    int UnregisterControlChangeNotify(IAudioEndpointVolumeCallback callback);

    [PreserveSig]
    int GetChannelCount(out int count);

    [PreserveSig]
    int SetMasterVolumeLevel(float levelDb, ref Guid context);

    [PreserveSig]
    int SetMasterVolumeLevelScalar(float level, ref Guid context);

    [PreserveSig]
    int GetMasterVolumeLevel(out float levelDb);

    [PreserveSig]
    int GetMasterVolumeLevelScalar(out float level);

    [PreserveSig]
    int SetChannelVolumeLevel(int channel, float levelDb, ref Guid context);

    [PreserveSig]
    int SetChannelVolumeLevelScalar(int channel, float level, ref Guid context);

    [PreserveSig]
    int GetChannelVolumeLevel(int channel, out float levelDb);

    [PreserveSig]
    int GetChannelVolumeLevelScalar(int channel, out float level);

    [PreserveSig]
    int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);

    [PreserveSig]
    int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
}

/// <summary>
/// Implemented by the agent: Windows calls it when the volume or mute changes, from any
/// app, the keyboard, or the hub.
/// </summary>
[ComVisible(true)]
[ComImport, Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IAudioEndpointVolumeCallback
{
    [PreserveSig]
    int OnNotify(IntPtr notifyData);
}

[ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionManager2
{
    [PreserveSig]
    int GetAudioSessionControl(IntPtr groupingParam, int flags, out IntPtr control);

    [PreserveSig]
    int GetSimpleAudioVolume(IntPtr groupingParam, int flags, out IntPtr volume);

    [PreserveSig]
    int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
}

[ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionEnumerator
{
    [PreserveSig]
    int GetCount(out int count);

    [PreserveSig]
    int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
}

[ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionControl2
{
    [PreserveSig]
    int GetState(out int state);

    [PreserveSig]
    int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);

    [PreserveSig]
    int SetDisplayName(IntPtr name, IntPtr context);

    [PreserveSig]
    int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);

    [PreserveSig]
    int SetIconPath(IntPtr path, IntPtr context);

    [PreserveSig]
    int GetGroupingParam(out Guid groupingParam);

    [PreserveSig]
    int SetGroupingParam(IntPtr groupingParam, IntPtr context);

    [PreserveSig]
    int RegisterAudioSessionNotification(IntPtr client);

    [PreserveSig]
    int UnregisterAudioSessionNotification(IntPtr client);

    [PreserveSig]
    int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);

    [PreserveSig]
    int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);

    [PreserveSig]
    int GetProcessId(out int pid);

    /// <returns>S_OK (0) for the system sounds session, S_FALSE (1) otherwise.</returns>
    [PreserveSig]
    int IsSystemSoundsSession();
}

/// <summary>
/// The IID ends <c>…-6DA47EF883D8</c>, checked against audioclient.h; see the ring
/// silencer's note on how a wrong one fails.
/// </summary>
[ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISimpleAudioVolume
{
    [PreserveSig]
    int SetMasterVolume(float level, ref Guid context);

    [PreserveSig]
    int GetMasterVolume(out float level);

    [PreserveSig]
    int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);

    [PreserveSig]
    int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
}

/// <summary>
/// The Windows 7+ <c>IPolicyConfig</c>. Only <see cref="SetDefaultEndpoint"/> is used;
/// the ten methods before it hold its vtable slot.
/// </summary>
[ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPolicyConfig
{
    [PreserveSig] int GetMixFormat(IntPtr deviceId, IntPtr format);
    [PreserveSig] int GetDeviceFormat(IntPtr deviceId, int defaultFormat, IntPtr format);
    [PreserveSig] int ResetDeviceFormat(IntPtr deviceId);
    [PreserveSig] int SetDeviceFormat(IntPtr deviceId, IntPtr endpointFormat, IntPtr mixFormat);
    [PreserveSig] int GetProcessingPeriod(IntPtr deviceId, int defaultPeriod, IntPtr defaultPeriodOut, IntPtr minimumPeriod);
    [PreserveSig] int SetProcessingPeriod(IntPtr deviceId, IntPtr period);
    [PreserveSig] int GetShareMode(IntPtr deviceId, IntPtr mode);
    [PreserveSig] int SetShareMode(IntPtr deviceId, IntPtr mode);
    [PreserveSig] int GetPropertyValue(IntPtr deviceId, IntPtr key, IntPtr value);
    [PreserveSig] int SetPropertyValue(IntPtr deviceId, IntPtr key, IntPtr value);

    [PreserveSig]
    int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, ERole role);
}

#pragma warning restore SA1600, CS1591
