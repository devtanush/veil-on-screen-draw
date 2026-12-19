using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Veil;

internal sealed class FrostedBackdrop(Border surface, Ui ui)
{
    private const uint SourceWithLayeredWindows = 0x40CC0020;
    private const uint ExcludeFromCapture = 0x11;
    private const int BlurRadius = 6;
    private const int SampleStep = 8;
    private readonly DispatcherTimer timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(150) };
    private nint liveWindow;
    private byte[]? previousPixels;
    private int previousColumns;
    private int previousRows;

    public void Start()
    {
        if (liveWindow != 0 || !ui.Acrylic || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)) return;
        if (PresentationSource.FromVisual(surface) is not HwndSource source) return;
        liveWindow = source.Handle;
        timer.Tick += Refresh;
        timer.Start();
    }

    public void Stop()
    {
        timer.Stop();
        timer.Tick -= Refresh;
        liveWindow = 0;
        previousPixels = null;
    }

    // Sample before a layered control becomes visible. If live capture cannot exclude
    // the window later, retain this material instead of switching to an opaque fallback.
    public void Prepare(Native.PixelRect bounds)
    {
        if (!ui.Acrylic || bounds.Width < 1 || bounds.Height < 1) return;
        var columns = Math.Clamp(bounds.Width / SampleStep, 2, 80);
        var rows = Math.Clamp(bounds.Height / SampleStep, 2, 80);
        var pixels = ReadBackdrop(bounds.Left, bounds.Top, bounds.Width, bounds.Height, columns, rows);
        if (pixels is not null) Update(pixels, columns, rows);
    }

    internal static Brush? Sample(Native.PixelRect bounds, Ui ui)
    {
        if (!ui.Acrylic || bounds.Width < 1 || bounds.Height < 1) return null;
        var columns = Math.Clamp(bounds.Width / SampleStep, 2, 80);
        var rows = Math.Clamp(bounds.Height / SampleStep, 2, 80);
        var pixels = ReadBackdrop(bounds.Left, bounds.Top, bounds.Width, bounds.Height, columns, rows);
        return pixels is null ? null : MakeBrush(pixels, columns, rows, ui.FrostTint, ui);
    }

    private void Refresh(object? sender, EventArgs args)
    {
        if (liveWindow == 0 || !surface.IsVisible || surface.ActualWidth < 1 || surface.ActualHeight < 1) return;
        var top = surface.PointToScreen(new Point());
        var bottom = surface.PointToScreen(new Point(surface.ActualWidth, surface.ActualHeight));
        var width = (int)Math.Round(bottom.X - top.X);
        var height = (int)Math.Round(bottom.Y - top.Y);
        if (width < 1 || height < 1) return;
        var columns = Math.Clamp(width / SampleStep, 2, 80);
        var rows = Math.Clamp(height / SampleStep, 2, 80);
        var window = liveWindow;
        if (!GetWindowDisplayAffinity(window, out var affinity) ||
            !SetWindowDisplayAffinity(window, ExcludeFromCapture))
        {
            Stop();
            return;
        }
        byte[]? pixels;
        try
        {
            pixels = ReadBackdrop((int)Math.Round(top.X), (int)Math.Round(top.Y), width, height, columns, rows);
        }
        finally
        {
            SetWindowDisplayAffinity(window, affinity);
        }
        if (pixels is not null) Update(pixels, columns, rows);
    }

    private void Update(byte[] pixels, int columns, int rows)
    {
        if (columns == previousColumns && rows == previousRows && pixels.AsSpan().SequenceEqual(previousPixels))
            return;

        // Compare the raw pixels next time. MakeBrush blurs the buffer in place.
        previousPixels = (byte[])pixels.Clone();
        previousColumns = columns;
        previousRows = rows;
        surface.Background = MakeBrush(pixels, columns, rows, ui.FrostTint, ui);
    }

    internal static Brush? CaptureScreen(Native.PixelRect bounds, Brush tint)
    {
        var columns = Math.Max(2, bounds.Width / SampleStep);
        var rows = Math.Max(2, bounds.Height / SampleStep);
        var changed = new List<(nint Window, uint Affinity)>();
        byte[]? pixels;
        try
        {
            // Leave the ink and the backdrop visible in ordinary captures. Exclude them just for this sample.
            foreach (var window in Native.ThreadWindows(bounds))
            {
                if (!GetWindowDisplayAffinity(window, out var affinity)) return null;
                if (affinity == ExcludeFromCapture) continue;
                if (!SetWindowDisplayAffinity(window, ExcludeFromCapture)) return null;
                changed.Add((window, affinity));
            }
            pixels = ReadBackdrop(bounds.Left, bounds.Top, bounds.Width, bounds.Height, columns, rows);
        }
        finally
        {
            foreach (var item in changed) SetWindowDisplayAffinity(item.Window, item.Affinity);
        }
        return pixels is null ? null : MakeBrush(pixels, columns, rows, tint);
    }

    private static DrawingBrush MakeBrush(byte[] pixels, int columns, int rows, Brush tint, Ui? palette = null)
    {
        var horizontal = new byte[pixels.Length];
        Blur(pixels, horizontal, columns, rows, BlurRadius);
        if (palette is not null && tint is SolidColorBrush wash)
        {
            double transmission = 1 - wash.Color.A / 255.0;
            double luminance = 0;
            double Linear(byte channel)
            {
                double value = channel * transmission / 255;
                return value <= .04045 ? value / 12.92 : Math.Pow((value + .055) / 1.055, 2.4);
            }
            for (int i = 0; i < pixels.Length; i += 4)
                luminance += .2126 * Linear(pixels[i + 2]) + .7152 * Linear(pixels[i + 1]) + .0722 * Linear(pixels[i]);
            palette.SetGlassContrast(luminance / (pixels.Length / 4) < .22);
        }
        var bitmap = BitmapSource.Create(columns, rows, 96, 96, PixelFormats.Bgr32, null, pixels, columns * 4);
        var unit = new Rect(0, 0, 1, 1);
        var drawing = new DrawingGroup
        {
            Children =
            [
                new ImageDrawing(bitmap, unit),
                new GeometryDrawing(tint, null, new RectangleGeometry(unit))
            ]
        };
        var brush = new DrawingBrush(drawing);
        brush.Freeze();
        return brush;
    }

    private static byte[]? ReadBackdrop(int x, int y, int width, int height, int columns, int rows)
    {
        var screen = GetDC(0);
        if (screen == 0) return null;
        nint buffer = 0, bitmap = 0, previous = 0;
        try
        {
            buffer = CreateCompatibleDC(screen);
            if (buffer == 0) return null;
            var format = new BitmapHeader
            {
                Size = (uint)Marshal.SizeOf<BitmapHeader>(),
                Width = columns,
                Height = -rows,
                Planes = 1,
                BitsPerPixel = 32
            };
            bitmap = CreateDIBSection(buffer, in format, 0, out var memory, 0, 0);
            if (bitmap == 0) return null;
            previous = SelectObject(buffer, bitmap);
            if (previous == 0 || previous == -1) return null;
            SetStretchBltMode(buffer, 4); // HALFTONE averages while reducing the capture size.
            if (!StretchBlt(buffer, 0, 0, columns, rows, screen, x, y, width, height, SourceWithLayeredWindows))
                return null;
            var pixels = new byte[columns * rows * 4];
            Marshal.Copy(memory, pixels, 0, pixels.Length);
            return pixels;
        }
        finally
        {
            if (previous != 0 && previous != -1) SelectObject(buffer, previous);
            if (bitmap != 0) DeleteObject(bitmap);
            if (buffer != 0) DeleteDC(buffer);
            ReleaseDC(0, screen);
        }
    }

    private static void Blur(byte[] pixels, byte[] horizontal, int width, int height, int radius)
    {
        for (var y = 0; y < height; y++)
        for (var color = 0; color < 3; color++)
        {
            var sum = 0;
            var last = Math.Min(width - 1, radius);
            for (var sample = 0; sample <= last; sample++)
                sum += pixels[(y * width + sample) * 4 + color];
            for (var x = 0; x < width; x++)
            {
                var first = Math.Max(0, x - radius);
                horizontal[(y * width + x) * 4 + color] = (byte)(sum / (last - first + 1));
                if (x >= radius) sum -= pixels[(y * width + first) * 4 + color];
                if (last < width - 1) sum += pixels[(y * width + ++last) * 4 + color];
            }
        }

        for (var x = 0; x < width; x++)
        for (var color = 0; color < 3; color++)
        {
            var sum = 0;
            var last = Math.Min(height - 1, radius);
            for (var sample = 0; sample <= last; sample++)
                sum += horizontal[(sample * width + x) * 4 + color];
            for (var y = 0; y < height; y++)
            {
                var first = Math.Max(0, y - radius);
                pixels[(y * width + x) * 4 + color] = (byte)(sum / (last - first + 1));
                if (y >= radius) sum -= horizontal[(first * width + x) * 4 + color];
                if (last < height - 1) sum += horizontal[(++last * width + x) * 4 + color];
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitsPerPixel;
        public uint Compression, ImageSize;
        public int XPixelsPerMeter, YPixelsPerMeter;
        public uint ColorsUsed, ImportantColors;
    }

    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(nint window, uint affinity);
    [DllImport("user32.dll")] private static extern bool GetWindowDisplayAffinity(nint window, out uint affinity);
    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, in BitmapHeader info, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32.dll")] private static extern int SetStretchBltMode(nint dc, int mode);
    [DllImport("gdi32.dll")] private static extern bool StretchBlt(nint destination, int x, int y, int width, int height,
        nint source, int sourceX, int sourceY, int sourceWidth, int sourceHeight, uint operation);
}
