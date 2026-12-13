using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Veil;

internal static class Native
{
    internal const int HotkeyMessage = 0x0312;
    internal const int DisplayChanged = 0x007E;
    internal const int DpiChanged = 0x02E0;
    internal const int SettingChanged = 0x001A;
    private const int ExtendedStyle = -20;
    private const int TransparentInput = 0x20;
    private const int ToolWindow = 0x80;
    private const int NoActivate = 0x08000000;
    private const uint NoActivatePosition = 0x0010;
    private const uint KeepZOrder = 0x0004;

    [StructLayout(LayoutKind.Sequential)]
    internal record struct PixelPoint(int X, int Y)
    {
        public readonly Point ToPoint() => new(X, Y);
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PixelRect
    {
        public int Left, Top, Right, Bottom;
        public readonly int Width => Right - Left;
        public readonly int Height => Bottom - Top;
        public readonly PixelPoint Origin => new(Left, Top);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public PixelRect Bounds, Work;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins
    {
        public int Left, Right, Top, Bottom;
    }

    internal sealed record Display(nint Handle, PixelRect Bounds, PixelRect Work, bool Primary, double ScaleX, double ScaleY);

    private delegate bool MonitorCallback(nint monitor, nint dc, nint bounds, nint data);

    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorCallback callback, nint data);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);
    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(PixelPoint point, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(nint window, int index, int value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out PixelRect rect);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out PixelPoint point);
    [DllImport("user32.dll")] internal static extern int GetMessageTime();
    [DllImport("user32.dll")] private static extern nint GetMessageExtraInfo();
    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint window, ref PixelPoint point);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll", SetLastError = true)] internal static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(nint window, int id);
    [DllImport("dwmapi.dll")] private static extern int DwmExtendFrameIntoClientArea(nint window, in Margins margins);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int attribute, in int value, int size);

    internal static IReadOnlyList<Display> Displays()
    {
        var displays = new List<Display>();
        EnumDisplayMonitors(0, 0, (monitor, _, _, _) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(monitor, ref info))
            {
                var result = GetDpiForMonitor(monitor, 0, out var x, out var y);
                displays.Add(new Display(monitor, info.Bounds, info.Work, (info.Flags & 1) != 0,
                    result == 0 ? x / 96.0 : 1, result == 0 ? y / 96.0 : 1));
            }
            return true;
        }, 0);
        return displays;
    }

    internal static Display Nearest(IReadOnlyList<Display> displays, PixelPoint point)
    {
        var monitor = MonitorFromPoint(point, 2);
        return displays.FirstOrDefault(display => display.Handle == monitor) ?? displays[0];
    }

    internal static PixelPoint CursorPosition()
    {
        GetCursorPos(out var point);
        return point;
    }

    internal static bool IsPromotedPointerMessage =>
        (GetMessageExtraInfo().ToInt64() & 0xFFFFFF00L) == 0xFF515700L;

    internal static Point MouseMessagePosition(nint window, nint coordinates)
    {
        var packed = coordinates.ToInt64();
        var point = new PixelPoint(unchecked((short)packed), unchecked((short)(packed >> 16)));
        ClientToScreen(window, ref point);
        return point.ToPoint();
    }

    internal static bool LeftButtonDown => (GetAsyncKeyState(1) & 0x8000) != 0;

    internal static PixelPoint ClientOrigin(nint window)
    {
        var point = new PixelPoint();
        ClientToScreen(window, ref point);
        return point;
    }

    internal static PixelRect Bounds(Window window)
    {
        GetWindowRect(new WindowInteropHelper(window).Handle, out var bounds);
        return bounds;
    }

    internal static IReadOnlyList<nint> ThreadWindows(PixelRect area)
    {
        var windows = new List<nint>();
        EnumThreadWindows(GetCurrentThreadId(), (handle, _) =>
        {
            if (IsWindowVisible(handle) && GetWindowRect(handle, out var bounds)
                && bounds.Left < area.Right && bounds.Right > area.Left
                && bounds.Top < area.Bottom && bounds.Bottom > area.Top)
                windows.Add(handle);
            return true;
        }, 0);
        return windows;
    }

    private delegate bool ThreadWindowCallback(nint handle, nint state);
    [DllImport("user32.dll")] private static extern bool EnumThreadWindows(uint thread, ThreadWindowCallback callback, nint state);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint handle);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();

    internal static void Place(Window window, int x, int y, int width, int height, bool raise = false)
    {
        var handle = new WindowInteropHelper(window).EnsureHandle();
        SetWindowPos(handle, new nint(-1), x, y, width, height,
            NoActivatePosition | (raise ? 0 : KeepZOrder));
    }

    internal static void KeepFocus(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        SetWindowLong(handle, ExtendedStyle, GetWindowLong(handle, ExtendedStyle) | ToolWindow | NoActivate);
    }

    internal static void SetClickThrough(Window window, bool enabled)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == 0) return;
        var style = GetWindowLong(handle, ExtendedStyle);
        var next = enabled ? style | TransparentInput : style & ~TransparentInput;
        if (style == next) return;
        SetWindowLong(handle, ExtendedStyle, next);
        const uint refreshFrame = 0x0020 | 0x0001 | 0x0002;
        SetWindowPos(handle, 0, 0, 0, 0, 0, NoActivatePosition | KeepZOrder | refreshFrame);
    }

    internal static void KeepAbove(Window window, IEnumerable<Window> underneath)
    {
        const uint zOrderOnly = NoActivatePosition | 0x0001 | 0x0002 | 0x0200;
        var handle = new WindowInteropHelper(window).Handle;
        var layers = underneath.Select(layer => new WindowInteropHelper(layer).Handle).ToArray();
        var nextLayer = layers.Length - 1;
        // Keep stable window order during handwriting unless a window really needs repositioning.
        for (var below = GetWindow(handle, 2); below != 0 && nextLayer >= 0; below = GetWindow(below, 2))
        {
            if (below == layers[nextLayer]) nextLayer--;
        }
        if (nextLayer < 0) return;
        SetWindowPos(handle, 0, 0, 0, 0, 0, zOrderOnly); // HWND_TOP preserves the topmost band
        foreach (var layer in layers)
            SetWindowPos(layer, handle, 0, 0, 0, 0, zOrderOnly);
    }

    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint order);

    internal static bool ApplyAcrylic(nint handle, bool dark)
    {
        SetAttribute(handle, 20, dark ? 1 : 0); // Immersive dark mode
        SetAttribute(handle, 33, 3); // Small rounded corners
        SetAttribute(handle, 34, unchecked((int)0xFFFFFFFE)); // The toolbar draws its own outline
        var margins = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        return DwmExtendFrameIntoClientArea(handle, in margins) == 0
            && SetAttribute(handle, 38, 3) == 0; // Desktop Acrylic
    }

    private static int SetAttribute(nint handle, int attribute, int value) =>
        DwmSetWindowAttribute(handle, attribute, in value, sizeof(int));
}
