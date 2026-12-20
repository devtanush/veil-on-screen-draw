using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Veil;

internal sealed class Overlay : Window
{
    private const int MouseMoveMessage = 0x0200;
    private const int LeftDownMessage = 0x0201;
    private const int LeftUpMessage = 0x0202;
    private const int LeftDoubleClickMessage = 0x0203;
    private const int LeftButtonFlag = 0x0001;
    private static readonly Lazy<Cursor> PenCursor = new(LoadPenCursor);
    private readonly Drawing drawing;
    private readonly InkSurface surface;
    private readonly Native.Display display;
    private readonly TabletInput tablet;
    private bool clickThrough;

    public Overlay(Native.Display display, Drawing drawing, Func<Overlay, Point, int, bool, bool> begin,
        Action<Point, int> move, Action<Point, int> end, TabletSamples updateTablet)
    {
        this.display = display;
        this.drawing = drawing;
        Title = "Veil · Canvas";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Width = display.Bounds.Width / display.ScaleX;
        Height = display.Bounds.Height / display.ScaleY;
        Content = surface = new InkSurface(display.Bounds);
        tablet = new TabletInput(this, surface, begin, updateTablet);
        Stylus.SetIsPressAndHoldEnabled(this, false);
        Stylus.SetIsFlicksEnabled(this, false);
        SourceInitialized += (_, _) =>
        {
            Native.KeepFocus(this);
            Native.SetClickThrough(this, clickThrough);
            HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(CanvasMouseMessage);
        };
        DpiChanged += (_, _) => surface.UpdateTransform();
        MouseLeftButtonDown += (_, e) =>
        {
            if (tablet.OwnsContact || !IsPromoted(e)) return;
            begin(this, surface.PointToScreen(e.GetPosition(surface)), e.Timestamp, true);
            e.Handled = true;
        };
        MouseMove += (_, e) =>
        {
            if (!tablet.OwnsContact && IsPromoted(e) && e.LeftButton == MouseButtonState.Pressed)
                move(surface.PointToScreen(e.GetPosition(surface)), e.Timestamp);
        };
        MouseLeftButtonUp += (_, e) =>
        {
            if (tablet.OwnsContact || !IsPromoted(e)) return;
            end(surface.PointToScreen(e.GetPosition(surface)), e.Timestamp);
            e.Handled = true;
        };

        foreach (var stroke in drawing.Strokes) surface.Add(stroke);
        drawing.Added += surface.Add;
        drawing.Removed += surface.Remove;
        drawing.PreviewChanged += surface.SetPreview;
        drawing.LassoChanged += surface.SetLasso;
        drawing.SelectionChanged += surface.SetSelection;
        surface.SetSelection(drawing.Selection);
        Closed += (_, _) =>
        {
            drawing.Added -= surface.Add;
            drawing.Removed -= surface.Remove;
            drawing.PreviewChanged -= surface.SetPreview;
            drawing.LassoChanged -= surface.SetLasso;
            drawing.SelectionChanged -= surface.SetSelection;
        };

        nint CanvasMouseMessage(nint window, int message, nint flags, nint position, ref bool handled)
        {
            if (clickThrough) return 0;
            if (tablet.HandlePointer(message, flags))
            {
                handled = true;
                return 0;
            }
            if (tablet.OwnsContact || Native.IsPromotedPointerMessage) return 0;
            // Button packets carry coordinates even when Windows coalesces every move in a quick stroke.
            switch (message)
            {
                case LeftDownMessage:
                case LeftDoubleClickMessage:
                    begin(this, Native.MouseMessagePosition(window, position), Native.GetMessageTime(), false);
                    break;
                case MouseMoveMessage when (flags.ToInt64() & LeftButtonFlag) != 0:
                    move(Native.MouseMessagePosition(window, position), Native.GetMessageTime());
                    break;
                case LeftUpMessage:
                    end(Native.MouseMessagePosition(window, position), Native.GetMessageTime());
                    break;
            }
            return 0;
        }
    }

    private static bool IsPromoted(MouseEventArgs e) =>
        e.StylusDevice?.TabletDevice.Type != TabletDeviceType.Stylus
            && (e.StylusDevice is not null || Native.IsPromotedPointerMessage);

    public void ReleaseTablet() => tablet.Release();

    public void Reveal(Tool tool)
    {
        SetTool(tool);
        var bounds = display.Bounds;
        Native.Place(this, bounds.Left, bounds.Top, bounds.Width, bounds.Height);
        Show();
        Native.Place(this, bounds.Left, bounds.Top, bounds.Width, bounds.Height, raise: true);
        surface.UpdateTransform();
    }

