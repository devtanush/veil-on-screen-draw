using Microsoft.Win32;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Veil;

internal sealed class Ui
{
    internal static readonly (string Name, Color Color)[] Inks =
    [
        ("Coral", Color.FromRgb(255, 106, 99)),
        ("Amber", Color.FromRgb(255, 198, 91)),
        ("Mint", Color.FromRgb(89, 216, 168)),
        ("Sky", Color.FromRgb(98, 169, 255)),
        ("Lilac", Color.FromRgb(190, 157, 255)),
        ("White", Color.FromRgb(250, 250, 252)),
        ("Graphite", Color.FromRgb(31, 33, 43))
    ];

    public bool Dark { get; }
    public bool Acrylic { get; }
    public bool HighContrast { get; } = SystemParameters.HighContrast;
    public Brush Text { get; }
    public Brush Muted { get; }
    public Brush Surface { get; }
    public Brush FrostFallback { get; }
    public Brush FrostTint { get; }
    public Brush GlassEdge { get; }
    public Brush Outline { get; }
    public Brush Hover { get; }
    public Brush Selected { get; }
    public Brush Pill { get; }
    public Brush PillHover { get; }
    public Brush PillMark { get; }

    public Ui()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            Dark = key?.GetValue("AppsUseLightTheme") is 0;
            Acrylic = key?.GetValue("EnableTransparency") is not 0
                && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621) && !HighContrast;
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or System.Security.SecurityException)
        {
            Acrylic = false;
        }

        Text = HighContrast ? SystemColors.WindowTextBrush : Tint(0xFFF2F3F6, 0xFF2A2D34);
        Muted = HighContrast ? Text : Tint(0xFFB4B8C1, 0xFF565D69);
        Surface = HighContrast ? SystemColors.WindowBrush : Tint(0xF623252D, 0xF5F8FAFD);
        Outline = HighContrast ? Text : Tint(0x38FFFFFF, 0x2A303845);
        FrostFallback = HighContrast ? Surface : Dark
            ? GlassGradient(0xFF3B3E47, 0xFF2F323C, 0xFF272A33)
            : GlassGradient(0xFFFBFCFF, 0xFFF1F4FA, 0xFFEBEFF7);
        FrostTint = Dark
            ? GlassGradient(0xB83A3D48, 0xA8242832, 0xB32A2D37)
            : GlassGradient(0xBDFFFFFF, 0xA8F3F6FF, 0xB5ECF1FC);
        GlassEdge = HighContrast ? Text : Dark
            ? GlassGradient(0x78FFFFFF, 0x24FFFFFF, 0x40C7D3E8)
            : GlassGradient(0xEFFFFFFF, 0x3B606E86, 0x669FACCA);
        Hover = HighContrast ? SystemColors.HighlightBrush : Tint(0x20FFFFFF, 0x100D1727);
        Selected = HighContrast ? SystemColors.HighlightBrush : Tint(0x37FFFFFF, 0x1C0D1727);
        Pill = HighContrast ? Surface : Tint(0x48333640, 0x48F7F9FF);
        PillHover = HighContrast ? Hover : Tint(0xDA363943, 0xDEF7F9FF);
        PillMark = HighContrast ? Text : Tint(0xA3F0F2FA, 0xA3404653);
    }

    public Brush Tint(uint dark, uint light) => Brush(Dark ? dark : light);

    public static SolidColorBrush Brush(uint argb)
    {
        var brush = new SolidColorBrush(Argb(argb));
        brush.Freeze();
        return brush;
    }

    private static LinearGradientBrush GlassGradient(uint top, uint center, uint bottom)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0.15, 0), EndPoint = new Point(0.7, 1),
            GradientStops = [new GradientStop(Argb(top), 0), new GradientStop(Argb(center), 0.48),
                new GradientStop(Argb(bottom), 1)]
        };
        brush.Freeze();
        return brush;
    }

    private static Color Argb(uint color) =>
        Color.FromArgb((byte)(color >> 24), (byte)(color >> 16), (byte)(color >> 8), (byte)color);

    public Button IconButton(string label, Geometry icon, double width = 34, double height = 31)
    {
        var button = CreateButton(label, width, height);
        button.Content = new Viewbox
        {
            Width = 17,
            Height = 17,
            Child = new Path
            {
                Width = 24,
                Height = 24,
                Data = icon,
                Stroke = Text,
                StrokeThickness = 1.65,
                StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round
            }
        };
        return button;
    }

    public Button CreateButton(string label, double width, double height, bool keyboard = false)
    {
        var button = new Button
        {
            Width = width,
            Height = height,
            Focusable = keyboard,
            ClickMode = keyboard ? ClickMode.Release : ClickMode.Press,
            Foreground = Text,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            Template = ButtonTemplate(),
            ToolTip = label
        };
        ToolTipService.SetInitialShowDelay(button, 600);
        AutomationProperties.SetName(button, label);
        return button;
    }

    private ControlTemplate ButtonTemplate()
    {
        var frame = new FrameworkElementFactory(typeof(Border));
        frame.Name = "Frame";
        frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        frame.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        frame.AppendChild(content);
        var template = new ControlTemplate(typeof(Button)) { VisualTree = frame };
        foreach (var (property, brush) in new[]
        {
            (UIElement.IsMouseOverProperty, Hover),
            (UIElement.IsKeyboardFocusedProperty, Hover),
            (Button.IsPressedProperty, Selected)
        })
        {
            var trigger = new Trigger { Property = property, Value = true };
            trigger.Setters.Add(new Setter(Border.BackgroundProperty, brush, "Frame"));
            template.Triggers.Add(trigger);
        }
        return template;
    }
}

