using System.Windows;
using System.Windows.Controls;

namespace Veil;

internal sealed class FocusBackdrop : Window
{
    private readonly Native.Display display;
    private readonly Border surface;
    private readonly System.Windows.Media.Brush tint;

    public FocusBackdrop(Ui ui, Native.Display display)
    {
        this.display = display;
        var bounds = display.Bounds;
        Floating.Configure(this, "Veil · Frosted backdrop", bounds.Width / display.ScaleX, bounds.Height / display.ScaleY, layered: true);
        tint = ui.FrostTint;
        Content = surface = new Border { Background = ui.FrostFallback };
        SourceInitialized += (_, _) => Native.SetClickThrough(this, true);
    }

    public void Reveal()
    {
        // Sample once, before the glass exists, so drawing never triggers screen capture or affinity changes.
        var frame = FrostedBackdrop.CaptureScreen(display.Bounds, tint);
        if (frame is not null) surface.Background = frame;
        var bounds = display.Bounds;
        Native.Place(this, bounds.Left, bounds.Top, bounds.Width, bounds.Height);
        Show();
        Native.Place(this, bounds.Left, bounds.Top, bounds.Width, bounds.Height);
    }
}
