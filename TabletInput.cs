using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;

namespace Veil;

internal delegate void TabletSamples(Overlay overlay, ReadOnlySpan<Point> history, Point tip, bool complete);

internal sealed class TabletInput
{
    private const int PointerUpdate = 0x0245;
    private const int PointerDown = 0x0246;
    private const int PointerUp = 0x0247;
    private const int PointerCaptureChanged = 0x024C;
    private const uint PointerPen = 3;
    private const uint InContact = 0x00000004;
    private const uint Canceled = 0x00008000;

    private readonly Overlay overlay;
    private readonly UIElement surface;
    private readonly Func<Overlay, Point, int, bool, bool> begin;
    private readonly TabletSamples update;
    private PointerInfo[] packets = new PointerInfo[64];
    private Point[] samples = new Point[64];
    private uint? nativeContact;
    private StylusDevice? managedContact;
    private Point last;
    private Native.PixelRect deviceCoordinates, displayCoordinates;
    private bool preciseCoordinates;
    private ulong lastPacketCounter;
    private uint lastPacketTime;

    public TabletInput(Overlay overlay, UIElement surface, Func<Overlay, Point, int, bool, bool> begin, TabletSamples update)
    {
        this.overlay = overlay;
        this.surface = surface;
        this.begin = begin;
        this.update = update;
        surface.StylusDown += StylusDown;
        surface.StylusMove += StylusMove;
        surface.StylusUp += StylusUp;
        surface.LostStylusCapture += (_, e) =>
        {
            if (ReferenceEquals(managedContact, e.StylusDevice)) Complete();
        };
    }

    public bool OwnsContact => nativeContact.HasValue || managedContact is not null;

    public bool HandlePointer(int message, nint flags)
    {
        if (message is not (PointerDown or PointerUpdate or PointerUp or PointerCaptureChanged)) return false;
        var id = unchecked((ushort)flags.ToInt64());
        if (message == PointerDown)
        {
            if (managedContact is not null || !GetPointerInfo(id, out var first) || first.Type != PointerPen) return false;
            if ((first.Flags & InContact) == 0) return false;
            preciseCoordinates = GetPointerDeviceRects(first.SourceDevice, out deviceCoordinates, out displayCoordinates)
                && deviceCoordinates.Width > 0 && deviceCoordinates.Height > 0
                && displayCoordinates.Width > 0 && displayCoordinates.Height > 0;
            var start = PointerPosition(first);
            if (begin(overlay, start, unchecked((int)first.Time), true))
            {
                nativeContact = id;
                last = start;
                lastPacketCounter = first.PerformanceCount;
                lastPacketTime = first.Time;
                return true;
            }
            return false;
        }
        if (nativeContact != id) return false;
        if (message == PointerCaptureChanged)
        {
            Complete();
            return true;
        }
        if (GetPointerInfo(id, out var latest))
        {
            var complete = message == PointerUp || (latest.Flags & (InContact | Canceled)) != InContact;
            var count = ReadNativeHistory(id, latest);
            if ((latest.Flags & Canceled) == 0) last = PointerPosition(latest);
            lastPacketCounter = latest.PerformanceCount;
            lastPacketTime = latest.Time;
            update(overlay, samples.AsSpan(0, count), last, complete);
        }
        else if (message == PointerUp)
        {
            Complete();
        }
        return true;
    }

    public void Release()
    {
        nativeContact = null;
        preciseCoordinates = false;
        var device = managedContact;
        managedContact = null;
        if (device?.Captured == surface) device.Capture(null);
    }

    private int ReadNativeHistory(uint id, PointerInfo latest)
    {
        if (latest.HistoryCount <= 1) return 0;
        if (latest.HistoryCount > packets.Length && latest.HistoryCount <= 4096)
            Array.Resize(ref packets, (int)latest.HistoryCount);
        if (samples.Length < packets.Length) Array.Resize(ref samples, packets.Length);
        var count = (uint)packets.Length;
        if (!GetPointerInfoHistory(id, ref count, packets)) return 0;
        var written = 0;
        // Windows returns the latest packet first. Replay earlier in-contact samples in order.
        for (var index = Math.Min(packets.Length, (int)count) - 1; index > 0; index--)
        {
            var packet = packets[index];
            if ((packet.Flags & (InContact | Canceled)) != InContact) continue;
            if (packet.PerformanceCount != 0 && lastPacketCounter != 0
                ? packet.PerformanceCount <= lastPacketCounter
                : unchecked((int)(packet.Time - lastPacketTime)) < 0) continue;
            samples[written++] = PointerPosition(packet);
        }
        return written;
    }

