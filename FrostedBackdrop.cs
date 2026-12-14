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
    private const int BlurRadius = 3;
    private readonly DispatcherTimer timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };
    private nint excludedWindow;
    private byte[]? previousPixels;
    private int previousColumns;
    private int previousRows;

    public void Start()
    {
        if (excludedWindow != 0 || ui.HighContrast || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)) return;
        if (PresentationSource.FromVisual(surface) is not HwndSource source) return;
        if (!SetWindowDisplayAffinity(source.Handle, ExcludeFromCapture)) return;
        excludedWindow = source.Handle;
        timer.Tick += Refresh;
        Refresh(this, EventArgs.Empty);
        timer.Start();
    }

    public void Stop()
    {
        timer.Stop();
        timer.Tick -= Refresh;
        if (excludedWindow != 0)
        {
            SetWindowDisplayAffinity(excludedWindow, 0);
            excludedWindow = 0;
        }
        previousPixels = null;
        surface.Background = ui.FrostFallback;
    }

    private void Refresh(object? sender, EventArgs args)
    {
        if (!surface.IsVisible || surface.ActualWidth < 1 || surface.ActualHeight < 1) return;
        var top = surface.PointToScreen(new Point());
        var bottom = surface.PointToScreen(new Point(surface.ActualWidth, surface.ActualHeight));
        var width = (int)Math.Round(bottom.X - top.X);
        var height = (int)Math.Round(bottom.Y - top.Y);
        if (width < 1 || height < 1) return;
        var columns = Math.Max(1, (int)Math.Round(surface.ActualWidth / 5));
        var rows = Math.Max(1, (int)Math.Round(surface.ActualHeight / 5));
        var pixels = ReadBackdrop((int)Math.Round(top.X), (int)Math.Round(top.Y), width, height, columns, rows);
        if (pixels is null) return;
        if (columns == previousColumns && rows == previousRows && pixels.AsSpan().SequenceEqual(previousPixels))
            return;

        // Compare the raw pixels next time. MakeBrush blurs the buffer in place.
        previousPixels = (byte[])pixels.Clone();
        previousColumns = columns;
        previousRows = rows;
        surface.Background = MakeBrush(pixels, columns, rows, ui.FrostTint, 1);
    }

    internal static Brush? CaptureScreen(Native.PixelRect bounds, double scale, Brush tint)
    {
        var columns = Math.Max(1, (int)Math.Round(bounds.Width / (9 * scale)));
        var rows = Math.Max(1, (int)Math.Round(bounds.Height / (9 * scale)));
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
        return pixels is null ? null : MakeBrush(pixels, columns, rows, tint, 0.97, radius: 9, passes: 3);
    }

    private static DrawingBrush MakeBrush(byte[] pixels, int columns, int rows, Brush tint, double opacity,
        int radius = BlurRadius, int passes = 1)
    {
        var horizontal = new byte[pixels.Length];
        // Repeated box passes give the large backdrop a soft, Gaussian-like falloff.
        for (var pass = 0; pass < passes; pass++)
            Blur(pixels, horizontal, columns, rows, radius);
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
        var brush = new DrawingBrush(drawing) { Opacity = opacity };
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
