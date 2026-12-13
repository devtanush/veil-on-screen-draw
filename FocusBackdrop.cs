using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Veil;

internal sealed class FocusBackdrop : Window
{
    private readonly Native.Display display;
    private readonly Border surface;
    private readonly DispatcherTimer timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(160) };
    private readonly System.Windows.Media.Brush tint;

    public FocusBackdrop(Ui ui, Native.Display display)
    {
        this.display = display;
        var bounds = display.Bounds;
        Floating.Configure(this, "Veil · Frosted backdrop", bounds.Width / display.ScaleX, bounds.Height / display.ScaleY, layered: true);
        tint = ui.Tint(0x70404B63, 0x96EDF3FF);
        Content = surface = new Border { Background = ui.Tint(0xA41D2434, 0xBAEEF3FC) };
        SourceInitialized += (_, _) => Native.SetClickThrough(this, true);
        timer.Tick += (_, _) => Refresh();
        Closed += (_, _) => timer.Stop();
    }

    public void Reveal()
    {
        Refresh();
        var bounds = display.Bounds;
        Native.Place(this, bounds.Left, bounds.Top, bounds.Width, bounds.Height);
        Show();
        Native.Place(this, bounds.Left, bounds.Top, bounds.Width, bounds.Height);
        timer.Start();
    }

    private void Refresh()
    {
        var frame = FrostedBackdrop.CaptureScreen(display.Bounds, display.ScaleX, tint);
        if (frame is not null) surface.Background = frame;
    }
}
