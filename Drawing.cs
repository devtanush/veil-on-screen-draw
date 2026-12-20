using System.Windows;
using System.Windows.Media;

namespace Veil;

internal enum Tool { Pen, Eraser, Shapes, Cursor, Lasso }

internal sealed record Stroke(long Id, Geometry Geometry, Pen Pen)
{
    public Rect Bounds { get; } = Geometry.GetRenderBounds(Pen);

    public bool Hit(Point point, double radius)
    {
        var area = Bounds;
        area.Inflate(radius, radius);
        return area.Contains(point)
            && Geometry.StrokeContains(new Pen(Pen.Brush, Pen.Thickness + radius * 2)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round
            }, point);
    }
}

internal sealed class Drawing
{
    private sealed record Edit(Stroke[] Added, Stroke[] Removed);

    private readonly SortedDictionary<long, Stroke> strokes = new();
    private readonly List<Edit> undo = new();
    private readonly Stack<Edit> redo = new();
    private readonly List<Point> points = new();
    private readonly List<Point> smoothPoints = new();
    private readonly List<Stroke> erased = new();
    private long nextId;
    private Tool currentTool;
    private Shape currentShape;
    private Point start, last;
    private double scale;
    private int arcDegrees;
    private Pen? pen;
    private Stroke? preview;
    private Stroke[] selection = [];

    public IEnumerable<Stroke> Strokes => strokes.Values;
    public event Action<Stroke>? Added;
    public event Action<Stroke>? Removed;
    public event Action<Stroke?>? PreviewChanged;
    public event Action<Geometry?>? LassoChanged;
    public event Action<IReadOnlyList<Stroke>>? SelectionChanged;
    public IReadOnlyList<Stroke> Selection => selection;
    public bool IsDrawing { get; private set; }
    public bool HasStrokes => strokes.Count > 0;
    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;

