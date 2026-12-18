using System.Runtime.InteropServices;

namespace UtilLock.Desktop.Platform;

/// <summary>The volume of the current default output (Windows Core Audio).</summary>
internal sealed class Volume
{
    private const int Render = 0, Multimedia = 1, AllContexts = 23, Read = 0;
    private const uint Headphones = 3, Headset = 5;
    private static readonly PropertyKey FormFactor = new(new Guid("1da5d803-d492-4edd-8c23-e0c0ffee7f0e"), 0);

    private readonly IAudioEndpointVolume _endpoint;

    public string Id { get; }
    public bool IsHeadphones { get; }

    private Volume(IAudioEndpointVolume endpoint, string id, bool headphones) =>
        (_endpoint, Id, IsHeadphones) = (endpoint, id, headphones);

    /// <summary>Null when there is no output device or Windows refuses.</summary>
    public static Volume? Default()
    {
        try
        {
            var devices = (IMMDeviceEnumerator)new DeviceEnumerator();
            devices.GetDefaultAudioEndpoint(Render, Multimedia, out var device);
            var iid = typeof(IAudioEndpointVolume).GUID;
            device.Activate(in iid, AllContexts, 0, out var endpoint);
            device.GetId(out var id);
            device.OpenPropertyStore(Read, out var store);
            store.GetValue(in FormFactor, out var kind);
            return new Volume((IAudioEndpointVolume)endpoint, id, kind.Value is Headphones or Headset);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException) { return null; }
    }

    public float Level
    {
        get { _endpoint.GetMasterVolumeLevelScalar(out var level); return level; }
        set => _endpoint.SetMasterVolumeLevelScalar(value, 0);
    }

    public bool Muted
    {
        get { _endpoint.GetMute(out var muted); return muted; }
        set => _endpoint.SetMute(value, 0);
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct PropertyKey(Guid format, int id)
    {
        public readonly Guid Format = format;
        public readonly int Id = id;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariant
    {
        [FieldOffset(8)] public uint Value;
    }

    // The order of the methods is the order of the Windows interfaces; do not rearrange.
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class DeviceEnumerator;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints(int flow, int states, out nint devices);
        void GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        void Activate(in Guid iid, int context, nint parameters, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
        void OpenPropertyStore(int access, out IPropertyStore store);
        void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out int count);
        void GetAt(int index, out PropertyKey key);
        void GetValue(in PropertyKey key, out PropVariant value);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        void RegisterControlChangeNotify(nint client);
        void UnregisterControlChangeNotify(nint client);
        void GetChannelCount(out int count);
        void SetMasterVolumeLevel(float decibels, nint context);
        void SetMasterVolumeLevelScalar(float level, nint context);
        void GetMasterVolumeLevel(out float decibels);
        void GetMasterVolumeLevelScalar(out float level);
        void SetChannelVolumeLevel(int channel, float decibels, nint context);
        void SetChannelVolumeLevelScalar(int channel, float level, nint context);
        void GetChannelVolumeLevel(int channel, out float decibels);
        void GetChannelVolumeLevelScalar(int channel, out float level);
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool muted, nint context);
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
    }
}
