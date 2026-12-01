using System.Runtime.InteropServices;
using Microsoft.Win32;
using PCEssentials.Core;

namespace PCEssentials.Services;

/// One switch for a display's NVIDIA colour look: on applies the brightness, contrast, gamma and digital vibrance
/// from settings, off puts the driver's defaults back. It talks to the driver directly (nvapi64.dll), the way the
/// NVIDIA Control Panel does, so the panel's own sliders do not move. The driver forgets these across sign-in,
/// sleep and display changes, so the chosen state is applied again then. Every call happens on the UI thread.
public sealed class DisplayColor : IDisposable
{
    private readonly AppSettings _settings;
    private readonly System.Windows.Threading.DispatcherTimer _reapply = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly SetGammaFn? _setGamma;
    private readonly DisplayIdFn? _displayId;
    private readonly DisplayHandleFn? _displayHandle;
    private readonly DvcFn? _getDvc, _setDvc;

    /// False without an NVIDIA GPU or driver; the switch then does nothing.
    public bool Available { get; }
    public event Action? Changed;

    public DisplayColor(AppSettings settings)
    {
        _settings = settings;
        try
        {
            if (Function<InitFn>(0x0150E828) is { } init && init() == 0)
            {
                _setGamma = Function<SetGammaFn>(0x7082A053);       // NvAPI_DISP_SetTargetGammaCorrection
                _displayId = Function<DisplayIdFn>(0xAE457190);     // NvAPI_DISP_GetDisplayIdByDisplayName
                _displayHandle = Function<DisplayHandleFn>(0x35C29134); // NvAPI_GetAssociatedNvidiaDisplayHandle
                _getDvc = Function<DvcFn>(0x0E45002D);              // NvAPI_GetDVCInfoEx
                _setDvc = Function<DvcFn>(0x4A82C2B1);              // NvAPI_SetDVCLevelEx
                Available = _setGamma is not null && _displayId is not null && _displayHandle is not null && _getDvc is not null && _setDvc is not null;
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) { }
        catch (Exception ex) { Log.Error("nvapi open", ex); }
        if (!Available) return;

        _reapply.Tick += (_, _) => { _reapply.Stop(); if (_settings.DisplayColor.On is not null) Apply(); };
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        Pin();
        // Until the switch has been used once, the display is left as it was found.
        if (_settings.DisplayColor.On is not null) Apply();
    }

    /// Before the switch has ever been used, this reads the display: vibrance already at the "on" level counts as on.
    public bool IsOn
    {
        get
        {
            var c = _settings.DisplayColor;
            if (c.On is { } on) return on;
            return Available && Target() is { } name && Vibrance(name) is { } v && v.Current == Level(v, c.Vibrance) && v.Current != v.Default;
        }
    }

    public void Toggle()
    {
        if (!Available) return;
        _settings.DisplayColor.On = !IsOn;
        _settings.Save();
        Apply();
        Changed?.Invoke();
    }

    /// The name of the monitor the switch acts on, or null while it is off or unplugged.
    public string? TargetLabel =>
        Target() is { } gdi ? DisplaySwitch.List().FirstOrDefault(d => d.GdiName == gdi)?.Name ?? "Display" : null;

    /// The GDI name of the monitor the switch acts on, or null while it is off or unplugged.
    public string? TargetGdiName => Available ? Target() : null;

    /// Moves the switch to another monitor, by its GDI name. The one it leaves goes back to the driver's defaults.
    public void SetTarget(string gdiName)
    {
        if (!Available || MonitorId(gdiName) is not { } id) return;
        var c = _settings.DisplayColor;
        var old = Target();
        if (old == gdiName) return;
        // Before the switch has ever been used, a display already showing the look counts as on; that carries over.
        var on = IsOn;
        if (old is not null && on) Apply(old, false);
        c.Monitor = id;
        if (c.On is not null || on) c.On = on;
        _settings.Save();
        if (c.On is not null) Apply();
        Changed?.Invoke();
    }

    /// Settles on the monitor that is primary now, by its hardware id. Otherwise turning that monitor off would
    /// hand the look to whichever one became primary in its place.
    private void Pin()
    {
        if (_settings.DisplayColor.Monitor.Length > 0 || Target() is not { } name || MonitorId(name) is not { } id) return;
        _settings.DisplayColor.Monitor = id;
        _settings.Save();
    }

    /// The model id ("GSM5B38") of the monitor on a display.
    private static string? MonitorId(string gdiName)
    {
        var monitor = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
        // The id reads MONITOR, the model's id, a class id and an instance number, with backslashes between.
        return EnumDisplayDevices(gdiName, 0, ref monitor, 0) && monitor.Id.Split((char)92) is { Length: > 1 } parts && parts[1].Length > 0 ? parts[1] : null;
    }

    private void Apply()
    {
        if (Target() is { } name) Apply(name, _settings.DisplayColor.On == true);
    }

    private void Apply(string name, bool on)
    {
        try
        {
            var c = _settings.DisplayColor;
            if (_displayId!(name, out var id) != 0) return;
            var ramp = on ? DisplayColorCurve.Ramp(c.Brightness, c.Contrast, c.Gamma) : DisplayColorCurve.Ramp(50, 50, 1);
            // NV_GAMMA_CORRECTION_EX: the version, 1024 RGB triples, then a field the driver wants set to 1.
            var size = 4 + ramp.Length * 4 + 4;
            var data = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.WriteInt32(data, size | 1 << 16);
                Marshal.Copy(ramp, 0, data + 4, ramp.Length);
                Marshal.WriteInt32(data + 4 + ramp.Length * 4, 1);
                var status = _setGamma!(id, data);
                if (status != 0) Log.Info($"display colour: gamma refused ({status})");
            }
            finally { Marshal.FreeHGlobal(data); }

            if (Vibrance(name) is not { } v || _displayHandle!(name, out var handle) != 0) return;
            v.Current = on ? Level(v, c.Vibrance) : v.Default;
            var dvc = _setDvc!(handle, 0, ref v);
            if (dvc != 0) Log.Info($"display colour: vibrance refused ({dvc})");
        }
        catch (Exception ex) { Log.Error("display colour", ex); }
    }

