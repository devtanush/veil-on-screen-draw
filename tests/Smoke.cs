using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;

internal static class Smoke
{
    [StructLayout(LayoutKind.Sequential)]
    private struct CursorPoint { public int X, Y; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string? kind, string title);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out CursorPoint point);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(CursorPoint point);
    [DllImport("user32.dll")] private static extern bool ScreenToClient(IntPtr window, ref CursorPoint point);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr flags, IntPtr position);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint x, uint y, uint data, UIntPtr extra);
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindow callback, IntPtr parameter);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder title, int size);
    private delegate bool EnumWindow(IntPtr window, IntPtr parameter);

    private const string Handle = "Veil · Handle";
    private const string Tools = "Veil · Tools";
    private const string Canvas = "Veil · Canvas";
    private const string Backdrop = "Veil · Frosted backdrop";
    private const string Settings = "Veil Settings";
    private static uint processId;

    [STAThread]
    private static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../.."));
        var file = args.Length > 0 ? Path.GetFullPath(args[0]) : Path.Combine(root, "dist", "Release", "Veil.exe");
        var output = Path.Combine(root, "tests", "obj");
        Directory.CreateDirectory(output);
        using var log = args.Length == 0
            ? new StreamWriter(Path.Combine(output, "DesktopSmoke.log")) { AutoFlush = true }
            : null;
        if (log is not null)
        {
            Console.SetOut(log);
            Console.SetError(log);
        }
        var data = Path.Combine(output, "smoke-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(data, "settings.json"), """{"StartupPromptShown":true}""");
        var work = Screen.PrimaryScreen!.WorkingArea;
        var scale = Math.Min(1, Math.Min((work.Width - 160) / 450.0, (work.Height - 160) / 430.0));
        GetCursorPos(out var originalCursor);
        if (FindWindow(null, Handle) != IntPtr.Zero)
        {
            Console.Error.WriteLine("Quit the running Veil instance before running the desktop smoke test.");
            return 1;
        }

        using var background = new Form
        {
            Text = "Veil test surface",
            StartPosition = FormStartPosition.Manual,
            Bounds = new Rectangle(work.X + 50, work.Y + 50, work.Width - 100, work.Height - 100),
            BackColor = Color.FromArgb(58, 63, 72),
            FormBorderStyle = FormBorderStyle.None
        };
        var clicks = 0;
        var keys = 0;
        var scrolls = 0;
        var escapes = 0;
        background.MouseDown += (_, _) => clicks++;
        background.MouseWheel += (_, _) => scrolls++;
        background.KeyDown += (_, e) =>
        {
            if (e.KeyCode is Keys.Z or Keys.F) keys++;
            if (e.KeyCode == Keys.Escape) escapes++;
        };
        background.Show();
        SetForegroundWindow(background.Handle);
        Pump(150);
        using var veil = Launch(file, data);
        try
        {
            processId = (uint)veil.Id;
            Eventually(() => Visible(Handle), "inactive handle appears");
            Check(!Visible(Canvas) && !Visible(Tools), "canvas and toolbar start hidden");
            var origin = new Point(background.Left + 50, background.Top + 75);
            Point At(int x, int y) => new(origin.X + (int)(x * scale), origin.Y + (int)(y * scale));
            var untouched = At(240, 100);
            var before = Pixel(untouched);
            Click(At(5, 5));
            Chord(0x46);
            Eventually(() => clicks == 1 && keys == 1, "inactive mouse and keyboard reach underlying window");

            Chord(0x11, 0x10, 0x44);
            Eventually(() => Visible(Canvas) && Visible(Tools) && !Visible(Handle), "global shortcut enters drawing mode");
            var after = Pixel(untouched);
            Check(Math.Abs(before.R - after.R) <= 1 && Math.Abs(before.G - after.G) <= 1
                && Math.Abs(before.B - after.B) <= 1, "untouched canvas pixels leave the screen visible");
            Check(GetForegroundWindow() == background.Handle, "drawing mode preserves foreground focus");
            var canvasCount = CountWindows(Canvas);
            Check(canvasCount == Screen.AllScreens.Length, $"one canvas per display ({canvasCount})");
            foreach (var screen in Screen.AllScreens)
                Console.WriteLine($"Display {screen.DeviceName}: {screen.Bounds}");
            var toolbar = AutomationElement.FromHandle(FindWindow(null, Tools));
            var positions = new[] { "Cursor", "Pen · Click again for color and width", "Eraser", "Lasso", "Shapes", "Erase all · Ctrl+Z to undo", "Frosted backdrop" }
                .Select(name => Button(name).Current.BoundingRectangle.Left).ToArray();
            Check(positions.SequenceEqual(positions.Order()), "Lasso appears between Eraser and Shapes");
            var original = toolbar.Current.BoundingRectangle;
            var grip = Center(Button("Drag to move · Right-click for settings").Current.BoundingRectangle);
            Drag(grip, new Point(grip.X - 145, grip.Y - 130));
            Eventually(() => toolbar.Current.BoundingRectangle.Left < original.Left - 100, "grip moves active toolbar");
            var moved = toolbar.Current.BoundingRectangle;
            if (log is not null)
            {
                var region = new Rectangle((int)moved.Left, (int)moved.Top, (int)moved.Width, (int)moved.Height);
                if (background.Bounds.Contains(region))
                {
                    using var bitmap = new Bitmap(region.Width, region.Height);
                    using var graphics = Graphics.FromImage(bitmap);
                    graphics.CopyFromScreen(region.Location, Point.Empty, region.Size);
                    bitmap.Save(Path.Combine(output, "Toolbar.png"));
                }
            }

            var start = At(20, 40);
            var end = At(190, 40);
            var middle = At(100, 40);

            // Exercise both strokes even if the input queue omits every intermediate mouse move.
            var quickStart = At(42, 64);
            var canvas = WindowFromPoint(new CursorPoint { X = quickStart.X, Y = quickStart.Y });
            PostStroke(canvas, quickStart, At(75, 64), 0x0201);
            PostStroke(canvas, At(42, 74), At(75, 74), 0x0203);
            Eventually(() => IsInk(At(58, 64)) && IsInk(At(58, 74)) && !IsInk(At(58, 69)),
                "two rapid strokes draw an equals sign even without any move packets");
            Chord(0x11, 0x5A);
            Eventually(() => IsInk(At(58, 64)) && !IsInk(At(58, 74)), "either short stroke can be undone independently");
            Chord(0x11, 0x5A);
            Eventually(() => !IsInk(At(58, 64)), "both short strokes can be undone");

            PostStroke(canvas, At(42, 64), At(75, 64), 0x0201);
            PostStroke(canvas, At(42, 74), At(75, 74), 0x0201);
            PostStroke(canvas, At(100, 74), At(130, 74), 0x0201);
            Eventually(() => IsInk(At(58, 74)) && IsInk(At(115, 74)), "marks are ready for lasso selection");
            ClickButton("Lasso");
            PostStroke(canvas, At(34, 56), At(34, 82), 0x0201, At(83, 56), At(83, 82));
            Eventually(() => Button("Delete selection").Current.IsEnabled, "lasso enables deletion for enclosed marks");
            Check(IsInk(At(58, 64)) && IsInk(At(58, 74)), "lasso leaves selected marks until deletion");
            Chord(0x2E);
            Eventually(() => !IsInk(At(58, 64)) && !IsInk(At(58, 74)) && IsInk(At(115, 74)),
                "Delete removes both selected marks and keeps outside ink");
            Chord(0x11, 0x5A);
            Eventually(() => IsInk(At(58, 64)) && IsInk(At(58, 74)), "one undo restores both selected marks");
            ClickButton("Pen · Click again for color and width");
            ClickButton("Erase all · Ctrl+Z to undo");
            Eventually(() => !IsInk(At(58, 64)) && !IsInk(At(115, 74)), "canvas is clear after the lasso check");

            Drag(start, end);
            Eventually(() => IsInk(middle), "pen renders a freehand stroke");
            Check(clicks == 1, "active canvas intercepts mouse clicks");

            ClickButton("Frosted backdrop");
            Eventually(() => Visible(Backdrop) && IsInk(middle) && Button("Frosted backdrop").Current.ItemStatus == "On",
                "full-screen backdrop opens behind the existing ink");
            ClickButton("Frosted backdrop");
            Eventually(() => !Visible(Backdrop) && IsInk(middle), "second click closes the backdrop and leaves ink visible");

            ClickButton("Cursor");
            Eventually(() => Button("Cursor").Current.ItemStatus == "Selected" && IsInk(middle), "cursor mode leaves ink visible");
            Click(middle);
            mouse_event(0x0800, 0, 0, 120, UIntPtr.Zero);
            Chord(0x11, 0x5A);
            Chord(0x1B);
            Eventually(() => clicks == 2 && scrolls == 1 && keys == 2 && escapes == 1 && IsInk(middle),
                "clicks directly on ink, scroll, Ctrl+Z, and Esc reach the underlying window");
            ClickButton("Pen · Click again for color and width");
            Click(At(220, 40));
            Eventually(() => IsInk(At(220, 40)) && clicks == 2, "switching back to Pen intercepts input and renders ink");
            Chord(0x11, 0x5A);
            Eventually(() => !IsInk(At(220, 40)) && IsInk(middle), "Ctrl+Z undoes the most recent mark");
            Chord(0x11, 0x10, 0x5A);
            Eventually(() => IsInk(At(220, 40)), "Ctrl+Shift+Z restores the mark");
            CheckAdditionalDisplays();

            var eraser = Center(Button("Eraser").Current.BoundingRectangle);
            var under = WindowFromPoint(new CursorPoint { X = eraser.X, Y = eraser.Y });
            var underTitle = new StringBuilder(100);
            GetWindowText(under, underTitle, underTitle.Capacity);
            Console.WriteLine($"Eraser at {eraser}, hit {underTitle}, DPI {GetDpiForWindow(under)}");
            Click(eraser);
            Eventually(() => Button("Eraser").Current.ItemStatus == "Selected", "eraser tool is selected");
            Drag(At(100, 20), At(100, 62));
            Eventually(() => !IsInk(middle) && !IsInk(At(24, 40)) && IsInk(At(220, 40)),
                "eraser removes the entire intersected stroke only");
            Chord(0x11, 0x5A);
            Eventually(() => IsInk(middle), "erasing is undoable");

            foreach (var (shape, row, probe) in new[]
            {
                ("Line", 100, At(100, 100)), ("Arrow", 150, At(100, 150)),
                ("Rectangle", 200, At(100, 200)), ("Circle", 280, At(100, 280))
            })
            {
                ClickButton("Shapes");
                ClickButton(shape);
                var interval = shape is "Line" or "Arrow" ? 0 : 48;
                Drag(At(20, row), At(180, row + interval));
                Eventually(() => IsInk(probe), shape + " renders from drag input");
            }

            ClickButton("Shapes");
            ClickButton("Ellipse");
            Drag(At(430, 150), At(270, 100));
            var ellipseTop = At(350, 100);
            Eventually(() => IsInk(ellipseTop) && IsInk(At(430, 125)) && !IsInk(At(350, 125)),
                "ellipse uses independent width and height in a reverse drag");

            ClickButton("Shapes");
            ClickButton("Triangle");
            Drag(At(270, 220), At(430, 300));
            var triangleBase = At(350, 300);
            Eventually(() => IsInk(At(350, 220)) && IsInk(triangleBase) && IsInk(At(310, 260)) && !IsInk(At(270, 220)),
                "triangle renders its apex, base, and diagonal");
            Chord(0x11, 0x5A);
            Eventually(() => !IsInk(triangleBase) && IsInk(ellipseTop), "undo removes the triangle");
            Chord(0x11, 0x10, 0x5A);
            Eventually(() => IsInk(triangleBase), "redo restores the triangle");

            ClickButton("Shapes");
            ClickButton("Triangles");
            ClickButton("Right-angled triangle");
            Drag(At(20, 320), At(100, 370));
            Eventually(() => IsInk(At(20, 350)) && IsInk(At(60, 370)) && IsInk(At(60, 345)),
                "right triangle renders two perpendicular legs and a hypotenuse");
            ClickButton("Shapes");
            ClickButton("Polygons");
            ClickButton("Hexagon");
            Drag(At(270, 322), At(350, 402));
            Eventually(() => IsInk(At(310, 322)) && IsInk(At(310, 402)), "regular hexagon renders");
            ClickButton("Shapes");
            ClickButton("Circles");
            ClickButton("120°");
            ClickButton("Sector");
            Drag(At(356, 324), At(436, 404));
            Eventually(() => IsInk(At(396, 324)) && IsInk(At(396, 364)), "sector renders its arc and center");

            ClickButton("Erase all · Ctrl+Z to undo");
            Eventually(() => !IsInk(middle) && !IsInk(At(100, 280)) && !IsInk(ellipseTop) && !IsInk(triangleBase),
                "erase all clears every drawing");
            Chord(0x11, 0x5A);
            Eventually(() => IsInk(middle) && IsInk(At(100, 280)) && IsInk(ellipseTop) && IsInk(triangleBase),
                "undo restores the cleared drawings");

            ClickButton("Pen · Click again for color and width");
            ClickButton("Pen · Click again for color and width");
            ClickButton("Sky");
            var width = Center(Find("Stroke width", ControlType.Slider).Current.BoundingRectangle);
            Click(new Point(width.X + 30, width.Y));
            Click(At(20, 390));
            Drag(At(20, 410), At(180, 410));
            Eventually(() => IsBlue(At(100, 410)) && IsBlue(At(100, 412)), "pen palette and stroke width apply to new ink");

            Chord(0x1B);
            Eventually(() => Visible(Handle) && FindWindow(null, Canvas) == IntPtr.Zero && !Visible(Tools) && !IsInk(middle),
                "Escape restores the desktop and destroys the full-size canvas windows");
            Check(GetForegroundWindow() == background.Handle, "foreground focus remains with the underlying application");
            var initialClicks = clicks;
            var initialKeys = keys;
            Click(middle);
            Chord(0x11, 0x5A);
            Eventually(() => clicks == initialClicks + 1 && keys == initialKeys + 1, "mouse and Ctrl+Z pass through while inactive");
            Click(Center(AutomationElement.FromHandle(FindWindow(null, Handle)).Current.BoundingRectangle));
            Eventually(() => Visible(Tools) && IsInk(middle), "pill activates drawing and restores hidden ink");
            Check(Math.Abs(toolbar.Current.BoundingRectangle.Left - moved.Left) < 3, "toolbar remembers its last position");

            Chord(0x11, 0x10, 0x44);
            Eventually(() => Visible(Handle), "global shortcut exits drawing mode");
            RightClick(Center(AutomationElement.FromHandle(FindWindow(null, Handle)).Current.BoundingRectangle));
            Click(Center(Find("Settings", ControlType.MenuItem).Current.BoundingRectangle));
            Eventually(() => Visible(Settings), "pill menu opens settings");
            Click(Center(Find("Drawing shortcut", ControlType.Edit).Current.BoundingRectangle));
            Chord(0x11, 0x10, 0x59);
            ClickButton("Top left");
            ClickButton("Save");
            Eventually(() => !Visible(Settings) && Visible(Handle), "settings save and close");
            var handle = AutomationElement.FromHandle(FindWindow(null, Handle)).Current.BoundingRectangle;
            Check(handle.Left < work.Left + 50 && handle.Top < work.Top + 50, "pill moves to the selected corner");
            Chord(0x11, 0x10, 0x44);
            Pump(150);
            Check(!Visible(Tools), "old shortcut is released");
            Chord(0x11, 0x10, 0x59);
            Eventually(() => Visible(Tools), "custom global shortcut activates drawing");
            Chord(0x1B);
            QuitVeil();
            Check(veil.WaitForExit(3000) && veil.ExitCode == 0, "quit shuts down cleanly");

            using var launchedAgain = Launch(file, data);
            try
            {
                processId = (uint)launchedAgain.Id;
                Eventually(() => Visible(Handle), "published executable relaunches");
                Chord(0x11, 0x10, 0x59);
                Eventually(() => Visible(Tools), "custom shortcut survives restart");
                var restored = AutomationElement.FromHandle(FindWindow(null, Tools)).Current.BoundingRectangle;
                Check(Math.Abs(restored.Left - moved.Left) < 3 && Math.Abs(restored.Top - moved.Top) < 3,
                    "toolbar position survives restart");
                Chord(0x1B);
                QuitVeil();
                Check(launchedAgain.WaitForExit(3000) && launchedAgain.ExitCode == 0, "restarted application shuts down cleanly");
            }
            finally
            {
                if (!launchedAgain.HasExited) launchedAgain.Kill();
            }
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            GetCursorPos(out var cursor);
            Console.Error.WriteLine($"Foreground {GetForegroundWindow():X}; test surface {background.Handle:X}; cursor ({cursor.X}, {cursor.Y}); clicks {clicks}; keys {keys}.");
            if (veil.HasExited) Console.Error.WriteLine($"Veil exit code {veil.ExitCode}");
            return 1;
        }
        finally
        {
            if (!veil.HasExited) veil.Kill();
            SetCursorPos(originalCursor.X, originalCursor.Y);
        }
    }

    private static Process Launch(string file, string data)
    {
        var start = new ProcessStartInfo(file) { UseShellExecute = false };
        start.Environment["VEIL_DATA_DIR"] = data;
        return Process.Start(start) ?? throw new InvalidOperationException("Could not start Veil.");
    }

    private static void CheckAdditionalDisplays()
    {
        var primary = Screen.PrimaryScreen!.Bounds;
        foreach (var display in Screen.AllScreens)
        {
            if (display.Primary) continue;
            var bounds = display.Bounds;
            var center = new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
            Drag(new Point(center.X - 45, center.Y), new Point(center.X + 45, center.Y));
            Eventually(() => IsInk(center), $"ink renders on {display.DeviceName}");
            Chord(0x11, 0x5A);

            if (Crossing(primary, bounds) is not { } crossing) continue;
            Drag(crossing.Start, crossing.End);
            Eventually(() => IsInk(crossing.Start) && IsInk(crossing.End), "one stroke crosses the monitor boundary");
            Chord(0x11, 0x5A);
        }
    }

    private static (Point Start, Point End)? Crossing(Rectangle primary, Rectangle other)
    {
        var top = Math.Max(primary.Top, other.Top);
        var bottom = Math.Min(primary.Bottom, other.Bottom);
        var y = (top + bottom) / 2;
        if (bottom - top > 100)
        {
            if (primary.Right == other.Left) return (new Point(primary.Right - 55, y), new Point(other.Left + 55, y));
            if (primary.Left == other.Right) return (new Point(primary.Left + 55, y), new Point(other.Right - 55, y));
        }

        var left = Math.Max(primary.Left, other.Left);
        var right = Math.Min(primary.Right, other.Right);
        var x = (left + right) / 2;
        if (right - left > 100)
        {
            if (primary.Bottom == other.Top) return (new Point(x, primary.Bottom - 55), new Point(x, other.Top + 55));
            if (primary.Top == other.Bottom) return (new Point(x, primary.Top + 55), new Point(x, other.Bottom - 55));
        }
        return null;
    }

    private static void QuitVeil()
    {
        Eventually(() => Visible(Handle), "handle is available before quit");
        RightClick(Center(AutomationElement.FromHandle(FindWindow(null, Handle)).Current.BoundingRectangle));
        Click(Center(Find("Quit Veil", ControlType.MenuItem).Current.BoundingRectangle));
    }

    private static bool Visible(string title)
    {
        var window = FindWindow(null, title);
        return window != IntPtr.Zero && IsWindowVisible(window);
    }

    private static int CountWindows(string title)
    {
        var count = 0;
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out var owner);
            if (owner != processId || !IsWindowVisible(window)) return true;
            var name = new StringBuilder(100);
            GetWindowText(window, name, name.Capacity);
            if (name.ToString() == title) count++;
            return true;
        }, IntPtr.Zero);
        return count;
    }

    private static AutomationElement Find(string name, ControlType type)
    {
        AutomationElement? match = null;
        Eventually(() =>
        {
            var windows = AutomationElement.RootElement.FindAll(TreeScope.Children,
                new PropertyCondition(AutomationElement.ProcessIdProperty, (int)processId));
            var query = new AndCondition(new PropertyCondition(AutomationElement.NameProperty, name),
                new PropertyCondition(AutomationElement.ControlTypeProperty, type));
            foreach (AutomationElement window in windows)
            {
                match = window.FindFirst(TreeScope.Descendants, query);
                if (match is not null && !match.Current.IsOffscreen) return true;
            }
            return false;
        }, $"locate {name}", report: false);
        return match!;
    }

    private static AutomationElement Button(string name) => Find(name, ControlType.Button);
    private static void ClickButton(string name) => Click(Center(Button(name).Current.BoundingRectangle));
    private static Point Center(System.Windows.Rect rect) => new((int)(rect.Left + rect.Width / 2), (int)(rect.Top + rect.Height / 2));

    private static bool IsInk(Point point)
    {
        var color = Pixel(point);
        return color.R > 205 && color.G is > 60 and < 150 && color.B < 150;
    }

    private static bool IsBlue(Point point)
    {
        var color = Pixel(point);
        return color.B > 195 && color.G > 130 && color.R < 135;
    }

    private static Color Pixel(Point point)
    {
        using var bitmap = new Bitmap(1, 1);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.CopyFromScreen(point, Point.Empty, new Size(1, 1), CopyPixelOperation.SourceCopy);
        return bitmap.GetPixel(0, 0);
    }

    private static void Click(Point point) => MouseClick(point, 0x0002, 0x0004);
    private static void RightClick(Point point) => MouseClick(point, 0x0008, 0x0010);

    private static void PostStroke(IntPtr canvas, Point start, Point end, uint downMessage, params Point[] path)
    {
        Send(downMessage, start, 1);
        foreach (var point in path) Send(0x0200, point, 1);
        Send(0x0202, end, 0);

        void Send(uint message, Point point, int flags)
        {
            var client = new CursorPoint { X = point.X, Y = point.Y };
            if (!ScreenToClient(canvas, ref client))
                throw new InvalidOperationException("The test point could not be mapped to the canvas.");
            var coordinates = unchecked((ushort)client.X | (ushort)client.Y << 16);
            if (!PostMessage(canvas, message, new IntPtr(flags), new IntPtr(coordinates)))
                throw new InvalidOperationException("The test packet could not be queued.");
        }
    }

    private static void MouseClick(Point point, uint down, uint up)
    {
        SetCursorPos(point.X, point.Y);
        Pump(30);
        mouse_event(down, 0, 0, 0, UIntPtr.Zero);
        Pump(30);
        mouse_event(up, 0, 0, 0, UIntPtr.Zero);
        Pump(100);
    }

    private static void Drag(Point start, Point end)
    {
        SetCursorPos(start.X, start.Y);
        Pump(40);
        mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
        Pump(35);
        for (var step = 1; step <= 12; step++)
        {
            SetCursorPos(start.X + (end.X - start.X) * step / 12, start.Y + (end.Y - start.Y) * step / 12);
            Pump(16);
        }
        mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
        Pump(110);
    }

    private static void Chord(params byte[] keys)
    {
        foreach (var key in keys) keybd_event(key, 0, 0, UIntPtr.Zero);
        Pump(45);
        for (var index = keys.Length - 1; index >= 0; index--) keybd_event(keys[index], 0, 2, UIntPtr.Zero);
        Pump(90);
    }

    private static void Pump(int milliseconds)
    {
        var clock = Stopwatch.StartNew();
        do
        {
            Application.DoEvents();
            Thread.Sleep(8);
        }
        while (clock.ElapsedMilliseconds < milliseconds);
    }

    private static void Eventually(Func<bool> condition, string message, bool report = true)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.ElapsedMilliseconds > 3500) throw new InvalidOperationException("Failed to " + message);
            Pump(45);
        }
        if (report) Console.WriteLine("PASS " + message);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Failed to verify " + message);
        Console.WriteLine("PASS " + message);
    }
}