    public void Begin(Point point, Tool tool, Shape shape, Color color, double width, double deviceScale, int sweep = 90)
    {
        Finish();
        IsDrawing = true;
        currentTool = tool;
        currentShape = shape;
        start = last = point;
        scale = deviceScale;
        arcDegrees = sweep;
        if (tool == Tool.Eraser)
        {
            EraseAt(point);
            return;
        }
        if (tool == Tool.Lasso)
        {
            ClearSelection();
            points.Add(point);
            return;
        }

        pen = new Pen(new SolidColorBrush(color), width * scale)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };
        pen.Freeze();
        points.Add(point);
        UpdatePreview(point);
    }

    public void Move(Point point, bool final = false)
    {
        if (!IsDrawing) return;
        if (currentTool == Tool.Pen)
        {
            MovePen([], point, final);
            return;
        }
        if (currentTool == Tool.Lasso)
        {
            MoveLasso([], point, final);
            return;
        }
        var distance = (point - last).Length;
        if (distance == 0) return;

        if (currentTool == Tool.Eraser)
        {
            var steps = Math.Max(1, (int)Math.Ceiling(distance / (5 * scale)));
            for (var step = 1; step <= steps; step++)
                EraseAt(last + (point - last) * (step / (double)steps));
        }
        else
        {
            UpdatePreview(point);
        }
        last = point;
    }

    public void MoveLasso(ReadOnlySpan<Point> history, Point point, bool final)
    {
        var count = points.Count;
        foreach (var sample in history) AddLassoPoint(sample, false);
        AddLassoPoint(point, final);
        if (points.Count != count) LassoChanged?.Invoke(LassoGeometry());
    }

    private void AddLassoPoint(Point point, bool final)
    {
        var distance = (point - last).LengthSquared;
        if (distance == 0 || (!final && distance < scale * scale)) return;
        points.Add(point);
        last = point;
    }

    private StreamGeometry? LassoGeometry()
    {
        if (points.Count < 2) return null;
        var area = new StreamGeometry();
        using (var context = area.Open())
        {
            context.BeginFigure(points[0], true, true);
            for (var index = 1; index < points.Count; index++)
                context.LineTo(points[index], true, false);
        }
        area.Freeze();
        return area;
    }

    public void MovePen(ReadOnlySpan<Point> history, Point point, bool final)
    {
        var count = points.Count;
        foreach (var sample in history) AddPenPoint(sample, final: false);
        AddPenPoint(point, final);
        if (points.Count != count) UpdatePreview(point);
    }

    private void AddPenPoint(Point point, bool final)
    {
        var distance = (point - last).LengthSquared;
        if (distance == 0 || (!final && distance < 0.0484 * scale * scale)) return;
        points.Add(point);
        last = point;
    }

    private Point SmoothPenPoint(int index)
    {
        var sample = points[index];
        var incoming = sample - points[index - 1];
        var outgoing = points[index + 1] - sample;
        var incomingLength = incoming.Length;
        var outgoingLength = outgoing.Length;
        if (incomingLength == 0 || outgoingLength == 0) return sample;

        // Smooth by travelled distance rather than packet count. This removes
        // short stair-step variations even when the mouse samples irregularly.
        var near = PenChord(index, 1.25 * scale);
        var far = PenChord(index, 3.2 * scale);
        var offset = (near - sample) * 0.38 + (far - sample) * 0.34;
        var turnCosine = Vector.Multiply(incoming, outgoing) / (incomingLength * outgoingLength);
        if (Math.Min(incomingLength, outgoingLength) >= 2.5 * scale && turnCosine < 0.2)
            offset *= 0.18; // Retain deliberate corners in small letters and equations.
        var limit = 1.3 * scale;
        if (offset.Length > limit) offset *= limit / offset.Length;
        return sample + offset;
    }

    private Point PenChord(int index, double distance)
    {
        var before = PointAlongPen(index, -1, distance, out var back);
        var after = PointAlongPen(index, 1, distance, out var forward);
        return before + (after - before) * (back / (back + forward));
    }

    private Point PointAlongPen(int index, int direction, double distance, out double travelled)
    {
        travelled = 0;
        var point = points[index];
        for (var next = index + direction; next >= 0 && next < points.Count; next += direction)
        {
            var delta = points[next] - point;
            var length = delta.Length;
            if (length > 0 && travelled + length >= distance)
            {
                point += delta * ((distance - travelled) / length);
                travelled = distance;
                return point;
            }
            travelled += length;
            point = points[next];
        }
        return point;
    }

    public void Finish(bool completeLasso = false)
    {
        if (!IsDrawing) return;
        IsDrawing = false;
        if (currentTool == Tool.Lasso)
        {
            LassoChanged?.Invoke(null);
            if (completeLasso && points.Count >= 3 && LassoGeometry() is { } area)
            {
                var bounds = area.Bounds;
                selection = strokes.Values.Where(stroke => bounds.Contains(stroke.Bounds)
                    && area.FillContainsWithDetail(stroke.Geometry.GetWidenedPathGeometry(stroke.Pen))
                        == IntersectionDetail.FullyContains).ToArray();
                SelectionChanged?.Invoke(selection);
            }
        }
        if (preview is { } stroke)
        {
            preview = null;
            PreviewChanged?.Invoke(null);
            var committed = stroke with { Id = ++nextId };
            Add(committed);
            Remember(new Edit([committed], []));
        }
        if (erased.Count > 0) Remember(new Edit([], erased.ToArray()));
        points.Clear();
        erased.Clear();
        pen = null;
    }

    public void ClearSelection()
    {
        if (selection.Length == 0) return;
        selection = [];
        SelectionChanged?.Invoke(selection);
    }

    public void DeleteSelection()
    {
        Finish();
        if (selection.Length == 0) return;
        var removed = selection;
        ClearSelection();
        foreach (var stroke in removed) Remove(stroke);
        Remember(new Edit([], removed));
    }

    public void Clear()
    {
        Finish();
        ClearSelection();
        if (strokes.Count == 0) return;
        var removed = strokes.Values.ToArray();
        foreach (var stroke in removed) Remove(stroke);
        Remember(new Edit([], removed));
    }

    public void Undo()
    {
        Finish();
        ClearSelection();
        if (undo.Count == 0) return;
        var edit = undo[^1];
        undo.RemoveAt(undo.Count - 1);
        foreach (var stroke in edit.Added) Remove(stroke);
        foreach (var stroke in edit.Removed) Add(stroke);
        redo.Push(edit);
    }

    public void Redo()
    {
        Finish();
        ClearSelection();
        if (!redo.TryPop(out var edit)) return;
        foreach (var stroke in edit.Removed) Remove(stroke);
        foreach (var stroke in edit.Added) Add(stroke);
        undo.Add(edit);
    }

    private void Remember(Edit edit)
    {
        undo.Add(edit);
        if (undo.Count > 80) undo.RemoveAt(0);
        redo.Clear();
    }

    private void Add(Stroke stroke)
    {
        strokes.Add(stroke.Id, stroke);
        Added?.Invoke(stroke);
    }

    private void Remove(Stroke stroke)
    {
        strokes.Remove(stroke.Id);
        Removed?.Invoke(stroke);
    }

    private void EraseAt(Point point)
    {
        foreach (var stroke in strokes.Values.Where(stroke => stroke.Hit(point, 9 * scale)).ToArray())
        {
            erased.Add(stroke);
            Remove(stroke);
        }
    }

    private void UpdatePreview(Point end)
    {
        var outline = pen!;
        var geometry = points.Count == 1 && start == end
            ? new LineGeometry(start, start + new Vector(0.01, 0))
            : currentTool == Tool.Pen
                ? Freehand()
                : ShapeGeometry.Create(currentShape, start, end, scale, outline.Thickness, arcDegrees);
        geometry.Freeze();
        preview = new Stroke(0, geometry, outline);
        PreviewChanged?.Invoke(preview);
    }

    private Geometry Freehand()
    {
        if (points.Count == 2) return new LineGeometry(points[0], points[1]);
        smoothPoints.Clear();
        smoothPoints.Add(points[0]);
        for (var index = 1; index < points.Count - 1; index++)
        {
            var point = SmoothPenPoint(index);
            if ((point - smoothPoints[^1]).LengthSquared > 0.0001) smoothPoints.Add(point);
        }
        // The captured start and live/final tip stay exact, even on tiny strokes.
        if (points[^1] != smoothPoints[^1]) smoothPoints.Add(points[^1]);
        if (smoothPoints.Count == 1) return new LineGeometry(points[0], points[0] + new Vector(0.01, 0));
        if (smoothPoints.Count == 2) return new LineGeometry(smoothPoints[0], smoothPoints[1]);
        var path = new StreamGeometry();
        using var context = path.Open();
        context.BeginFigure(smoothPoints[0], false, false);
        var tangent = PenTangent(0);
        for (var index = 1; index < smoothPoints.Count; index++)
        {
            var previous = smoothPoints[index - 1];
            var current = smoothPoints[index];
            var controlLength = (current - previous).Length / 3;
            var nextTangent = PenTangent(index);
            context.BezierTo(previous + tangent * controlLength, current - nextTangent * controlLength,
                current, true, true);
            tangent = nextTangent;
        }
        return path;
    }

    private Vector PenTangent(int index)
    {
        if (index == 0) return Direction(0);
        if (index == smoothPoints.Count - 1) return Direction(index - 1);
        return (Direction(index - 1) + Direction(index)) * 0.5;
    }

    private Vector Direction(int index)
    {
        var direction = smoothPoints[index + 1] - smoothPoints[index];
        direction.Normalize();
        return direction;
    }
}
