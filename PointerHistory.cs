using System.Runtime.InteropServices;
using System.Windows;

namespace Veil;

internal sealed class PointerHistory
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MouseSample
    {
        public int X, Y;
        public uint Time;
        public nuint ExtraInfo;
    }

    private readonly MouseSample[] samples = new MouseSample[64];
    private readonly Point[] ordered = new Point[64];
    private Point previous;
    private uint previousTime;

    [DllImport("user32.dll")]
    private static extern int GetMouseMovePointsEx(uint size, in MouseSample request, [Out] MouseSample[] output, int count, uint resolution);

    public void Start(Point point, int timestamp)
    {
        previous = point;
        previousTime = unchecked((uint)timestamp);
    }

    public ReadOnlySpan<Point> Read(Point point, int timestamp)
    {
        var time = unchecked((uint)timestamp);
        if (point == previous && time == previousTime) return [];

        var request = new MouseSample
        {
            X = (int)Math.Round(point.X) & 0xffff,
            Y = (int)Math.Round(point.Y) & 0xffff,
            Time = time
        };
        var count = GetMouseMovePointsEx((uint)Marshal.SizeOf<MouseSample>(), in request, samples, samples.Length, 1);
        if (count < 0)
        {
            request.Time = 0;
            count = GetMouseMovePointsEx((uint)Marshal.SizeOf<MouseSample>(), in request, samples, samples.Length, 1);
        }
        var first = ordered.Length;
        for (var index = 0; index < count; index++)
        {
            var sample = samples[index];
            if (unchecked((int)(sample.Time - time)) > 0) continue;
            if (unchecked((int)(sample.Time - previousTime)) < 0) break;
            var samplePoint = new Point(unchecked((short)sample.X), unchecked((short)sample.Y));
            if (samplePoint == previous && sample.Time == previousTime) break;
            if (samplePoint == point && first == ordered.Length) continue;
            ordered[--first] = samplePoint;
        }
        Start(point, timestamp);
        return ordered.AsSpan(first);
    }

    public bool IsCurrent(int timestamp) => unchecked(timestamp - (int)previousTime) >= 0;
}
