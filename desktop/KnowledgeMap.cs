using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

internal sealed class KnowledgeMap
{
    private const double CardWidth = 144;
    private const double CardHeight = 42;
    private static readonly Brush HierarchyInk = new SolidColorBrush(Color.FromRgb(113, 121, 137));
    private static readonly Brush LinkInk = new SolidColorBrush(Color.FromRgb(106, 187, 191));
    private static readonly Brush SelectionInk = new SolidColorBrush(Color.FromRgb(230, 174, 112));
    private static readonly Brush[] TopicInk = new[]
    {
        "#C2A879", "#A9B896", "#8EC1B9", "#ADABD9", "#C89A95", "#A0B5D2"
    }.Select(value => (Brush)new BrushConverter().ConvertFromString(value)).ToArray();

    private readonly KnowledgeCatalog catalog;
    private readonly Canvas canvas;
    private readonly ScrollViewer viewport;
    private readonly Action<string> selectNode;
    private readonly Dictionary<string, Brush> topic = new Dictionary<string, Brush>(StringComparer.Ordinal);
    private readonly Dictionary<string, Place> places = new Dictionary<string, Place>(StringComparer.Ordinal);
    private readonly ScaleTransform scale = new ScaleTransform(1, 1);
    private KnowledgeNode selection;
    private bool autoFit = true;
    private bool showingLibraryGraph;
    private Point? dragPoint;
    private MouseButton dragButton;
    private Vector dragOffset;

    public KnowledgeMap(KnowledgeCatalog catalog, Canvas canvas, ScrollViewer viewport, Action<string> selectNode)
    {
        this.catalog = catalog;
        this.canvas = canvas;
        this.viewport = viewport;
        this.selectNode = selectNode;
        int colorIndex = 0;
        foreach (var root in catalog.Children(""))
        {
            Brush color = TopicInk[colorIndex++ % TopicInk.Length];
            AssignColor(root, color);
        }
        canvas.LayoutTransform = scale;
        viewport.SizeChanged += (sender, e) => { if (autoFit) Fit(); };
        viewport.PreviewMouseWheel += (sender, e) =>
        {
            Zoom(e.Delta > 0 ? 1.18 : 1 / 1.18);
            e.Handled = true;
        };
        viewport.PreviewMouseDown += StartPan;
        viewport.PreviewMouseMove += MovePan;
        viewport.PreviewMouseUp += (sender, e) =>
        {
            if (!dragPoint.HasValue || e.ChangedButton != dragButton) return;
            viewport.ReleaseMouseCapture();
            e.Handled = true;
        };
        viewport.LostMouseCapture += (sender, e) =>
        {
            dragPoint = null;
            viewport.Cursor = null;
        };
    }

    public void Show(KnowledgeNode selected, bool graph, bool all)
    {
        bool keepPosition = showingLibraryGraph && graph && all;
        bool keepFocus = canvas.IsKeyboardFocusWithin;
        showingLibraryGraph = graph && all;
        selection = selected;
        canvas.Children.Clear();
        places.Clear();
        if (graph)
        {
            if (all) LayoutLibraryGraph();
            else LayoutNodeGraph(selected);
            DrawGraphLinks();
        }
        else LayoutTree(selected, all);

        foreach (var place in places.Values) DrawNode(place);
        if (showingLibraryGraph && places[selected.Id].Dot) LabelSelection(places[selected.Id]);
        if (!keepPosition) Fit();
        if (keepFocus)
        {
            var activeButton = canvas.Children.OfType<Button>().SingleOrDefault(button => (string)button.Tag == selected.Id);
            if (activeButton != null) activeButton.Focus();
        }
    }

    public void Fit()
    {
        autoFit = true;
        if (viewport.ActualWidth <= 22 || viewport.ActualHeight <= 22 || canvas.Width <= 0 || canvas.Height <= 0) return;
        double fit = Math.Min((viewport.ActualWidth - 18) / canvas.Width, (viewport.ActualHeight - 18) / canvas.Height);
        SetZoom(Math.Max(.25, Math.Min(fit, 1.28)));
        viewport.ScrollToHome();
    }

    public void Zoom(double multiplier)
    {
        autoFit = false;
        double next = Math.Max(.25, Math.Min(scale.ScaleX * multiplier, 2.5));
        double ratio = next / scale.ScaleX;
        double width = viewport.ViewportWidth;
        double height = viewport.ViewportHeight;
        double x = (viewport.HorizontalOffset + width / 2) * ratio - width / 2;
        double y = (viewport.VerticalOffset + height / 2) * ratio - height / 2;
        SetZoom(next);
        viewport.ScrollToHorizontalOffset(Math.Max(0, x));
        viewport.ScrollToVerticalOffset(Math.Max(0, y));
    }

    private void SetZoom(double value)
    {
        scale.ScaleX = value;
        scale.ScaleY = value;
    }

