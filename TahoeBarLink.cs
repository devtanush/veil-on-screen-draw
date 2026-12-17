using System.Runtime.InteropServices;

namespace Veil;

internal static class TahoeBarLink
{
    internal const string WindowTitle = "Veil.ScreenDrawing.Command.v1";
    private const string DrawingMode = "Veil.ScreenDrawing.Mode.v1";
    internal static readonly uint ToggleMessage = RegisterWindowMessage("Veil.ScreenDrawing.Toggle.v1");
    private static readonly uint ChangedMessage = RegisterWindowMessage("Veil.ScreenDrawing.Changed.v1");

    internal static void Publish(nint window, bool drawing)
    {
        SetProp(window, DrawingMode, drawing ? 2 : 1);
        NotifyBars();
    }

    internal static void Disconnect(nint window)
    {
        RemoveProp(window, DrawingMode);
        NotifyBars();
    }

    private static void NotifyBars()
    {
        var bars = new List<nint>();
        for (nint bar = NextBar(0); bar != 0; bar = NextBar(bar))
            bars.Add(bar);
        foreach (nint bar in bars)
            PostMessage(bar, ChangedMessage, 0, 0);
    }

    internal static Native.Display DrawingArea(Native.Display display)
    {
        var bounds = display.Bounds;
        for (nint bar = NextBar(0); bar != 0; bar = NextBar(bar))
        {
            if (IsWindowVisible(bar) && GetWindowRect(bar, out var rect) &&
                rect.Top >= display.Bounds.Top && rect.Bottom < display.Bounds.Bottom &&
                rect.Left < bounds.Right && rect.Right > bounds.Left)
            {
                bounds.Top = Math.Max(bounds.Top, rect.Bottom);
            }
        }
        return display with { Bounds = bounds };
    }

    private static nint NextBar(nint after) => FindWindowEx(0, after, null, "Tahoe Bar");

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint window, out Native.PixelRect bounds);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindowEx(nint parent, nint after, string? className, string title);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SetProp(nint window, string key, nint value);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint RemoveProp(nint window, string key);

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);
}
