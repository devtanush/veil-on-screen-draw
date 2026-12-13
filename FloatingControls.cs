using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Veil;

internal static class Floating
{
    public static void Configure(Window window, string title, double width, double height, bool layered)
    {
        window.Title = title;
        window.WindowStyle = WindowStyle.None;
        window.ResizeMode = ResizeMode.NoResize;
        window.AllowsTransparency = layered;
        window.Background = Brushes.Transparent;
        window.ShowInTaskbar = false;
        window.ShowActivated = false;
        window.Topmost = true;
        window.Width = width;
        window.Height = height;
        window.UseLayoutRounding = true;
        window.FontFamily = new FontFamily("Segoe UI Variable, Segoe UI");
        window.SourceInitialized += (_, _) => Native.KeepFocus(window);
    }

    public static MenuItem Item(ContextMenu menu, string label, Action action, string? shortcut = null, bool enabled = true)
    {
        var item = new MenuItem { Header = label, InputGestureText = shortcut ?? "", IsEnabled = enabled };
        item.Click += (_, _) => action();
        menu.Items.Add(item);
        return item;
    }

    public static ContextMenu Menu(Ui ui)
    {
        var surface = ui.HighContrast ? SystemColors.MenuBrush : Ui.Brush(0xFF272A33);
        var text = ui.HighContrast ? SystemColors.MenuTextBrush : Ui.Brush(0xFFF0F2F6);
        var muted = ui.HighContrast ? text : Ui.Brush(0xFFADB3BF);
        var outline = ui.HighContrast ? text : Ui.Brush(0xFF484C57);
        var hover = ui.HighContrast ? SystemColors.HighlightBrush : Ui.Brush(0xFF3B3F4A);
        var frame = new FrameworkElementFactory(typeof(Border));
        frame.SetValue(Border.BackgroundProperty, surface);
        frame.SetValue(Border.BorderBrushProperty, outline);
        frame.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
        frame.SetValue(Border.PaddingProperty, new Thickness(4));
        frame.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));

        var row = new FrameworkElementFactory(typeof(Border));
        row.Name = "MenuRow";
        row.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        row.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
        row.SetValue(Border.PaddingProperty, new Thickness(9, 6, 9, 6));
        var columns = new FrameworkElementFactory(typeof(DockPanel));
        var hint = new FrameworkElementFactory(typeof(TextBlock));
        hint.Name = "Shortcut";
        hint.SetValue(DockPanel.DockProperty, Dock.Right);
        hint.SetValue(TextBlock.TextProperty, new TemplateBindingExtension(MenuItem.InputGestureTextProperty));
        hint.SetValue(TextBlock.ForegroundProperty, muted);
        hint.SetValue(FrameworkElement.MarginProperty, new Thickness(16, 0, 0, 0));
        var label = new FrameworkElementFactory(typeof(ContentPresenter));
        label.SetValue(ContentPresenter.ContentSourceProperty, nameof(MenuItem.Header));
        label.SetValue(ContentPresenter.RecognizesAccessKeyProperty, true);
        columns.AppendChild(hint);
        columns.AppendChild(label);
        row.AppendChild(columns);

        var itemTemplate = new ControlTemplate(typeof(MenuItem)) { VisualTree = row };
        var highlight = new Trigger { Property = MenuItem.IsHighlightedProperty, Value = true };
        highlight.Setters.Add(new Setter(Border.BackgroundProperty, hover, "MenuRow"));
        if (ui.HighContrast)
        {
            highlight.Setters.Add(new Setter(Control.ForegroundProperty, SystemColors.HighlightTextBrush));
            highlight.Setters.Add(new Setter(TextBlock.ForegroundProperty, SystemColors.HighlightTextBrush, "Shortcut"));
        }
        itemTemplate.Triggers.Add(highlight);
        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45, "MenuRow"));
        itemTemplate.Triggers.Add(disabled);
        var itemStyle = new Style(typeof(MenuItem));
        itemStyle.Setters.Add(new Setter(Control.TemplateProperty, itemTemplate));
        itemStyle.Setters.Add(new Setter(Control.ForegroundProperty, text));

        var divider = new FrameworkElementFactory(typeof(Border));
        divider.SetValue(Border.BackgroundProperty, outline);
        divider.SetValue(FrameworkElement.HeightProperty, 1.0);
        divider.SetValue(FrameworkElement.MarginProperty, new Thickness(6, 3, 6, 3));
        var separatorStyle = new Style(typeof(Separator));
        separatorStyle.Setters.Add(new Setter(Control.TemplateProperty,
            new ControlTemplate(typeof(Separator)) { VisualTree = divider }));

        var menu = new ContextMenu
        {
            Template = new ControlTemplate(typeof(ContextMenu)) { VisualTree = frame },
            FontFamily = new FontFamily("Segoe UI Variable, Segoe UI"),
            FontSize = 12,
            MinWidth = 152
        };
        menu.Resources[typeof(MenuItem)] = itemStyle;
        menu.Resources[typeof(Separator)] = separatorStyle;
        return menu;
    }

    public static void OpenMenu(FrameworkElement target, ContextMenu menu)
    {
        menu.PlacementTarget = target;
        menu.Placement = PlacementMode.MousePoint;
        menu.IsOpen = true;
    }
}

