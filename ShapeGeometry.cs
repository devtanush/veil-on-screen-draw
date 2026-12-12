using System.Windows;
using System.Windows.Media;

namespace Veil;

internal enum Shape
{
    Line, Arrow, Rectangle, Circle, Ellipse, Triangle,
    RightTriangle, EquilateralTriangle, ScaleneTriangle, Angle,
    Square, Parallelogram, Rhombus, Trapezium, Kite, Pentagon, Hexagon, Octagon,
    Semicircle, Arc, Sector, CircularSegment, Chord, Tangent, Radius, Diameter, Secant,
    Cube, Cuboid, Cylinder, Cone, Sphere, Hemisphere, Frustum
}

internal static class ShapeGeometry
{
    public static Geometry Create(Shape shape, Point start, Point end, double scale, double thickness, int sweep)
    {
        var bounds = new Rect(start, end);
        return shape switch
        {
            Shape.Line => new LineGeometry(start, end),
            Shape.Arrow => Arrow(start, end, scale, thickness),
            Shape.Rectangle => new RectangleGeometry(bounds),
            Shape.Circle => new EllipseGeometry(SquareBounds(start, end)),
            Shape.Ellipse => new EllipseGeometry(bounds),
            Shape.Triangle => Polygon(bounds, (0.5, 0), (1, 1), (0, 1)),
            Shape.RightTriangle => RightTriangle(start, end),
            Shape.EquilateralTriangle => Polygon(SquareBounds(start, end), (0.5, 0), (1, Math.Sqrt(3) / 2), (0, Math.Sqrt(3) / 2)),
            Shape.ScaleneTriangle => Polygon(ScaleneBounds(start, end), (0.28, 0), (1, 1), (0, 1)),
            Shape.Angle => Angle(start, end),
            Shape.Square => new RectangleGeometry(SquareBounds(start, end)),
            Shape.Parallelogram => Polygon(bounds, (0.25, 0), (1, 0), (0.75, 1), (0, 1)),
            Shape.Rhombus => Polygon(bounds, (0.5, 0), (1, 0.5), (0.5, 1), (0, 0.5)),
            Shape.Trapezium => Polygon(bounds, (0.22, 0), (0.78, 0), (1, 1), (0, 1)),
            Shape.Kite => Polygon(bounds, (0.5, 0), (1, 0.38), (0.5, 1), (0, 0.38)),
            Shape.Pentagon => RegularPolygon(SquareBounds(start, end), 5),
            Shape.Hexagon => RegularPolygon(SquareBounds(start, end), 6),
            Shape.Octagon => RegularPolygon(SquareBounds(start, end), 8),
            Shape.Semicircle => CirclePart(SemicircleBounds(start, end), 180, Shape.CircularSegment),
            Shape.Arc or Shape.Sector or Shape.CircularSegment => CirclePart(SquareBounds(start, end), sweep, shape),
            Shape.Chord or Shape.Tangent or Shape.Radius or Shape.Diameter or Shape.Secant =>
                CircleWithLine(SquareBounds(start, end), shape),
            Shape.Cube => Box(SquareBounds(start, end)),
            Shape.Cuboid => Box(bounds),
            Shape.Cylinder => RevolvedSolid(bounds, 1),
            Shape.Cone => RevolvedSolid(bounds, 0),
            Shape.Frustum => RevolvedSolid(bounds, 0.56),
            Shape.Sphere => Sphere(SquareBounds(start, end)),
            Shape.Hemisphere => Hemisphere(SemicircleBounds(start, end)),
            _ => throw new ArgumentOutOfRangeException(nameof(shape))
        };
    }

    public static Geometry Icon(Shape shape)
    {
        var geometry = shape switch
        {
            Shape.Line => Icons.Line,
            Shape.Arrow => Icons.Arrow,
            Shape.Rectangle => Icons.Rectangle,
            Shape.Circle => Icons.Circle,
            Shape.Ellipse => Icons.Ellipse,
            Shape.Triangle => Icons.Triangle,
            Shape.Angle => Angle(new Point(4, 18), new Point(13, 7)),
            Shape.Semicircle or Shape.Hemisphere => Create(shape, new Point(4, 6), new Point(20, 14), 0.7, 1.65, 120),
            _ => Create(shape, new Point(4, 4), new Point(20, 20), 0.7, 1.65, 120)
        };
        if (geometry.IsFrozen) return geometry;
        var bounds = geometry.Bounds;
        var factor = 16 / Math.Max(bounds.Width, bounds.Height);
        var centered = new Matrix(factor, 0, 0, factor,
            12 - (bounds.Left + bounds.Width / 2) * factor, 12 - (bounds.Top + bounds.Height / 2) * factor);
        geometry.Transform = new MatrixTransform(centered);
        geometry.Freeze();
        return geometry;
    }