    private void StylusDown(object sender, StylusDownEventArgs e)
    {
        if (nativeContact.HasValue || e.StylusDevice.TabletDevice.Type != TabletDeviceType.Stylus) return;
        var positions = e.GetStylusPoints(surface);
        if (positions.Count == 0) return;
        var start = PreciseScreenPosition((Point)positions[0]);
        if (!begin(overlay, start, e.Timestamp, true)) return;
        last = start;
        managedContact = e.StylusDevice;
        managedContact.Capture(surface);
        if (positions.Count > 1) Replay(positions, 1, complete: false);
        e.Handled = true;
    }

    private void StylusMove(object sender, StylusEventArgs e)
    {
        if (!ReferenceEquals(managedContact, e.StylusDevice)) return;
        if (!e.InAir) Replay(e.GetStylusPoints(surface), 0, complete: false);
        e.Handled = true;
    }

    private void StylusUp(object sender, StylusEventArgs e)
    {
        if (!ReferenceEquals(managedContact, e.StylusDevice)) return;
        Replay(e.GetStylusPoints(surface), 0, complete: true);
        e.Handled = true;
    }

    private void Replay(StylusPointCollection positions, int start, bool complete)
    {
        var count = positions.Count - start;
        if (count <= 0)
        {
            if (complete) Complete();
            return;
        }
        if (samples.Length < count) Array.Resize(ref samples, count);
        last = PreciseScreenPosition((Point)positions[^1]);
        for (var index = 0; index < count - 1; index++)
            samples[index] = PreciseScreenPosition((Point)positions[start + index]);
        update(overlay, samples.AsSpan(0, count - 1), last, complete);
    }

    private void Complete() => update(overlay, [], last, true);

    private Point PointerPosition(PointerInfo packet)
    {
        var pixel = packet.Pixel.ToPoint();
        if (!preciseCoordinates) return pixel;
        var point = new Point(
            displayCoordinates.Left + (packet.Himetric.X - deviceCoordinates.Left) * (double)displayCoordinates.Width / deviceCoordinates.Width,
            displayCoordinates.Top + (packet.Himetric.Y - deviceCoordinates.Top) * (double)displayCoordinates.Height / deviceCoordinates.Height);
        // Drivers can report a different coordinate space. Only use the mapping
        // when it agrees with Windows' physical position to subpixel precision.
        return (point - pixel).LengthSquared <= 4 ? point : pixel;
    }

    private Point PreciseScreenPosition(Point point)
    {
        var target = PresentationSource.FromVisual(surface)?.CompositionTarget;
        if (target is null) return surface.PointToScreen(point);
        var origin = surface.PointToScreen(new Point(0, 0));
        var device = target.TransformToDevice.Transform(point);
        return origin + new Vector(device.X, device.Y);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PointerInfo
    {
        public uint Type, Id, FrameId, Flags;
        public nint SourceDevice, Window;
        public Native.PixelPoint Pixel, Himetric, RawPixel, RawHimetric;
        public uint Time, HistoryCount;
        public int InputData;
        public uint KeyStates;
        public ulong PerformanceCount;
        public uint ButtonChange;
    }

    [DllImport("user32.dll")] private static extern bool GetPointerInfo(uint pointerId, out PointerInfo info);
    [DllImport("user32.dll")] private static extern bool GetPointerInfoHistory(uint pointerId, ref uint count, [Out] PointerInfo[] history);
    [DllImport("user32.dll")] private static extern bool GetPointerDeviceRects(nint device, out Native.PixelRect pointerDevice, out Native.PixelRect display);
}