internal sealed class Pill : Window
{
    public const double PillWidth = 48;
    public const double PillHeight = 14;
    private readonly Border body;
    private bool pressed;

    public Pill(Ui ui, string hint, Action activate, Func<ContextMenu> menu)
    {
        Floating.Configure(this, "Veil · Handle", PillWidth, PillHeight, layered: true);
        body = new Border
        {
            Background = ui.Pill,
            BorderBrush = ui.Outline,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7),
            Cursor = Cursors.Hand,
            Child = new Border
            {
                Width = 16,
                Height = 2,
                CornerRadius = new CornerRadius(1),
                Background = ui.PillMark,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        Content = body;
        ToolTip = hint;
        ToolTipService.SetInitialShowDelay(this, 650);
        AutomationProperties.SetName(body, "Enter drawing mode");
        body.MouseEnter += (_, _) => body.Background = ui.PillHover;
        body.MouseLeave += (_, _) =>
        {
            body.Background = ui.Pill;
            pressed = false;
        };
        body.MouseLeftButtonDown += (_, _) => pressed = true;
        body.MouseLeftButtonUp += (_, _) =>
        {
            if (!pressed) return;
            pressed = false;
            activate();
        };
        body.MouseRightButtonUp += (_, e) =>
        {
            Floating.OpenMenu(body, menu());
            e.Handled = true;
        };
    }

    public void SetHint(string hint) => ToolTip = hint;
}

internal sealed class Toolbar : Window
{
    private const int BarWidth = 283;
    private const int BarHeight = 43;
    private readonly Ui ui;
    private readonly Preferences preferences;
    private readonly Button pen;
    private readonly Button eraser;
    private readonly Button lasso;
    private readonly Button shapes;
    private readonly Button cursor;
    private readonly Button eraseAll;
    private readonly Button backdrop;
    private readonly Border body;
    private readonly Border panel;
    private readonly StackPanel options;
    private readonly Popup popup;
    private readonly bool native;
    private bool toolbarAcrylic;

    public Toolbar(Ui ui, Preferences preferences, Action<Tool> select, Action<Shape> selectShape,
        Func<Tool> getTool, Func<Shape> getShape, Func<int> getArcDegrees, Action<int> setArcDegrees,
        Action clear, Action deleteSelection, Action beginDrag, Action toggleBackdrop, Func<ContextMenu> menu)
    {
        this.ui = ui;
        this.preferences = preferences;
        native = ui.Acrylic;
        Floating.Configure(this, "Veil · Tools", WindowWidth, WindowHeight, layered: !native);
        if (native)
        {
            WindowChrome.SetWindowChrome(this, new WindowChrome
            {
                CaptionHeight = 0, ResizeBorderThickness = new Thickness(0),
                GlassFrameThickness = new Thickness(-1), CornerRadius = new CornerRadius(0)
            });
            SourceInitialized += (_, _) =>
            {
                var handle = new WindowInteropHelper(this).Handle;
                if (HwndSource.FromHwnd(handle)?.CompositionTarget is { } target)
                    target.BackgroundColor = Colors.Transparent;
                toolbarAcrylic = Native.ApplyAcrylic(handle, ui.Dark);
                body!.Background = toolbarAcrylic ? Brushes.Transparent : ui.FrostFallback;
            };
        }

        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 0, 4, 0),
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        var grip = ui.IconButton("Drag to move · Right-click for settings", Icons.Grip, 21);
        grip.Cursor = Cursors.SizeAll;
        grip.PreviewMouseLeftButtonDown += (_, e) =>
        {
            CloseOptions();
            beginDrag();
            e.Handled = true;
        };
        grip.MouseRightButtonUp += (_, e) =>
        {
            CloseOptions();
            Floating.OpenMenu(grip, menu());
            e.Handled = true;
        };
        row.Children.Add(grip);
        row.Children.Add(new Border { Background = ui.Outline, Width = 1, Height = 16,
            Margin = new Thickness(1, 0, 3, 0), VerticalAlignment = VerticalAlignment.Center });
        pen = ui.IconButton("Pen · Click again for color and width", Icons.Pen);
        eraser = ui.IconButton("Eraser", Icons.Eraser);
        lasso = ui.IconButton("Lasso", Icons.Lasso);
        lasso.ToolTip = "Lasso · Loop around ink, then press Delete";
        shapes = ui.IconButton("Shapes", Icons.Shapes);
        cursor = ui.IconButton("Cursor", Icons.Cursor);
        cursor.ToolTip = "Cursor · Use apps with ink visible";
        eraseAll = ui.IconButton("Erase all · Ctrl+Z to undo", Icons.Clear);
        backdrop = ui.IconButton("Frosted backdrop", Icons.Backdrop);
        foreach (var button in new[] { cursor, pen, eraser, lasso, shapes, eraseAll, backdrop })
        {
            button.Margin = new Thickness(0.5, 0, 0.5, 0);
            row.Children.Add(button);
        }