    public void SetTool(Tool tool)
    {
        clickThrough = tool == Tool.Cursor;
        Native.SetClickThrough(this, clickThrough);
        surface.SetDrawingInput(!clickThrough);
        ForceCursor = !clickThrough;
        Cursor = tool switch
        {
            Tool.Pen => PenCursor.Value,
            Tool.Eraser => Cursors.UpArrow,
            Tool.Shapes or Tool.Lasso => Cursors.Cross,
            _ => null
        };
    }

    private static Cursor LoadPenCursor()
    {
        try
        {
            using var stream = typeof(Overlay).Assembly.GetManifestResourceStream("Veil.Pen.cur");
            return stream is null ? Cursors.Arrow : new Cursor(stream, scaleWithDpi: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return Cursors.Arrow;
        }
    }

    private sealed class InkSurface : FrameworkElement
    {
        private static readonly Brush InputBrush = MakeInputBrush();
        private readonly ContainerVisual committed = new();
        private readonly DrawingVisual preview = new();
        private readonly DrawingVisual lasso = new();
        private readonly DrawingVisual selection = new();
        private static readonly Brush LassoFill = Ui.Brush(0x2853B7FF);
        private static readonly Brush LassoEdge = Ui.Brush(0xFF72C6FF);
        private static readonly Brush SelectionEdge = Ui.Brush(0xCC53B7FF);
        private readonly VisualCollection visuals;
        private readonly List<long> ids = new();
        private readonly Rect desktopBounds;
        private bool drawingInput = true;

        public InkSurface(Native.PixelRect bounds)
        {
            desktopBounds = new Rect(bounds.Left, bounds.Top, bounds.Width, bounds.Height);
            ClipToBounds = true;
            SnapsToDevicePixels = false;
            UseLayoutRounding = false;
            RenderOptions.SetEdgeMode(this, EdgeMode.Unspecified);
            visuals = new VisualCollection(this) { committed, preview, selection, lasso };
        }

        protected override int VisualChildrenCount => visuals.Count;
        protected override Visual GetVisualChild(int index) => visuals[index];

        protected override void OnRender(DrawingContext context)
        {
            if (drawingInput) context.DrawRectangle(InputBrush, null, new Rect(RenderSize));
        }

        public void SetDrawingInput(bool enabled)
        {
            if (enabled == drawingInput) return;
            drawingInput = enabled;
            IsHitTestVisible = enabled;
            InvalidateVisual();
        }

        public void UpdateTransform()
        {
            if (PresentationSource.FromVisual(this) is not HwndSource source) return;
            var origin = Native.ClientOrigin(source.Handle);
            var transform = source.CompositionTarget!.TransformFromDevice;
            transform.OffsetX = -origin.X * transform.M11;
            transform.OffsetY = -origin.Y * transform.M22;
            var matrix = new MatrixTransform(transform);
            matrix.Freeze();
            committed.Transform = matrix;
            preview.Transform = matrix;
            selection.Transform = matrix;
            lasso.Transform = matrix;
        }

        public void Add(Stroke stroke)
        {
            if (!desktopBounds.IntersectsWith(stroke.Bounds)) return;
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen()) context.DrawGeometry(null, stroke.Pen, stroke.Geometry);
            var index = ~ids.BinarySearch(stroke.Id);
            ids.Insert(index, stroke.Id);
            committed.Children.Insert(index, visual);
        }

        public void Remove(Stroke stroke)
        {
            var index = ids.BinarySearch(stroke.Id);
            if (index < 0) return;
            ids.RemoveAt(index);
            committed.Children.RemoveAt(index);
        }

        public void SetPreview(Stroke? stroke)
        {
            using var context = preview.RenderOpen();
            if (stroke is not null && desktopBounds.IntersectsWith(stroke.Bounds))
                context.DrawGeometry(null, stroke.Pen, stroke.Geometry);
        }

        public void SetLasso(Geometry? area)
        {
            using var context = lasso.RenderOpen();
            if (area is null || !desktopBounds.IntersectsWith(area.Bounds)) return;
            var width = VisualTreeHelper.GetDpi(this).DpiScaleX;
            var dash = new Pen(LassoEdge, 1.6 * width) { DashStyle = DashStyles.Dash };
            context.DrawGeometry(LassoFill, dash, area);
        }

        public void SetSelection(IReadOnlyList<Stroke> strokes)
        {
            using var context = selection.RenderOpen();
            var width = VisualTreeHelper.GetDpi(this).DpiScaleX;
            foreach (var stroke in strokes)
            {
                if (!desktopBounds.IntersectsWith(stroke.Bounds)) continue;
                var halo = stroke.Pen.Clone();
                halo.Brush = SelectionEdge;
                halo.Thickness += 4 * width;
                context.DrawGeometry(null, halo, stroke.Geometry);
                context.DrawGeometry(null, stroke.Pen, stroke.Geometry);
            }
        }

        private static Brush MakeInputBrush()
        {
            // Layered windows pass hit tests through pixels with zero alpha.
            var brush = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
            brush.Freeze();
            return brush;
        }
    }
}