internal static class Icons
{
    public static readonly Geometry Cursor = Parse("M5 3L19 13.5L12.5 14L10 20.5L5 3Z");
    public static readonly Geometry Pen = Parse("M4 20L4.7 15.8 15.7 4.8Q17.3 3.2 18.9 4.8L19.2 5.1Q20.8 6.7 19.2 8.3L8.2 19.3ZM14.5 6L18 9.5");
    public static readonly Geometry Eraser = Parse("M5 13.5L13.5 5Q15 3.5 16.5 5L20 8.5Q21.5 10 20 11.5L12 19H8L5 16Q3.7 14.7 5 13.5ZM9 9.5L16 16M12 19H21");
    public static readonly Geometry Lasso = Parse("M8 17Q4 16 3.5 12Q3 6 10 5Q19 3.5 20.5 9.5Q22 15 15 17Q8 19 6 16Q4 13 6 12Q8 11 9 14Q10 17 7 21");
    public static readonly Geometry Backdrop = Parse("M6 4H18Q21 4 21 7V17Q21 20 18 20H6Q3 20 3 17V7Q3 4 6 4ZM7 15L10 12M10 16L15 11M14 16L17 13");
    public static readonly Geometry Shapes = Parse("M4 5H12V13H4ZM13 16A4 4 0 1 0 21 16A4 4 0 1 0 13 16");
    public static readonly Geometry Clear = Parse("M8 7V5Q8 4 9 4H15Q16 4 16 5V7M4 7H20M6.5 7L7.5 18Q7.6 20 9.5 20H14.5Q16.4 20 16.5 18L17.5 7M10.5 10.5V16.5M13.5 10.5V16.5");
    public static readonly Geometry Grip = Parse("M9 6h.1M15 6h.1M9 12h.1M15 12h.1M9 18h.1M15 18h.1");
    public static readonly Geometry Line = Parse("M5 19L19 5");
    public static readonly Geometry Arrow = Parse("M5 19L19 5M11 5H19V13");
    public static readonly Geometry Rectangle = Parse("M4 6H20V18H4Z");
    public static readonly Geometry Circle = Parse("M4 12A8 8 0 1 0 20 12A8 8 0 1 0 4 12");
    public static readonly Geometry Ellipse = Parse("M3 12A9 5.5 0 1 0 21 12A9 5.5 0 1 0 3 12");
    public static readonly Geometry Triangle = Parse("M12 4L21 19H3Z");

    private static Geometry Parse(string data)
    {
        var geometry = Geometry.Parse(data);
        geometry.Freeze();
        return geometry;
    }
}