        body = new Border
        {
            Background = ui.FrostFallback,
            BorderBrush = ui.GlassEdge,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(native ? 8 : 17),
            Margin = native ? new Thickness(0) : new Thickness(6, 4, 6, 8),
            Child = row
        };
        if (!native)
            body.Effect = new DropShadowEffect { BlurRadius = 11, Opacity = 0.27, ShadowDepth = 2, Direction = 270 };
        Content = body;
        var toolbarFrost = new FrostedBackdrop(body, ui);
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible)
            {
                if (!toolbarAcrylic) toolbarFrost.Stop();
                return;
            }
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                if (IsVisible && !toolbarAcrylic) toolbarFrost.Start();
            }));
        };
        Closed += (_, _) => toolbarFrost.Stop();

        options = new StackPanel();
        panel = new Border
        {
            Background = ui.FrostFallback,
            BorderThickness = new Thickness(1),
            BorderBrush = ui.GlassEdge,
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(5),
            Child = options
        };
        popup = new Popup
        {
            AllowsTransparency = !native,
            Child = panel,
            StaysOpen = false,
            VerticalOffset = -4,
            Placement = PlacementMode.Top,
            PopupAnimation = !native && SystemParameters.ClientAreaAnimation ? PopupAnimation.Fade : PopupAnimation.None
        };
        var panelFrost = new FrostedBackdrop(panel, ui);
        popup.Opened += (_, _) =>
        {
            if (native && PresentationSource.FromVisual(panel) is HwndSource source
                && Native.ApplyAcrylic(source.Handle, ui.Dark))
            {
                if (source.CompositionTarget is { } target) target.BackgroundColor = Colors.Transparent;
                panel.Background = Brushes.Transparent;
            }
            else panelFrost.Start();
        };
        popup.Closed += (_, _) => panelFrost.Stop();
        pen.Click += (_, _) =>
        {
            if (getTool() != Tool.Pen)
            {
                CloseOptions();
                select(Tool.Pen);
            }
            else ToggleOptions(pen, BuildPenOptions);
        };
        eraser.Click += (_, _) =>
        {
            CloseOptions();
            select(Tool.Eraser);
        };
        lasso.Click += (_, _) =>
        {
            CloseOptions();
            select(Tool.Lasso);
        };
        var palette = new ShapePalette(ui);
        shapes.Click += (_, _) =>
        {
            select(Tool.Shapes);
            ToggleOptions(shapes, () => options.Children.Add(palette.Build(getShape(), getArcDegrees(), value =>
            {
                selectShape(value);
                CloseOptions();
            }, setArcDegrees)));
        };
        cursor.Click += (_, _) =>
        {
            CloseOptions();
            select(Tool.Cursor);
        };
        eraseAll.Click += (_, _) =>
        {
            CloseOptions();
            if (getTool() == Tool.Lasso) deleteSelection();
            else clear();
        };
        backdrop.Click += (_, _) =>
        {
            CloseOptions();
            toggleBackdrop();
        };
        SetSelection(getTool());
        SetBackdropVisible(false);
    }

    public double WindowWidth => BarWidth + (native ? 0 : 12);
    public double WindowHeight => BarHeight + (native ? 0 : 12);
    public void CloseOptions() => popup.IsOpen = false;

    public void SetBackdropVisible(bool visible)
    {
        backdrop.Background = visible ? ui.Selected : Brushes.Transparent;
        backdrop.ToolTip = visible ? "Hide frosted backdrop" : "Show frosted backdrop";
        AutomationProperties.SetItemStatus(backdrop, visible ? "On" : "Off");
    }

    public void SetSelection(Tool tool, bool hasSelection = false)
    {
        pen.Background = tool == Tool.Pen ? ui.Selected : Brushes.Transparent;
        eraser.Background = tool == Tool.Eraser ? ui.Selected : Brushes.Transparent;
        lasso.Background = tool == Tool.Lasso ? ui.Selected : Brushes.Transparent;
        shapes.Background = tool == Tool.Shapes ? ui.Selected : Brushes.Transparent;
        cursor.Background = tool == Tool.Cursor ? ui.Selected : Brushes.Transparent;
        AutomationProperties.SetItemStatus(pen, tool == Tool.Pen ? "Selected" : "");
        AutomationProperties.SetItemStatus(eraser, tool == Tool.Eraser ? "Selected" : "");
        AutomationProperties.SetItemStatus(lasso, tool == Tool.Lasso ? "Selected" : "");
        AutomationProperties.SetItemStatus(shapes, tool == Tool.Shapes ? "Selected" : "");
        AutomationProperties.SetItemStatus(cursor, tool == Tool.Cursor ? "Selected" : "");
        eraseAll.IsEnabled = tool != Tool.Lasso || hasSelection;
        eraseAll.Opacity = eraseAll.IsEnabled ? 1 : 0.4;
        AutomationProperties.SetName(eraseAll, tool == Tool.Lasso ? "Delete selection" : "Erase all · Ctrl+Z to undo");
        eraseAll.ToolTip = tool switch
        {
            Tool.Lasso => "Delete selection · Delete",
            Tool.Cursor => "Erase all · Undo from the grip menu",
            _ => "Erase all · Ctrl+Z to undo"
        };
    }

    public void FadeIn()
    {
        if (SystemParameters.ClientAreaAnimation)
            body.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            });
    }

    private void ToggleOptions(Button anchor, Action build)
    {
        var close = popup.IsOpen && ReferenceEquals(popup.PlacementTarget, anchor);
        CloseOptions();
        if (close) return;
        options.Children.Clear();
        build();
        popup.PlacementTarget = anchor;
        popup.IsOpen = true;
    }

    private void BuildPenOptions()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var swatches = new List<Button>();
        for (var index = 0; index < Ui.Inks.Length; index++)
        {
            var (name, color) = Ui.Inks[index];
            var button = ui.CreateButton(name, 25, 27);
            button.Content = new Border
            {
                Width = 12, Height = 12, Background = new SolidColorBrush(color), CornerRadius = new CornerRadius(6),
                BorderBrush = ui.Outline, BorderThickness = new Thickness(1)
            };
            var selected = index;
            button.Click += (_, _) =>
            {
                preferences.PenColor = selected;
                preferences.Save();
                MarkSwatches();
            };
            swatches.Add(button);
            row.Children.Add(button);
        }
        MarkSwatches();
        options.Children.Add(row);

        var widthRow = new DockPanel { Margin = new Thickness(5, 3, 4, 1), LastChildFill = true };
        var widthValue = new TextBlock { Foreground = ui.Muted, FontSize = 10, Width = 21,
            VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right };
        DockPanel.SetDock(widthValue, Dock.Right);
        widthRow.Children.Add(widthValue);
        var slider = new Slider { Minimum = 1, Maximum = 12, TickFrequency = 1, IsSnapToTickEnabled = true,
            Value = preferences.PenWidth, Focusable = false, IsMoveToPointEnabled = true };
        AutomationProperties.SetName(slider, "Stroke width");
        slider.ToolTip = "Stroke width";
        widthValue.Text = preferences.PenWidth + " px";
        slider.ValueChanged += (_, _) =>
        {
            preferences.PenWidth = (int)slider.Value;
            widthValue.Text = preferences.PenWidth + " px";
        };
        popup.Closed -= SavePenWidth;
        popup.Closed += SavePenWidth;
        widthRow.Children.Add(slider);
        options.Children.Add(widthRow);

        void MarkSwatches()
        {
            for (var index = 0; index < swatches.Count; index++)
                swatches[index].Background = index == preferences.PenColor ? ui.Selected : Brushes.Transparent;
        }
    }

    private void SavePenWidth(object? sender, EventArgs e)
    {
        popup.Closed -= SavePenWidth;
        preferences.Save();
    }
}
