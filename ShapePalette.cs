using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Veil;

internal sealed class ShapePalette(Ui ui)
{
    private sealed record Category(string Name, (Shape Shape, string Label)[] Items);

    private static readonly Category[] Categories =
    [
        new("Basics",
        [
            (Shape.Line, "Line"), (Shape.Arrow, "Arrow"), (Shape.Angle, "Angle"),
            (Shape.Rectangle, "Rectangle"), (Shape.Circle, "Circle"), (Shape.Ellipse, "Ellipse"),
            (Shape.Triangle, "Triangle")
        ]),
        new("Triangles",
        [
            (Shape.Triangle, "Isosceles triangle"), (Shape.RightTriangle, "Right-angled triangle"),
            (Shape.EquilateralTriangle, "Equilateral triangle"), (Shape.ScaleneTriangle, "Scalene triangle")
        ]),
        new("Polygons",
        [
            (Shape.Square, "Square"), (Shape.Rectangle, "Rectangle"), (Shape.Parallelogram, "Parallelogram"),
            (Shape.Rhombus, "Rhombus"), (Shape.Trapezium, "Trapezium"), (Shape.Kite, "Kite"),
            (Shape.Pentagon, "Pentagon"), (Shape.Hexagon, "Hexagon"), (Shape.Octagon, "Octagon")
        ]),
        new("Circles",
        [
            (Shape.Circle, "Circle"), (Shape.Semicircle, "Semicircle"), (Shape.Ellipse, "Ellipse"),
            (Shape.Arc, "Arc"), (Shape.Sector, "Sector"), (Shape.CircularSegment, "Circular segment"),
            (Shape.Chord, "Chord"), (Shape.Tangent, "Tangent"), (Shape.Secant, "Secant"),
            (Shape.Radius, "Radius"), (Shape.Diameter, "Diameter")
        ]),
        new("Solids",
        [
            (Shape.Cube, "Cube"), (Shape.Cuboid, "Cuboid"), (Shape.Cylinder, "Cylinder"), (Shape.Cone, "Cone"),
            (Shape.Sphere, "Sphere"), (Shape.Hemisphere, "Hemisphere"), (Shape.Frustum, "Frustum")
        ])
    ];

    private static readonly IReadOnlyDictionary<Shape, Geometry> Icons =
        Enum.GetValues<Shape>().ToDictionary(shape => shape, ShapeGeometry.Icon);
    private int categoryIndex;

    public FrameworkElement Build(Shape current, int arcDegrees, Action<Shape> select, Action<int> selectDegrees)
    {
        var layout = new StackPanel { Width = 260 };
        var tabs = new UniformGrid { Rows = 1 };
        var items = new UniformGrid { Columns = 7, Margin = new Thickness(0, 2, 0, 0) };
        var angles = new UniformGrid { Rows = 1, Margin = new Thickness(0, 3, 0, 0) };
        layout.Children.Add(tabs);
        layout.Children.Add(new Border { Height = 1, Background = ui.Outline, Margin = new Thickness(5, 3, 5, 1) });
        layout.Children.Add(items);
        layout.Children.Add(angles);

        for (var index = 0; index < Categories.Length; index++)
        {
            var tab = TextButton(Categories[index].Name, 51);
            var selectedIndex = index;
            tab.Click += (_, _) =>
            {
                categoryIndex = selectedIndex;
                RenderCategory();
            };
            tabs.Children.Add(tab);
        }

        foreach (var degrees in new[] { 60, 90, 120, 180, 270 })
        {
            var button = TextButton($"{degrees}°", 48);
            button.ToolTip = $"Set arc, sector, and segment to {degrees}°";
            button.Tag = degrees;
            button.Click += (_, _) =>
            {
                arcDegrees = degrees;
                selectDegrees(degrees);
                MarkAngle();
            };
            angles.Children.Add(button);
        }

        RenderCategory();
        MarkAngle();
        return layout;

        void RenderCategory()
        {
            var family = Categories[categoryIndex];
            for (var index = 0; index < tabs.Children.Count; index++)
                Mark((Button)tabs.Children[index], index == categoryIndex);
            items.Children.Clear();
            foreach (var (shape, label) in family.Items)
            {
                var button = ui.IconButton(label, Icons[shape], 34, 29);
                Mark(button, shape == current);
                button.Click += (_, _) => select(shape);
                items.Children.Add(button);
            }
            angles.Visibility = family.Name == "Circles" ? Visibility.Visible : Visibility.Collapsed;
        }

        void MarkAngle()
        {
            foreach (Button button in angles.Children) Mark(button, (int)button.Tag == arcDegrees);
        }
    }

    private Button TextButton(string label, double width)
    {
        var button = ui.CreateButton(label, width, 24);
        button.Content = label;
        button.FontSize = 11;
        button.ToolTip = null;
        return button;
    }

    private void Mark(Button button, bool selected)
    {
        button.Background = selected ? ui.Selected : Brushes.Transparent;
        AutomationProperties.SetItemStatus(button, selected ? "Selected" : "");
    }
}