    private void StartPan(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle && (e.ChangedButton != MouseButton.Left || e.OriginalSource != canvas)) return;
        if (viewport.ScrollableWidth <= 0 && viewport.ScrollableHeight <= 0) return;
        if (!viewport.CaptureMouse()) return;
        dragButton = e.ChangedButton;
        dragPoint = e.GetPosition(viewport);
        dragOffset = new Vector(viewport.HorizontalOffset, viewport.VerticalOffset);
        viewport.Cursor = Cursors.ScrollAll;
        e.Handled = true;
    }

    private void MovePan(object sender, MouseEventArgs e)
    {
        if (!dragPoint.HasValue) return;
        Vector movement = e.GetPosition(viewport) - dragPoint.Value;
        viewport.ScrollToHorizontalOffset(dragOffset.X - movement.X);
        viewport.ScrollToVerticalOffset(dragOffset.Y - movement.Y);
    }

    private void AssignColor(KnowledgeNode node, Brush color)
    {
        topic.Add(node.Id, color);
        foreach (var child in catalog.Children(node.Id)) AssignColor(child, color);
    }

    private void LayoutTree(KnowledgeNode selected, bool all)
    {
        var ancestors = catalog.Ancestors(selected).ToArray();
        var expandedPath = new HashSet<string>(ancestors.Select(node => node.Id), StringComparer.Ordinal) { selected.Id };
        var branch = all ? null : ancestors.LastOrDefault() ?? selected;
        int row = 0;
        int deepest = 0;
        LayoutBranch(branch, 0, all, expandedPath, ref row, ref deepest);
        canvas.Width = 58 + CardWidth + deepest * 198;
        canvas.Height = Math.Max(192, 66 + (row - 1) * 62 + CardHeight);
    }

    private Place LayoutBranch(KnowledgeNode node, int depth, bool all, HashSet<string> expandedPath, ref int row, ref int deepest)
    {
        var children = new List<Place>();
        if (node == null || !all || expandedPath.Contains(node.Id))
        {
            foreach (var child in catalog.Children(node == null ? "" : node.Id))
                children.Add(LayoutBranch(child, depth + 1, all, expandedPath, ref row, ref deepest));
        }
        double y = children.Count == 0 ? 54 + row++ * 62 : (children[0].Center.Y + children[children.Count - 1].Center.Y) / 2;
        var place = new Place(node, new Point(29 + CardWidth / 2 + depth * 198, y), CardWidth, CardHeight);
        deepest = Math.Max(depth, deepest);
        if (node == null) DrawNode(place);
        else places.Add(node.Id, place);

        if (children.Count > 0)
        {
            double start = place.Bounds.Right;
            double end = children[0].Bounds.Left;
            double joint = start + (end - start) / 2;
            DrawLine(new Point(start, y), new Point(joint, y), false, false);
            DrawLine(new Point(joint, children[0].Center.Y), new Point(joint, children[children.Count - 1].Center.Y), false, false);
            foreach (var child in children)
                DrawLine(new Point(joint, child.Center.Y), new Point(end, child.Center.Y), false, child.Node == selection);
        }
        return place;
    }

    private void LayoutLibraryGraph()
    {
        canvas.Width = 940;
        canvas.Height = 635;
        var center = new Point(canvas.Width / 2, canvas.Height / 2);
        var roots = catalog.Children("").ToArray();
        for (int i = 0; i < roots.Length; i++)
        {
            double phase = -Math.PI / 2 + i * Math.PI * 2 / roots.Length;
            Point core = RingPoint(center, 300, 199, phase);
            var root = roots[i];
            places.Add(root.Id, new Place(root, core, 122, 36));
            var descendants = Descendants(root).ToArray();
            for (int j = 0; j < descendants.Length; j++)
            {
                double angle = phase + j * Math.PI * 2 / Math.Max(1, descendants.Length);
                var child = descendants[j];
                double size = child == selection ? 23 : 17;
                places.Add(child.Id, new Place(child, RingPoint(core, 101, 79, angle), size, size, true));
            }
        }
    }

    private IEnumerable<KnowledgeNode> Descendants(KnowledgeNode root)
    {
        foreach (var item in catalog.Children(root.Id))
        {
            yield return item;
            foreach (var descendant in Descendants(item)) yield return descendant;
        }
    }

    private void LayoutNodeGraph(KnowledgeNode selected)
    {
        var items = catalog.Ancestors(selected).Take(1).Concat(catalog.Children(selected.Id))
            .Concat(catalog.RelatedTo(selected)).Distinct().ToArray();
        double radiusX = Math.Max(items.Length <= 4 ? 190 : 225, items.Length * 25);
        double radiusY = Math.Max(items.Length <= 4 ? 108 : 155, items.Length * 17);
        canvas.Width = radiusX * 2 + 188;
        canvas.Height = radiusY * 2 + 108;
        var center = new Point(canvas.Width / 2, canvas.Height / 2);
        places.Add(selected.Id, new Place(selected, center, 164, 49));
        for (int i = 0; i < items.Length; i++)
        {
            double angle = -Math.PI / 2 + i * 2 * Math.PI / items.Length;
            var node = items[i];
            places.Add(node.Id, new Place(node, RingPoint(center, radiusX, radiusY, angle), CardWidth, CardHeight));
        }
    }

    private void DrawGraphLinks()
    {
        foreach (var source in places.Values)
        {
            Place parent;
            if (places.TryGetValue(source.Node.Parent ?? "", out parent)) DrawGraphLink(parent, source, false);
        }
        foreach (var source in places.Values)
        {
            foreach (var linkedId in source.Node.Related ?? new string[0])
            {
                Place target;
                if (!places.TryGetValue(linkedId, out target) || source == target) continue;
                bool reciprocal = (target.Node.Related ?? new string[0]).Contains(source.Node.Id);
                if (reciprocal && String.CompareOrdinal(source.Node.Id, target.Node.Id) > 0) continue;
                DrawGraphLink(source, target, true);
            }
        }
    }

    private void DrawGraphLink(Place source, Place target, bool related)
    {
        Point from = source.AnchorToward(target.Center);
        Point to = target.AnchorToward(source.Center);
        DrawLine(from, to, related, source.Node == selection || target.Node == selection);
    }

    private void DrawLine(Point start, Point end, bool related, bool highlighted)
    {
        if (start == end) return;
        var line = new Line
        {
            X1 = start.X, Y1 = start.Y, X2 = end.X, Y2 = end.Y,
            Stroke = related ? LinkInk : highlighted ? SelectionInk : HierarchyInk,
            StrokeThickness = highlighted ? 1.8 : 1.35,
            Opacity = highlighted ? 1 : .66,
            IsHitTestVisible = false
        };
        if (related) line.StrokeDashArray = new DoubleCollection { 4, 3 };
        canvas.Children.Add(line);
    }

    private void DrawNode(Place place)
    {
        string title = place.Node == null ? "个人知识库" : place.Node.Title;
        bool selected = place.Node == selection;
        Brush color = place.Node == null ? SelectionInk : topic[place.Node.Id];
        FrameworkElement view;
        var content = new TextBlock
        {
            Text = title, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
            FontSize = 13.5, FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (place.Node == null)
        {
            view = new Border
            {
                Child = content, CornerRadius = new CornerRadius(5), Background = Brushes.Transparent,
                BorderBrush = SelectionInk, BorderThickness = new Thickness(1), Padding = new Thickness(6, 2, 6, 2),
                IsHitTestVisible = false
            };
        }
        else
        {
            var button = new Button
            {
                Content = place.Dot ? null : content, ToolTip = title, Padding = new Thickness(place.Dot ? 0 : 5),
                MinHeight = 0, BorderThickness = new Thickness(selected ? 2 : 1),
                BorderBrush = selected ? SelectionInk : color,
                Background = place.Dot ? color : (Brush)canvas.FindResource(selected ? "MapSelected" : "MapTile"),
                Style = (Style)canvas.FindResource(place.Dot ? "MapDot" : "MapNode"),
                Tag = place.Node.Id
            };
            AutomationProperties.SetName(button, title);
            button.Click += (sender, e) => selectNode((string)((Button)sender).Tag);
            view = button;
        }
        view.Width = place.Width;
        view.Height = place.Height;
        Canvas.SetLeft(view, place.Bounds.Left);
        Canvas.SetTop(view, place.Bounds.Top);
        Panel.SetZIndex(view, selected ? 3 : 2);
        canvas.Children.Add(view);
    }

    private void LabelSelection(Place place)
    {
        var label = new Border
        {
            Background = (Brush)canvas.FindResource("MapSelected"), BorderBrush = SelectionInk, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4), Padding = new Thickness(7, 3, 7, 3), IsHitTestVisible = false,
            Child = new TextBlock { Text = place.Node.Title, FontSize = 13, Foreground = (Brush)canvas.FindResource("Ink") }
        };
        label.Measure(new Size(Double.PositiveInfinity, Double.PositiveInfinity));
        double left = Math.Min(canvas.Width - label.DesiredSize.Width - 3, Math.Max(3, place.Center.X - label.DesiredSize.Width / 2));
        double top = place.Bounds.Top - label.DesiredSize.Height - 6;
        Canvas.SetLeft(label, left);
        Canvas.SetTop(label, top >= 4 ? top : place.Bounds.Bottom + 6);
        Panel.SetZIndex(label, 4);
        canvas.Children.Add(label);
    }

    private static Point RingPoint(Point center, double radiusX, double radiusY, double angle)
    {
        return new Point(center.X + radiusX * Math.Cos(angle), center.Y + radiusY * Math.Sin(angle));
    }

    private sealed class Place
    {
        public readonly KnowledgeNode Node;
        public readonly Point Center;
        public readonly double Width;
        public readonly double Height;
        public readonly bool Dot;
        public Rect Bounds { get { return new Rect(Center.X - Width / 2, Center.Y - Height / 2, Width, Height); } }

        public Place(KnowledgeNode node, Point center, double width, double height, bool dot = false)
        {
            Node = node; Center = center; Width = width; Height = height; Dot = dot;
        }

        public Point AnchorToward(Point target)
        {
            Vector direction = target - Center;
            double factor = Math.Max(Math.Abs(direction.X) / (Width / 2), Math.Abs(direction.Y) / (Height / 2));
            return factor > 0 ? Center + direction / factor : Center;
        }
    }
}
