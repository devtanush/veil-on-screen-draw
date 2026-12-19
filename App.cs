using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Veil;

internal sealed class App : Application
{
    private const int ToggleKey = 1;
    private const int EscapeKey = 2;
    private const int UndoKey = 3;
    private const int RedoKey = 4;
    private const int DeleteKey = 5;
    private const uint NoRepeat = 0x4000;
    private const int Margin = 13;

    private readonly Drawing drawing = new();
    private readonly PointerHistory pointerHistory = new();
    private readonly Preferences preferences = Preferences.Load();
    private readonly DispatcherTimer pointerTimer = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(12) };
    private readonly DispatcherTimer displayTimer = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private IReadOnlyList<Native.Display> displays = [];
    private readonly List<Overlay> overlays = new();
    private Ui ui = new();
    private HwndSource messages = null!;
    private Pill pill = null!;
    private Toolbar toolbar = null!;
    private FocusBackdrop? backdrop;
    private SettingsWindow? settings;
    private ContextMenu? openMenu;
    private Overlay? gestureWindow;
    private (Point Position, int Time)? unconfirmedRelease;
    private bool gestureUsesStylus;
    private Native.PixelPoint? dragOffset;
    private Tool tool = Tool.Pen;
    private Tool lastDrawingTool = Tool.Pen;
    private Shape shape = Shape.Line;
    private int arcDegrees = 90;
    private bool active;
    private bool toggleRegistered;

    [STAThread]
    public static void Main()
    {
        // Use Windows Ink packets on Windows 11 instead of the legacy WPF tablet stack.
        AppContext.SetSwitch("Switch.System.Windows.Input.Stylus.EnablePointerSupport", true);
        using var instance = new Mutex(true, @"Local\Veil.ScreenDrawing", out var first);
        if (!first) return;
        new App { ShutdownMode = ShutdownMode.OnExplicitShutdown }.Run();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (!e.Args.Contains("--tahoe-bar", StringComparer.Ordinal))
            OfferWindowsStartup();
        messages = new HwndSource(new HwndSourceParameters(TahoeBarLink.WindowTitle)
        {
            Width = 0, Height = 0, WindowStyle = unchecked((int)0x80000000)
        });
        messages.AddHook(WindowMessage);
        toggleRegistered = Register(ToggleKey, preferences.Shortcut);
        pointerTimer.Tick += (_, _) => TrackPointer();
        displayTimer.Tick += (_, _) => RefreshDisplays();
        displays = Native.Displays();
        MakeControls();
        drawing.SelectionChanged += SelectionChanged;
        PlacePill();
        PublishDrawingMode();
    }

    private void OfferWindowsStartup()
    {
        if (preferences.StartupPromptShown) return;
        var link = WindowsStartup.ShortcutPath;
        var executable = Environment.ProcessPath;
        if (executable is not null && !Path.GetFileName(executable).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase)
            && !File.Exists(link))
        {
            var answer = MessageBox.Show("Start Veil automatically when you sign in to Windows?",
                "Veil", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (answer == MessageBoxResult.Yes && !WindowsStartup.TryCreateShortcut(link, executable))
                MessageBox.Show("Veil couldn't create its Startup shortcut. You can add Veil to your Startup folder manually.",
                    "Veil", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        preferences.StartupPromptShown = true;
        preferences.Save();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        pointerTimer.Stop();
        displayTimer.Stop();
        if (messages is not null)
        {
            TahoeBarLink.Disconnect(messages.Handle);
            UnregisterDrawingKeys();
            Native.UnregisterHotKey(messages.Handle, ToggleKey);
            messages.Dispose();
        }
        base.OnExit(e);
    }

    private void MakeControls()
    {
        pill = new Pill(new Ui(adaptiveGlass: true), PillHint(), Toggle, () => CreateMenu(false));
        toolbar = new Toolbar(new Ui(adaptiveGlass: true), preferences, SelectTool, value => shape = value,
            () => tool, () => shape, () => arcDegrees, value => arcDegrees = value,
            Clear, DeleteSelection, BeginDrag, ToggleBackdrop, () => CreateMenu(true));
        toolbar.SetSelection(tool, drawing.Selection.Count != 0);
    }

    private string PillHint() => toggleRegistered
        ? $"Veil · {preferences.Shortcut}"
        : "Veil · Right-click to set an available shortcut";

    private nint WindowMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == TahoeBarLink.ToggleMessage)
        {
            handled = true;
            Toggle();
            return 0;
        }
        if (message == Native.HotkeyMessage)
        {
            handled = true;
            switch (wParam.ToInt32())
            {
                case ToggleKey: Toggle(); break;
                case EscapeKey when active && tool != Tool.Cursor: HandleEscape(); break;
                case UndoKey when active && tool != Tool.Cursor: Undo(); break;
                case RedoKey when active && tool != Tool.Cursor: Redo(); break;
                case DeleteKey when active && tool == Tool.Lasso: DeleteSelection(); break;
            }
        }
        if (message is Native.DisplayChanged or Native.SettingChanged or Native.DpiChanged)
        {
            displayTimer.Stop();
            displayTimer.Start();
        }
        return 0;
    }

    private bool Register(int id, Shortcut shortcut) =>
        Native.RegisterHotKey(messages.Handle, id, shortcut.Modifiers | NoRepeat, shortcut.VirtualKey);

    private void Toggle()
    {
        if (settings is not null || displays.Count == 0) return;
        if (active)
        {
            Disable();
            return;
        }
        openMenu?.SetCurrentValue(ContextMenu.IsOpenProperty, false);
        active = true;
        PublishDrawingMode();
        pill.Hide();
        tool = lastDrawingTool;
        toolbar.SetSelection(tool);
        RegisterDrawingKeys();
        ShowOverlays();
        PlaceToolbar();
        toolbar.FadeIn();
    }

    private void Disable()
    {
        FinishGesture();
        drawing.ClearSelection();
        FinishDrag();
        active = false;
        CloseBackdrop();
        UnregisterDrawingKeys();
        toolbar.CloseOptions();
        openMenu?.SetCurrentValue(ContextMenu.IsOpenProperty, false);
        toolbar.Hide();
        CloseOverlays();
        PlacePill();
        PublishDrawingMode();
    }

    private void RegisterDrawingKeys()
    {
        Register(EscapeKey, new Shortcut(0, 0x1B));
        Register(UndoKey, new Shortcut(2, 0x5A));
        Register(RedoKey, new Shortcut(6, 0x5A));
    }

    private void UnregisterDrawingKeys()
    {
        Native.UnregisterHotKey(messages.Handle, EscapeKey);
        Native.UnregisterHotKey(messages.Handle, UndoKey);
        Native.UnregisterHotKey(messages.Handle, RedoKey);
        Native.UnregisterHotKey(messages.Handle, DeleteKey);
    }

    private void SelectionChanged(IReadOnlyList<Stroke> selected)
    {
        if (selected.Count == 0) Native.UnregisterHotKey(messages.Handle, DeleteKey);
        else Register(DeleteKey, new Shortcut(0, 0x2E));
        toolbar.SetSelection(tool, selected.Count != 0);
    }

    private void HandleEscape()
    {
        if (tool == Tool.Lasso && (drawing.IsDrawing || drawing.Selection.Count != 0))
        {
            FinishGesture();
            drawing.ClearSelection();
        }
        else Disable();
    }

    private void ShowOverlays()
    {
        if (overlays.Count == 0)
        {
            foreach (var display in displays)
                overlays.Add(new Overlay(TahoeBarLink.DrawingArea(display), drawing,
                    BeginGesture, MoveGesture, EndGesture, UpdateTabletGesture));
        }
        foreach (var overlay in overlays) overlay.Reveal(tool);
    }

    private void CloseOverlays()
    {
        // The drawing and its undo history outlive the full-size rendering windows.
        foreach (var overlay in overlays) overlay.Close();
        overlays.Clear();
    }

    private void RefreshDisplays()
    {
        displayTimer.Stop();
        var next = Native.Displays();
        if (next.Count == 0) return;
        var theme = new Ui();
        var changeTheme = theme.Dark != ui.Dark || theme.Acrylic != ui.Acrylic || theme.HighContrast != ui.HighContrast;
        if (!changeTheme && next.SequenceEqual(displays)) return;
        FinishGesture();
        FinishDrag();
        var restoreBackdrop = backdrop is not null;
        CloseBackdrop();
        displays = next;
        CloseOverlays();
        if (changeTheme)
        {
            ui = theme;
            openMenu?.SetCurrentValue(ContextMenu.IsOpenProperty, false);
            toolbar.CloseOptions();
            toolbar.Close();
            pill.Close();
            MakeControls();
        }
        if (active)
        {
            ShowOverlays();
            PlaceToolbar();
            if (restoreBackdrop) ToggleBackdrop();
        }
        else if (settings is null) PlacePill();
    }

    private void PlacePill()
    {
        if (displays.Count == 0) return;
        var display = displays.FirstOrDefault(item => item.Primary) ?? displays[0];
        var top = preferences.Corner is Corner.TopLeft or Corner.TopRight;
        var left = preferences.Corner is Corner.TopLeft or Corner.BottomLeft;
        var rect = display.Work;
        var width = Pixels(Pill.PillWidth, display.ScaleX);
        var height = Pixels(Pill.PillHeight, display.ScaleY);
        var x = left ? rect.Left + Pixels(Margin, display.ScaleX) : rect.Right - width - Pixels(Margin, display.ScaleX);
        var y = top ? rect.Top + Pixels(Margin, display.ScaleY) : rect.Bottom - height - Pixels(Margin, display.ScaleY);
        Native.Place(pill, x, y, width, height);
        if (!pill.IsVisible)
        {
            pill.PrepareBackdrop();
            pill.Show();
        }
        Native.Place(pill, x, y, width, height, raise: true);
    }

    private void PlaceToolbar()
    {
        var origin = preferences.ToolbarX is int x && preferences.ToolbarY is int y
            ? new Native.PixelPoint(x, y)
            : Native.Bounds(pill).Origin;
        var display = Native.Nearest(displays, origin);
        if (preferences.ToolbarX is null || preferences.ToolbarY is null)
        {
            if (preferences.Corner is Corner.TopRight or Corner.BottomRight)
                origin.X += Pixels(Pill.PillWidth - toolbar.WindowWidth, display.ScaleX);
            if (preferences.Corner is Corner.BottomLeft or Corner.BottomRight)
                origin.Y += Pixels(Pill.PillHeight - toolbar.WindowHeight, display.ScaleY);
        }
        MoveToolbar(origin, display);
        if (!toolbar.IsVisible)
        {
            toolbar.PrepareBackdrop(display);
            toolbar.Show();
        }
        MoveToolbar(origin, display);
        RaiseToolbar();
        PublishDrawingMode();
    }

    private void ToggleBackdrop()
    {
        if (!active) return;
        if (backdrop is not null)
        {
            CloseBackdrop();
            return;
        }
        var bounds = Native.Bounds(toolbar);
        var center = new Native.PixelPoint(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
        backdrop = new FocusBackdrop(ui, TahoeBarLink.DrawingArea(Native.Nearest(displays, center)));
        backdrop.Reveal();
        RaiseToolbar();
        toolbar.SetBackdropVisible(true);
        PublishDrawingMode();
    }

    private void CloseBackdrop()
    {
        if (backdrop is null) return;
        backdrop.Close();
        backdrop = null;
        toolbar.SetBackdropVisible(false);
    }

    private void RaiseToolbar() =>
        Native.KeepAbove(toolbar, backdrop is null ? overlays : [backdrop, .. overlays]);

    private void PublishDrawingMode() => TahoeBarLink.Publish(messages.Handle, active);

    private void MoveToolbar(Native.PixelPoint origin, Native.Display display)
    {
        var width = Pixels(toolbar.WindowWidth, display.ScaleX);
        var height = Pixels(toolbar.WindowHeight, display.ScaleY);
        var work = display.Work;
        var x = Math.Clamp(origin.X, work.Left, Math.Max(work.Left, work.Right - width));
        var y = Math.Clamp(origin.Y, work.Top, Math.Max(work.Top, work.Bottom - height));
        Native.Place(toolbar, x, y, width, height, raise: true);
    }

    private static int Pixels(double value, double scale) => (int)Math.Round(value * scale);

    private void SelectTool(Tool next)
    {
        FinishGesture();
        if (tool != next)
        {
            drawing.ClearSelection();
            if (next == Tool.Cursor) UnregisterDrawingKeys();
            else if (tool == Tool.Cursor) RegisterDrawingKeys();
        }
        tool = next;
        if (next != Tool.Cursor) lastDrawingTool = next;
        toolbar.SetSelection(next, drawing.Selection.Count != 0);
        foreach (var overlay in overlays) overlay.SetTool(next);
        RaiseToolbar();
    }

    private bool BeginGesture(Overlay overlay, Point point, int timestamp, bool usesStylus)
    {
        if (!active || tool == Tool.Cursor || dragOffset is not null) return false;
        var dismiss = openMenu?.IsOpen == true;
        openMenu?.SetCurrentValue(ContextMenu.IsOpenProperty, false);
        if (dismiss) return false;
        toolbar.CloseOptions();
        FinishGesture();
        gestureWindow = overlay;
        gestureUsesStylus = usesStylus;
        pointerHistory.Start(point, timestamp);
        drawing.Begin(point, tool, shape, Ui.Inks[preferences.PenColor].Color,
            preferences.PenWidth, System.Windows.Media.VisualTreeHelper.GetDpi(overlay).DpiScaleX, arcDegrees);
        if (!usesStylus)
        {
            overlay.CaptureMouse();
            pointerTimer.Start();
        }
        return true;
    }

    private void UpdateTabletGesture(Overlay overlay, ReadOnlySpan<Point> history, Point tip, bool complete)
    {
        if (!gestureUsesStylus || gestureWindow != overlay || !drawing.IsDrawing) return;
        if (tool is Tool.Pen or Tool.Lasso) MoveInk(history, tip, complete);
        else
        {
            foreach (var sample in history) drawing.Move(sample);
            drawing.Move(tip, complete);
        }
        if (complete) FinishGesture(completeLasso: true);
    }

    private void MoveGesture(Point point, int timestamp)
    {
        if (!drawing.IsDrawing) return;
        if (tool is Tool.Pen or Tool.Lasso)
        {
            if (!gestureUsesStylus && pointerHistory.IsCurrent(timestamp))
                MoveInk(pointerHistory.Read(point, timestamp), point, final: false);
            else if (gestureUsesStylus) drawing.Move(point);
        }
        else drawing.Move(point);
    }

    private void EndGesture(Point point, int timestamp)
    {
        if (!drawing.IsDrawing) return;
        if (tool is Tool.Pen or Tool.Lasso)
        {
            if (!gestureUsesStylus && pointerHistory.IsCurrent(timestamp))
                MoveInk(pointerHistory.Read(point, timestamp), point, final: true);
            else drawing.Move(point, final: true);
        }
        else drawing.Move(point, final: true);
        FinishGesture(completeLasso: true);
    }

    private void MoveInk(ReadOnlySpan<Point> history, Point tip, bool final)
    {
        if (tool == Tool.Lasso) drawing.MoveLasso(history, tip, final);
        else drawing.MovePen(history, tip, final);
    }

    private void FinishGesture(bool completeLasso = false)
    {
        drawing.Finish(completeLasso);
        var overlay = gestureWindow;
        gestureWindow = null;
        unconfirmedRelease = null;
        gestureUsesStylus = false;
        overlay?.ReleaseTablet();
        if (overlay?.IsMouseCaptured == true) overlay.ReleaseMouseCapture();
        if (overlay is not null && toolbar.IsVisible) RaiseToolbar();
        if (dragOffset is null) pointerTimer.Stop();
    }

    private void BeginDrag()
    {
        var origin = Native.Bounds(toolbar).Origin;
        var cursor = Native.CursorPosition();
        dragOffset = new Native.PixelPoint(cursor.X - origin.X, cursor.Y - origin.Y);
        pointerTimer.Start();
    }

    private void FinishDrag()
    {
        if (dragOffset is null) return;
        dragOffset = null;
        if (!drawing.IsDrawing) pointerTimer.Stop();
        var bounds = Native.Bounds(toolbar);
        RaiseToolbar();
        preferences.ToolbarX = bounds.Left;
        preferences.ToolbarY = bounds.Top;
        preferences.Save();
    }

    private void TrackPointer()
    {
        var cursor = Native.CursorPosition();
        if (dragOffset is { } offset)
        {
            MoveToolbar(new Native.PixelPoint(cursor.X - offset.X, cursor.Y - offset.Y), Native.Nearest(displays, cursor));
            if (!Native.LeftButtonDown) FinishDrag();
            return;
        }
        if (gestureWindow is null || gestureUsesStylus) return;
        var now = Environment.TickCount;
        if (!Native.LeftButtonDown)
        {
            // Let the queued button-up packet supply the actual endpoint before polling takes over.
            unconfirmedRelease ??= (cursor.ToPoint(), now);
            var release = unconfirmedRelease.Value;
            if (unchecked(now - release.Time) >= 36)
                EndGesture(release.Position, release.Time);
            return;
        }
        unconfirmedRelease = null;
        var bounds = Native.Bounds(gestureWindow);
        // Win32 can restrict a non-foreground window's capture to its own bounds.
        if (!gestureWindow.IsMouseCaptured || cursor.X < bounds.Left || cursor.X >= bounds.Right
            || cursor.Y < bounds.Top || cursor.Y >= bounds.Bottom)
            MoveGesture(cursor.ToPoint(), now);
    }

    private void Clear()
    {
        FinishGesture();
        drawing.Clear();
    }

    private void DeleteSelection()
    {
        FinishGesture();
        drawing.DeleteSelection();
    }

    private void Undo()
    {
        FinishGesture();
        drawing.Undo();
    }

    private void Redo()
    {
        FinishGesture();
        drawing.Redo();
    }

    private ContextMenu CreateMenu(bool drawingMode)
    {
        var menu = Floating.Menu(new Ui(adaptiveGlass: true));
        openMenu = menu;
        menu.Closed += (_, _) =>
        {
            if (ReferenceEquals(openMenu, menu)) openMenu = null;
        };
        if (drawingMode)
        {
            Floating.Item(menu, "Undo", Undo, tool == Tool.Cursor ? null : "Ctrl+Z", drawing.CanUndo);
            Floating.Item(menu, "Redo", Redo, tool == Tool.Cursor ? null : "Ctrl+Shift+Z", drawing.CanRedo);
            menu.Items.Add(new Separator());
        }
        Floating.Item(menu, "Settings", OpenSettings);
        if (drawingMode) Floating.Item(menu, "Exit drawing mode", Disable, tool == Tool.Cursor ? null : "Esc");
        Floating.Item(menu, "Quit Veil", () => Shutdown());
        return menu;
    }

    private void OpenSettings()
    {
        if (settings is not null) return;
        if (active) Disable();
        Native.UnregisterHotKey(messages.Handle, ToggleKey);
        toggleRegistered = false;
        settings = new SettingsWindow(ui, preferences, SaveSettings);
        settings.Closed += (_, _) =>
        {
            settings = null;
            if (!toggleRegistered) toggleRegistered = Register(ToggleKey, preferences.Shortcut);
            pill.SetHint(PillHint());
            PlacePill();
        };
        settings.Show();
    }

    private string? SaveSettings(Shortcut shortcut, Corner corner)
    {
        if (!Register(ToggleKey, shortcut)) return "Windows or another app already uses this shortcut. Choose another.";
        var oldShortcut = preferences.Shortcut;
        var oldCorner = preferences.Corner;
        preferences.Shortcut = shortcut;
        preferences.Corner = corner;
        if (preferences.Save())
        {
            toggleRegistered = true;
            return null;
        }
        Native.UnregisterHotKey(messages.Handle, ToggleKey);
        preferences.Shortcut = oldShortcut;
        preferences.Corner = oldCorner;
        return "Veil couldn't save your settings. Check access to the Veil folder in LocalAppData.";
    }
}
