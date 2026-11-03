using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace PCustom.App.Launcher;

/// <summary>
/// A ring of slices on a canvas with a total in the middle; hovering a slice (or its legend row)
/// lights it and names it in the middle instead.
/// </summary>
internal sealed class DonutChart
{
    private const double Size = 112;
    private const double Thickness = 14;
    private const double Gap = 0.035;
    private static readonly Duration HoverSpeed = TimeSpan.FromMilliseconds(140);

    private readonly Canvas _canvas;
    private readonly TextBlock _value;
    private readonly TextBlock _caption;
    private readonly Brush _track;
    private readonly Brush _subtle;
    private readonly List<Shape> _shapes = new();
    private IReadOnlyList<UsageSliceVm> _slices = Array.Empty<UsageSliceVm>();
    private string _total = "";
    private string _totalCaption = "";

    public DonutChart(Canvas canvas, TextBlock value, TextBlock caption, Brush track, Brush subtle)
    {
        _canvas = canvas;
        _value = value;
        _caption = caption;
        _track = track;
        _subtle = subtle;
    }

    public bool Owns(UsageSliceVm slice) => _slices.Contains(slice);

    public void Show(IReadOnlyList<UsageSliceVm> slices, string total, string caption)
    {
        _slices = slices;
        _total = total;
        _totalCaption = caption;
        Draw();
        Focus(null);
    }

    public void Focus(UsageSliceVm? slice)
    {
        var index = slice is null ? -1 : IndexOf(slice);
        for (var i = 0; i < _shapes.Count; i++)
        {
            var shape = _shapes[i];
            shape.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(index < 0 || i == index ? 1 : 0.25, HoverSpeed));
            shape.BeginAnimation(Shape.StrokeThicknessProperty,
                new DoubleAnimation(i == index ? Thickness + 4 : Thickness, HoverSpeed));
        }
        if (index < 0)
        {
            _value.Text = _total;
            _caption.Text = _totalCaption;
            _caption.Foreground = _subtle;
            return;
        }
        _value.Text = slice!.Detail;
        _caption.Text = slice.Name.Length > 14 ? slice.Name[..13] + "…" : slice.Name;
        _caption.Foreground = slice.Brush;
    }

    private int IndexOf(UsageSliceVm slice)
    {
        for (var i = 0; i < _slices.Count; i++)
            if (ReferenceEquals(_slices[i], slice)) return i;
        return -1;
    }

    private void Draw()
    {
        _canvas.Children.Clear();
        _shapes.Clear();
        var radius = (Size - Thickness) / 2;
        var center = new Point(Size / 2, Size / 2);
        _canvas.Children.Add(Ring(_track));
        var total = _slices.Sum(s => (double)s.Tokens);
        if (total <= 0) return;
        var angle = -Math.PI / 2;
        foreach (var slice in _slices)
        {
            Shape shape;
            var sweep = 2 * Math.PI * slice.Tokens / total;
            if (_slices.Count == 1)
            {
                shape = Ring(slice.Brush);
            }
            else
            {
                // A thin gap between slices, unless the slice is too small to keep one.
                var trim = Math.Min(Gap, sweep / 4);
                var from = angle + trim / 2;
                var to = angle + sweep - trim / 2;
                var figure = new PathFigure { StartPoint = PointAt(center, radius, from) };
                figure.Segments.Add(new ArcSegment(PointAt(center, radius, to), new Size(radius, radius), 0,
                    to - from > Math.PI, SweepDirection.Clockwise, true));
                shape = new Path { Data = new PathGeometry(new[] { figure }), Stroke = slice.Brush, StrokeThickness = Thickness };
            }
            var hovered = slice;
            shape.MouseEnter += (_, _) => Focus(hovered);
            shape.MouseLeave += (_, _) => Focus(null);
            _canvas.Children.Add(shape);
            _shapes.Add(shape);
            angle += sweep;
        }
    }

    private static Ellipse Ring(Brush stroke) => new()
    {
        Width = Size - Thickness, Height = Size - Thickness, StrokeThickness = Thickness,
        Stroke = stroke, Margin = new Thickness(Thickness / 2),
    };

    private static Point PointAt(Point center, double radius, double angle) =>
        new(center.X + radius * Math.Cos(angle), center.Y + radius * Math.Sin(angle));
}
