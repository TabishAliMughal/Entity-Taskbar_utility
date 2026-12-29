using System.Runtime.InteropServices;

namespace EntityVerticalTaskbar.App.Interop;

/// <summary>Reads the default speaker's volume through Core Audio.</summary>
static class Audio
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Enumerator { }

    // Only the methods up to the last one used are declared, in vtable order.
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints();
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid id, int context, nint parameters, [MarshalAs(UnmanagedType.IUnknown)] out object o);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolume
    {
        void RegisterControlChangeNotify(); void UnregisterControlChangeNotify(); void GetChannelCount();
        void SetMasterVolumeLevel(); void SetMasterVolumeLevelScalar(); void GetMasterVolumeLevel();
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        void SetChannelVolumeLevel(); void SetChannelVolumeLevelScalar(); void GetChannelVolumeLevel(); void GetChannelVolumeLevelScalar();
        void SetMute();
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
    }

    /// <summary>Null when there is no audio output.</summary>
    public static (float Level, bool Muted)? Volume()
    {
        var enumerator = (IMMDeviceEnumerator)new Enumerator();
        try
        {
            if (enumerator.GetDefaultAudioEndpoint(0, 1, out var device) != 0) return null;
            var id = typeof(IAudioEndpointVolume).GUID;
            if (device.Activate(ref id, 23, 0, out var o) != 0) return null;
            var volume = (IAudioEndpointVolume)o;
            var ok = volume.GetMasterVolumeLevelScalar(out var level) == 0 & volume.GetMute(out var muted) == 0;
            Marshal.ReleaseComObject(o); Marshal.ReleaseComObject(device);
            return ok ? (level, muted) : null;
        }
        finally { Marshal.ReleaseComObject(enumerator); }
    }
}