    private static Rect SquareBounds(Point start, Point end)
    {
        var delta = end - start;
        var side = Math.Max(Math.Abs(delta.X), Math.Abs(delta.Y));
        return new Rect(start, start + new Vector(Math.CopySign(side, delta.X), Math.CopySign(side, delta.Y)));
    }

    private static Rect ScaleneBounds(Point start, Point end)
    {
        var delta = end - start;
        const double heightRatio = 0.65;
        var width = Math.Max(Math.Abs(delta.X), Math.Abs(delta.Y) / heightRatio);
        return new Rect(start, start + new Vector(Math.CopySign(width, delta.X), Math.CopySign(width * heightRatio, delta.Y)));
    }

    private static Rect SemicircleBounds(Point start, Point end)
    {
        var delta = end - start;
        var radius = Math.Max(Math.Abs(delta.X) / 2, Math.Abs(delta.Y));
        var opposite = start + new Vector(Math.CopySign(radius * 2, delta.X), Math.CopySign(radius, delta.Y));
        var half = new Rect(start, opposite);
        return new Rect(half.TopLeft, new Size(half.Width, half.Height * 2));
    }

    private static Geometry Arrow(Point start, Point end, double scale, double thickness)
    {
        var direction = end - start;
        var length = direction.Length;
        if (length < 0.01) return new LineGeometry(start, end);
        direction /= length;
        var head = Math.Min(Math.Max(11 * scale, thickness * 3.4), length * 0.55);
        var basePoint = end - direction * head;
        var wing = new Vector(-direction.Y, direction.X) * (head * 0.46);
        return Path(context =>
        {
            Connect(context, false, start, end);
            Connect(context, false, basePoint + wing, end, basePoint - wing);
        });
    }

    private static Geometry RightTriangle(Point start, Point end)
    {
        var corner = new Point(start.X, end.Y);
        var marker = Math.Min(Math.Abs(start.X - end.X), Math.Abs(start.Y - end.Y)) * 0.19;
        var horizontal = new Vector(Math.CopySign(marker, end.X - start.X), 0);
        var vertical = new Vector(0, Math.CopySign(marker, start.Y - end.Y));
        return Path(context =>
        {
            Connect(context, true, start, corner, end);
            if (marker > 0)
                Connect(context, false, corner + vertical, corner + vertical + horizontal, corner + horizontal);
        });
    }

    private static Geometry Angle(Point start, Point end)
    {
        var length = (end - start).Length;
        if (length < 0.01) return new LineGeometry(start, end);
        var radius = length * 0.28;
        var arcEnd = start + (end - start) * (radius / length);
        return Path(context =>
        {
            Connect(context, false, start + new Vector(length, 0), start, end);
            context.BeginFigure(start + new Vector(radius, 0), false, false);
            context.ArcTo(arcEnd, new Size(radius, radius), 0, false,
                end.Y >= start.Y ? SweepDirection.Clockwise : SweepDirection.Counterclockwise, true, false);
        });
    }

    private static Geometry Polygon(Rect bounds, params (double X, double Y)[] vertices) =>
        Path(context => Connect(context, true, vertices.Select(p => At(bounds, p.X, p.Y)).ToArray()));

    private static Geometry RegularPolygon(Rect bounds, int sides)
    {
        var center = At(bounds, 0.5, 0.5);
        var radius = bounds.Width / 2;
        var rotation = sides == 8 ? 22.5 : 0;
        var vertices = Enumerable.Range(0, sides)
            .Select(i => Polar(center, radius, -90 + rotation + i * 360.0 / sides)).ToArray();
        return Path(context => Connect(context, true, vertices));
    }

