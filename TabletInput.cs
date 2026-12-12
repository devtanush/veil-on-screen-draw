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
    private readonly PointerInfo[] packets = new PointerInfo[64];
    private Point[] samples = new Point[64];
    private uint? nativeContact;
    private StylusDevice? managedContact;
    private Point last;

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
            var start = first.Pixel.ToPoint();
            if (begin(overlay, start, unchecked((int)first.Time), true))
            {
                nativeContact = id;
                last = start;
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
            last = (latest.Flags & Canceled) == 0 ? latest.Pixel.ToPoint() : last;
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
        var device = managedContact;
        managedContact = null;
        if (device?.Captured == surface) device.Capture(null);
    }

    private int ReadNativeHistory(uint id, PointerInfo latest)
    {
        if (latest.HistoryCount <= 1) return 0;
        var count = (uint)packets.Length;
        if (!GetPointerInfoHistory(id, ref count, packets)) return 0;
        var written = 0;
        // Windows returns the latest packet first. Replay earlier in-contact samples in order.
        for (var index = Math.Min(packets.Length, (int)count) - 1; index > 0; index--)
        {
            var packet = packets[index];
            if ((packet.Flags & (InContact | Canceled)) == InContact)
                samples[written++] = packet.Pixel.ToPoint();
        }
        return written;
    }

    private void StylusDown(object sender, StylusDownEventArgs e)
    {
        if (nativeContact.HasValue || e.StylusDevice.TabletDevice.Type != TabletDeviceType.Stylus) return;
        var positions = e.GetStylusPoints(surface);
        if (positions.Count == 0) return;
        var start = surface.PointToScreen((Point)positions[0]);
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
        last = surface.PointToScreen((Point)positions[^1]);
        for (var index = 0; index < count - 1; index++)
            samples[index] = surface.PointToScreen((Point)positions[start + index]);
        update(overlay, samples.AsSpan(0, count - 1), last, complete);
    }

    private void Complete() => update(overlay, [], last, true);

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
}
