using System.Runtime.InteropServices;

namespace IslandX.Services;

/// <summary>
/// The processes recording from any microphone, from Core Audio's capture sessions (audiopolicy.h).
/// Windows calls back when a session starts, stops or appears; no polling. Devices plugged in
/// later are picked up when the watcher is made again (on a default-device change).
/// Make it on an MTA thread: Core Audio sends no session notifications to an STA.
/// </summary>
public sealed class MicrophoneSessions : IDisposable
{
    const int eCapture = 1, DEVICE_STATE_ACTIVE = 1, CLSCTX_ALL = 0x17, AudioSessionStateActive = 1;

    readonly List<IAudioSessionManager2> _managers = [];
    readonly List<(IAudioSessionControl Session, SessionEvents Events)> _sessions = [];
    readonly NewSessions _newSessions;
    readonly Lock _lock = new(), _refresh = new();
    bool _disposed;

    /// <summary>The ids of the processes recording now. Raised on a Windows thread whenever a session changes.</summary>
    public event Action<IReadOnlyList<int>>? Changed;

    /// <exception cref="COMException">No audio service.</exception>
    public MicrophoneSessions()
    {
        _newSessions = new NewSessions(this);
        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        try
        {
            Marshal.ThrowExceptionForHR(enumerator.EnumAudioEndpoints(eCapture, DEVICE_STATE_ACTIVE, out IntPtr raw));
            var devices = (IMMDeviceCollection)Marshal.GetObjectForIUnknown(raw);
            Marshal.Release(raw);
            try
            {
                Marshal.ThrowExceptionForHR(devices.GetCount(out uint count));
                for (uint i = 0; i < count; i++)
                {
                    if (devices.Item(i, out IMMDevice device) != 0)
                    {
                        continue;
                    }
                    try
                    {
                        Guid iid = typeof(IAudioSessionManager2).GUID;
                        if (device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out object manager) == 0)
                        {
                            AddManager((IAudioSessionManager2)manager);
                        }
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(device);
                    }
                }
            }
            finally
            {
                Marshal.ReleaseComObject(devices);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(enumerator);
        }
    }

    void AddManager(IAudioSessionManager2 manager)
    {
        _managers.Add(manager);
        // The enumerator first: Windows only starts sending new-session notifications after it was asked for one.
        if (manager.GetSessionEnumerator(out var sessions) == 0)
        {
            try
            {
                if (sessions.GetCount(out int count) == 0)
                {
                    for (int i = 0; i < count; i++)
                    {
                        if (sessions.GetSession(i, out var session) == 0)
                        {
                            Watch(session);
                        }
                    }
                }
            }
            finally
            {
                Marshal.ReleaseComObject(sessions);
            }
        }
        manager.RegisterSessionNotification(_newSessions);
    }

    void Watch(IAudioSessionControl session)
    {
        var events = new SessionEvents(this);
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }
            _sessions.Add((session, events));
        }
        session.RegisterAudioSessionNotification(events);
    }

    /// <summary>Reads every session again and raises <see cref="Changed"/>.</summary>
    public void Refresh()
    {
        lock (_refresh) // One at a time, so the last report is the latest state.
        {
            ReadAndReport();
        }
    }

    void ReadAndReport()
    {
        var recording = new List<int>();
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }
            foreach (var (session, _) in _sessions)
            {
                try
                {
                    if (session.GetState(out int state) == 0 && state == AudioSessionStateActive
                        && session is IAudioSessionControl2 info && info.GetProcessId(out uint pid) == 0 && pid != 0)
                    {
                        recording.Add((int)pid);
                    }
                }
                catch (COMException)
                {
                    // A session that just went away.
                }
                catch (InvalidComObjectException)
                {
                }
            }
        }
        Changed?.Invoke(recording);
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            foreach (var (session, events) in _sessions)
            {
                try
                {
                    session.UnregisterAudioSessionNotification(events);
                    Marshal.ReleaseComObject(session);
                }
                catch (COMException)
                {
                }
            }
            _sessions.Clear();
            foreach (var manager in _managers)
            {
                try
                {
                    manager.UnregisterSessionNotification(_newSessions);
                    Marshal.ReleaseComObject(manager);
                }
                catch (COMException)
                {
                }
            }
            _managers.Clear();
        }
    }

    [ComVisible(true)]
    sealed class NewSessions(MicrophoneSessions owner) : IAudioSessionNotification
    {
        public int OnSessionCreated(IAudioSessionControl session)
        {
            owner.Watch(session);
            owner.Refresh();
            return 0;
        }
    }

    [ComVisible(true)]
    sealed class SessionEvents(MicrophoneSessions owner) : IAudioSessionEvents
    {
        public int OnDisplayNameChanged(IntPtr name, IntPtr context) => 0;
        public int OnIconPathChanged(IntPtr path, IntPtr context) => 0;
        public int OnSimpleVolumeChanged(float volume, int muted, IntPtr context) => 0;
        public int OnChannelVolumeChanged(uint count, IntPtr volumes, uint changed, IntPtr context) => 0;
        public int OnGroupingParamChanged(IntPtr grouping, IntPtr context) => 0;

        public int OnStateChanged(int state)
        {
            owner.Refresh();
            return 0;
        }

        public int OnSessionDisconnected(int reason)
        {
            owner.Refresh();
            return 0;
        }
    }
}

[ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDeviceCollection
{
    [PreserveSig] int GetCount(out uint count);
    [PreserveSig] int Item(uint index, out IMMDevice device);
}

[ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioSessionManager2
{
    [PreserveSig] int GetAudioSessionControl(IntPtr sessionGuid, uint streamFlags, out IAudioSessionControl session);
    [PreserveSig] int GetSimpleAudioVolume(IntPtr sessionGuid, uint streamFlags, out IntPtr volume);
    [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    [PreserveSig] int RegisterSessionNotification(IAudioSessionNotification notification);
    [PreserveSig] int UnregisterSessionNotification(IAudioSessionNotification notification);
}

[ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioSessionEnumerator
{
    [PreserveSig] int GetCount(out int count);
    [PreserveSig] int GetSession(int index, out IAudioSessionControl session);
}

[ComImport, Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioSessionControl
{
    [PreserveSig] int GetState(out int state);
    [PreserveSig] int GetDisplayName(out IntPtr name);
    [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr context);
    [PreserveSig] int GetIconPath(out IntPtr path);
    [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, IntPtr context);
    [PreserveSig] int GetGroupingParam(out Guid grouping);
    [PreserveSig] int SetGroupingParam(ref Guid grouping, IntPtr context);
    [PreserveSig] int RegisterAudioSessionNotification(IAudioSessionEvents events);
    [PreserveSig] int UnregisterAudioSessionNotification(IAudioSessionEvents events);
}

[ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioSessionControl2
{
    [PreserveSig] int GetState(out int state);
    [PreserveSig] int GetDisplayName(out IntPtr name);
    [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr context);
    [PreserveSig] int GetIconPath(out IntPtr path);
    [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, IntPtr context);
    [PreserveSig] int GetGroupingParam(out Guid grouping);
    [PreserveSig] int SetGroupingParam(ref Guid grouping, IntPtr context);
    [PreserveSig] int RegisterAudioSessionNotification(IAudioSessionEvents events);
    [PreserveSig] int UnregisterAudioSessionNotification(IAudioSessionEvents events);
    [PreserveSig] int GetSessionIdentifier(out IntPtr id);
    [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr id);
    [PreserveSig] int GetProcessId(out uint pid);
}

[ComImport, Guid("641DD20B-4D41-49CC-ABA3-174B9477BB08"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioSessionNotification
{
    [PreserveSig] int OnSessionCreated(IAudioSessionControl session);
}

[ComImport, Guid("24918ACC-64B3-37C1-8CA9-74A66E9957A8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioSessionEvents
{
    [PreserveSig] int OnDisplayNameChanged(IntPtr name, IntPtr context);
    [PreserveSig] int OnIconPathChanged(IntPtr path, IntPtr context);
    [PreserveSig] int OnSimpleVolumeChanged(float volume, int muted, IntPtr context);
    [PreserveSig] int OnChannelVolumeChanged(uint count, IntPtr volumes, uint changed, IntPtr context);
    [PreserveSig] int OnGroupingParamChanged(IntPtr grouping, IntPtr context);
    [PreserveSig] int OnStateChanged(int state);
    [PreserveSig] int OnSessionDisconnected(int reason);
}