    private static Geometry CirclePart(Rect circle, int sweep, Shape shape)
    {
        var center = At(circle, 0.5, 0.5);
        var radius = circle.Width / 2;
        var from = Polar(center, radius, -90 - sweep / 2.0);
        var to = Polar(center, radius, -90 + sweep / 2.0);
        return Path(context =>
        {
            context.BeginFigure(from, false, shape != Shape.Arc);
            context.ArcTo(to, new Size(radius, radius), 0, sweep > 180, SweepDirection.Clockwise, true, false);
            if (shape == Shape.Sector) context.LineTo(center, true, false);
        });
    }

    private static Geometry CircleWithLine(Rect bounds, Shape shape)
    {
        var center = At(bounds, 0.5, 0.5);
        var radius = bounds.Width * (shape is Shape.Secant or Shape.Tangent ? 0.39 : 0.5);
        var (from, to) = shape switch
        {
            Shape.Chord => (Polar(center, radius, -145), Polar(center, radius, -35)),
            Shape.Tangent => (new Point(bounds.Left, center.Y - radius), new Point(bounds.Right, center.Y - radius)),
            Shape.Radius => (center, Polar(center, radius, -35)),
            Shape.Diameter => (Polar(center, radius, 145), Polar(center, radius, -35)),
            Shape.Secant => (At(bounds, 0, 0.32), At(bounds, 1, 0.32)),
            _ => throw new ArgumentOutOfRangeException(nameof(shape))
        };
        return Combine(new EllipseGeometry(center, radius, radius), new LineGeometry(from, to));
    }

    private static Geometry Box(Rect bounds)
    {
        var depth = Math.Min(bounds.Width, bounds.Height) * 0.26;
        var front = new Rect(new Point(bounds.Left, bounds.Top + depth), new Point(bounds.Right - depth, bounds.Bottom));
        var offset = new Vector(depth, -depth);
        var corners = Path(context =>
        {
            Connect(context, false, front.TopLeft, front.TopLeft + offset, front.TopRight + offset,
                front.BottomRight + offset, front.BottomRight);
            Connect(context, false, front.TopRight, front.TopRight + offset);
        });
        return Combine(new RectangleGeometry(front), corners);
    }

    private static Geometry RevolvedSolid(Rect bounds, double topRatio)
    {
        var lip = Math.Min(bounds.Height * 0.16, bounds.Width * 0.20);
        var top = At(bounds, 0.5, 0) + new Vector(0, lip * topRatio / 2);
        var bottom = At(bounds, 0.5, 1) - new Vector(0, lip / 2);
        var width = bounds.Width / 2;
        var baseOffset = new Vector(width, 0);
        var topOffset = baseOffset * topRatio;
        var sides = Path(context =>
        {
            Connect(context, false, top - topOffset, bottom - baseOffset);
            Connect(context, false, top + topOffset, bottom + baseOffset);
        });
        var baseRim = new EllipseGeometry(bottom, width, lip / 2);
        return topRatio == 0
            ? Combine(sides, baseRim)
            : Combine(sides, baseRim, new EllipseGeometry(top, width * topRatio, lip * topRatio / 2));
    }

    private static Geometry Sphere(Rect bounds)
    {
        var center = At(bounds, 0.5, 0.5);
        var radius = bounds.Width / 2;
        return Combine(new EllipseGeometry(center, radius, radius), new EllipseGeometry(center, radius, radius * 0.34));
    }

    private static Geometry Hemisphere(Rect bounds)
    {
        var center = At(bounds, 0.5, 0.5);
        var radius = bounds.Width / 2;
        return Combine(CirclePart(bounds, 180, Shape.Arc), new EllipseGeometry(center, radius, radius * 0.28));
    }

    private static Geometry Combine(params Geometry[] parts) =>
        new GeometryGroup { Children = new GeometryCollection(parts) };

    private static StreamGeometry Path(Action<StreamGeometryContext> draw)
    {
        var path = new StreamGeometry();
        using var context = path.Open();
        draw(context);
        return path;
    }

    private static void Connect(StreamGeometryContext context, bool closed, params Point[] vertices)
    {
        context.BeginFigure(vertices[0], false, closed);
        for (var index = 1; index < vertices.Length; index++)
            context.LineTo(vertices[index], true, false);
    }

    private static Point At(Rect bounds, double x, double y) =>
        new(bounds.Left + bounds.Width * x, bounds.Top + bounds.Height * y);

    private static Point Polar(Point center, double radius, double degrees)
    {
        var radians = degrees * Math.PI / 180;
        return center + new Vector(radius * Math.Cos(radians), radius * Math.Sin(radians));
    }
}