    private DvcInfo? Vibrance(string name)
    {
        if (_displayHandle!(name, out var handle) != 0) return null;
        var info = new DvcInfo { Version = (uint)Marshal.SizeOf<DvcInfo>() | 1 << 16 };
        return _getDvc!(handle, 0, ref info) == 0 ? info : null;
    }

    /// A vibrance percentage on the driver's own scale.
    private static int Level(DvcInfo v, int percent) =>
        v.Min + (int)Math.Round((v.Max - v.Min) * Math.Clamp(percent, 0, 100) / 100.0);

    /// The GDI name ("\\.\DISPLAY1") of the display to act on: the one whose monitor id contains the configured
    /// text, or the primary display when none is configured.
    private string? Target()
    {
        var wanted = _settings.DisplayColor.Monitor;
        for (uint i = 0; ; i++)
        {
            var adapter = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
            if (!EnumDisplayDevices(null, i, ref adapter, 0)) return null;
            if ((adapter.Flags & 1) == 0) continue; // not part of the desktop
            if (wanted.Length == 0)
            {
                if ((adapter.Flags & 4) != 0) return adapter.Name;
                continue;
            }
            var monitor = new DisplayDevice { Size = adapter.Size };
            if (EnumDisplayDevices(adapter.Name, 0, ref monitor, 0) && monitor.Id.Contains(wanted, StringComparison.OrdinalIgnoreCase))
                return adapter.Name;
        }
    }

    private void OnDisplayChanged(object? sender, EventArgs e) => ReapplySoon();

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) ReapplySoon();
    }

    /// Display changes arrive in bursts and off the UI thread; one apply follows once they settle.
    private void ReapplySoon() => _reapply.Dispatcher.BeginInvoke(() => { _reapply.Stop(); _reapply.Start(); });

    public void Dispose()
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _reapply.Stop();
    }

    private static T? Function<T>(uint id) where T : Delegate
    {
        var pointer = nvapi_QueryInterface(id);
        return pointer == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer<T>(pointer);
    }

    [StructLayout(LayoutKind.Sequential)] private struct DvcInfo { public uint Version; public int Current, Min, Max, Default; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Text;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int InitFn();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int SetGammaFn(uint displayId, IntPtr data);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DisplayIdFn([MarshalAs(UnmanagedType.LPStr)] string name, out uint displayId);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DisplayHandleFn([MarshalAs(UnmanagedType.LPStr)] string name, out IntPtr handle);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DvcFn(IntPtr handle, uint output, ref DvcInfo info);

    [DllImport("nvapi64.dll", CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr nvapi_QueryInterface(uint id);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplayDevices(string? device, uint index, ref DisplayDevice info, uint flags);
}
