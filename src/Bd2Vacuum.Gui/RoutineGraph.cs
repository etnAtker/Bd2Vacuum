using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Microsoft.Msagl.Core.Geometry.Curves;
using Microsoft.Msagl.Core.Layout;
using Microsoft.Msagl.Layout.Layered;
using GPoint = Microsoft.Msagl.Core.Geometry.Point;

namespace Bd2Vacuum.Gui;

public sealed class RoutineGraph : Control
{
    public static readonly StyledProperty<RoutineDefinition?> DefinitionProperty =
        AvaloniaProperty.Register<RoutineGraph, RoutineDefinition?>(nameof(Definition));
    public static readonly StyledProperty<string?> CurrentStateProperty =
        AvaloniaProperty.Register<RoutineGraph, string?>(nameof(CurrentState));
    private readonly List<GraphNode> nodes = [];
    private readonly List<GraphEdge> edges = [];
    private Size graphSize = new(600, 400);
    private static readonly IBrush Ink = Brush.Parse("#233D35"), Accent = Brush.Parse("#0F766E");
    private static readonly Pen EdgePen = new(Brush.Parse("#9AAFA6"), 1.5);
    private static readonly Pen NodePen = new(Brush.Parse("#C8D8D0"), 1.2);
    private static readonly Pen ActivePen = new(Accent, 2.5);
    public RoutineDefinition? Definition { get => GetValue(DefinitionProperty); set => SetValue(DefinitionProperty, value); }
    public string? CurrentState { get => GetValue(CurrentStateProperty); set => SetValue(CurrentStateProperty, value); }
    public int NodeCount => nodes.Count;
    public int EdgeCount => edges.Count;
    public bool HasCurrentState => nodes.Any(node => node.Id == CurrentState);

    static RoutineGraph() => AffectsRender<RoutineGraph>(CurrentStateProperty);
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != DefinitionProperty) return;
        LayoutGraph(); InvalidateMeasure(); InvalidateVisual();
    }
    protected override Size MeasureOverride(Size availableSize) => graphSize;
    private void LayoutGraph()
    {
        nodes.Clear(); edges.Clear();
        if (Definition == null) return;
        var graph = new GeometryGraph();
        var byId = new Dictionary<string, Node>(StringComparer.Ordinal);
        foreach (var state in Definition.States.Values)
        {
            var node = new Node(CurveFactory.CreateRectangle(196, 62, new GPoint())) { UserData = state.Id };
            byId.Add(state.Id, node); graph.Nodes.Add(node);
        }
        var links = Definition.States.Values.SelectMany(state => state.Transitions
            .Where(transition => transition.To != state.Id).Select(transition => (From: state.Id, transition.To))).Distinct();
        foreach (var link in links)
        {
            var edge = new Edge(byId[link.From], byId[link.To]);
            edge.EdgeGeometry.TargetArrowhead = new Arrowhead { Length = 9 };
            graph.Edges.Add(edge);
        }
        var settings = new SugiyamaLayoutSettings { LayerSeparation = 48, NodeSeparation = 28 };
        new LayeredLayout(graph, settings).Run();
        var bounds = graph.BoundingBox;
        graphSize = new(bounds.Width + 56, bounds.Height + 56);
        Point Position(GPoint point) => new(point.X - bounds.Left + 28, bounds.Top - point.Y + 28);
        foreach (var state in Definition.States.Values)
        {
            var rect = byId[state.Id].BoundingBox;
            var topLeft = Position(new GPoint(rect.Left, rect.Top));
            nodes.Add(new(state.Id, new(topLeft.X, topLeft.Y, rect.Width, rect.Height),
                Title(state.Name, Ink), Title(state.Name, Brushes.White)));
        }
        foreach (var edge in graph.Edges)
        {
            var curve = edge.Curve;
            var path = new StreamGeometry();
            using (var context = path.Open())
            {
                context.BeginFigure(Position(curve.Start), false);
                var count = Math.Clamp((int)(curve.Length / 7), 12, 160);
                for (var index = 1; index <= count; index++)
                    context.LineTo(Position(curve[curve.ParStart + (curve.ParEnd - curve.ParStart) * index / count]));
                context.EndFigure(false);
            }
            var tip = Position(edge.EdgeGeometry.TargetArrowhead.TipPosition);
            var end = Position(curve.End);
            var direction = new Vector(tip.X - end.X, tip.Y - end.Y);
            if (direction.Length < 0.01) direction = new Vector(0, 1);
            direction /= direction.Length;
            var normal = new Vector(-direction.Y, direction.X);
            var arrow = new StreamGeometry();
            using (var context = arrow.Open())
            {
                context.BeginFigure(tip, true);
                context.LineTo(tip - direction * 9 + normal * 4);
                context.LineTo(tip - direction * 9 - normal * 4);
                context.EndFigure(true);
            }
            edges.Add(new(path, arrow));
        }
    }
    private static FormattedText Title(string text, IBrush brush) => new(text, CultureInfo.CurrentCulture,
        FlowDirection.LeftToRight, new Typeface("Microsoft YaHei UI", FontStyle.Normal, FontWeight.Medium), 14, brush)
        { MaxTextWidth = 176, MaxTextHeight = 44, TextAlignment = TextAlignment.Center, Trimming = TextTrimming.CharacterEllipsis };

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        foreach (var edge in edges)
        {
            context.DrawGeometry(null, EdgePen, edge.Path);
            context.DrawGeometry(EdgePen.Brush, null, edge.Arrow);
        }
        foreach (var node in nodes)
        {
            var active = node.Id == CurrentState;
            var fill = active ? Accent : Brushes.White;
            context.DrawRectangle(fill, active ? ActivePen : NodePen, node.Bounds, 10, 10);
            var title = active ? node.ActiveTitle : node.Title;
            context.DrawText(title, new Point(node.Bounds.X + 10, node.Bounds.Center.Y - title.Height / 2));
        }
    }
    private sealed record GraphNode(string Id, Rect Bounds, FormattedText Title, FormattedText ActiveTitle);
    private sealed record GraphEdge(Geometry Path, Geometry Arrow);
}
