using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Shiye.Core;
using static Shiye.Ui;

namespace Shiye;

internal sealed class AppDragging
{
    readonly Grid root;
    readonly Action<AppEntry, AppEntry> reorder;
    readonly Action<AppEntry, Board> move;
    // Filtering replaces cards. The drag controller must not keep the old visual trees alive.
    readonly ConditionalWeakTable<FrameworkElement, object> targets = new();
    readonly DispatcherTimer autoScroll = new() { Interval = TimeSpan.FromMilliseconds(35) };
    ScrollViewer? apps, viewport;
    Button? boardAnchor, source;
    Point start, pointer;
    double scrollStep;
    Feedback? feedback;
    object? destination;
    internal bool IsDragging => feedback != null;

    public AppDragging(Grid root, Action<AppEntry, AppEntry> reorder, Action<AppEntry, Board> move)
    {
        this.root = root;
        this.reorder = reorder;
        this.move = move;
        autoScroll.Tick += (_, _) => Scroll(scrollStep);
        root.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) =>
        {
            if (IsDragging) Track(pointer);
        }));
        root.PreviewMouseMove += (_, e) =>
        {
            if (source == null || !source.IsMouseCaptured) return;
            if (e.LeftButton != MouseButtonState.Pressed) { Cancel(); return; }
            Track(e.GetPosition(root));
            e.Handled = IsDragging;
        };
        root.PreviewMouseWheel += (_, e) =>
        {
            if (!IsDragging) return;
            e.Handled = true;
            Track(e.GetPosition(root));
            Scroll(-e.Delta * .6);
        };
        root.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (!IsDragging) return; // Let Button finish an ordinary click.
            e.Handled = true;
            Release(e.GetPosition(root));
        };
        root.IsVisibleChanged += (_, _) => { if (!root.IsVisible) Cancel(); };
        root.IsEnabledChanged += (_, _) => { if (!root.IsEnabled) Cancel(); };
        root.Unloaded += (_, _) => Cancel();
    }

    public void Watch(ScrollViewer scroll) => apps = scroll;

    public void AddBoard(Button button, Board board)
    {
        boardAnchor ??= button;
        targets.Add(button, board);
    }

    public void AddApp(FrameworkElement container, Button openButton, AppEntry app)
    {
        targets.Add(container, app);
        openButton.Tag = app;
        // The open button already captures on press. Do not intercept its click until
        // the system drag threshold is crossed. The adjacent edit button stays independent.
        openButton.PreviewMouseLeftButtonDown += (_, e) => Press(openButton, e.GetPosition(root));
        openButton.LostMouseCapture += (_, _) => { if (source == openButton) Cancel(); };
        openButton.Unloaded += (_, _) => { if (source == openButton) Cancel(); };
    }

    internal void Press(Button button, Point location)
    {
        Cancel();
        if (button.Tag is not AppEntry || !root.IsAncestorOf(button)) return;
        source = button;
        start = location;
    }

    Rect Bounds(FrameworkElement element) => new(element.TranslatePoint(new Point(), root), element.RenderSize);

    ScrollViewer? ScrollAt(Point location)
    {
        if (apps is { IsVisible: true } && Bounds(apps).Contains(location)) return apps;
        for (DependencyObject? node = boardAnchor; node != null && node != root; node = VisualTreeHelper.GetParent(node))
            if (node is ScrollViewer viewer && viewer.IsVisible && Bounds(viewer).Contains(location)) return viewer;
        return null;
    }

    void Scroll(double shift)
    {
        if (viewport == null) return;
        viewport.ScrollToVerticalOffset(Math.Clamp(viewport.VerticalOffset + shift, 0, viewport.ScrollableHeight));
    }

    void UpdateScroll()
    {
        viewport = ScrollAt(pointer);
        scrollStep = 0;
        if (viewport is { ScrollableHeight: > 0 })
        {
            var rect = Bounds(viewport);
            if (pointer.Y < rect.Top + 28 && viewport.VerticalOffset > 0) scrollStep = -14;
            else if (pointer.Y > rect.Bottom - 28 && viewport.VerticalOffset < viewport.ScrollableHeight) scrollStep = 14;
        }
        autoScroll.IsEnabled = scrollStep != 0;
    }

    internal void Track(Point location)
    {
        if (source?.Tag is not AppEntry app) return;
        if (feedback == null)
        {
            if (Math.Abs(location.X - start.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(location.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            ToolTipService.SetIsEnabled(source, false);
            feedback = new Feedback(root, app);
            root.ForceCursor = true;
        }
        pointer = location;
        UpdateScroll();
        destination = null;
        var bounds = Rect.Empty;
        // Hit test the underlying dashboard, even though the source still owns capture.
        for (var node = root.InputHitTest(location) as DependencyObject; node != null && node != root;
             node = node is FrameworkContentElement text ? text.Parent : VisualTreeHelper.GetParent(node))
        {
            if (node is not FrameworkElement element || !targets.TryGetValue(element, out var target)) continue;
            if (target is AppEntry other && other.Id != app.Id && other.BoardId == app.BoardId ||
                target is Board board && board.Id != app.BoardId)
            {
                destination = target;
                bounds = Bounds(element);
                if (viewport != null) bounds.Intersect(Bounds(viewport));
            }
            break;
        }
        root.Cursor = destination == null ? Cursors.No : Cursors.SizeAll;
        feedback.Show(location, bounds, destination);
    }

    internal void Release(Point location)
    {
        if (source?.Tag is not AppEntry app) return;
        if (IsDragging) Track(location);
        var target = destination;
        Cancel(); // Callbacks may replace the dashboard or open a confirmation dialog.
        if (target is AppEntry neighbor) reorder(app, neighbor);
        else if (target is Board board) move(app, board);
    }

    internal void Cancel()
    {
        var button = source;
        source = null;
        if (button == null) return;
        autoScroll.Stop();
        viewport = null;
        destination = null;
        if (feedback != null)
        {
            root.Children.Remove(feedback.Layer);
            feedback = null;
            root.ClearValue(FrameworkElement.CursorProperty);
            root.ClearValue(FrameworkElement.ForceCursorProperty);
            ToolTipService.SetIsEnabled(button, true);
        }
        if (button.IsMouseCaptured) button.ReleaseMouseCapture();
    }

    // Canvas contributes no desired size. It never alters card positions or takes mouse input.
    sealed class Feedback
    {
        const int Width = 228, Height = 58;
        readonly Grid root;
        internal readonly Canvas Layer = new() { IsHitTestVisible = false, ClipToBounds = true };
        readonly Border frame, preview;
        readonly TextBlock hint;

        public Feedback(Grid root, AppEntry app)
        {
            this.root = root;
            Grid.SetColumnSpan(Layer, root.ColumnDefinitions.Count);
            Panel.SetZIndex(Layer, 10);
            frame = Box(null, "#235546DF", 9).Place(Layer);
            frame.BorderThickness = new(2);
            frame.BorderBrush = Paint(Accent);
            var content = Columns(36, -1);
            Art.Tile(app.Icon, 34).Cell(content, 0);
            var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center }.Gap(9).Cell(content, 1);
            Text(app.Name, 14, Ink, true).Place(labels);
            hint = Text("", 12, Accent).Place(labels, 3);
            preview = Box(content, "#FAFFFFFF", 12).Place(Layer);
            preview.Width = Width; preview.Height = Height;
            preview.Padding = new(11, 0, 11, 0);
            preview.BorderBrush = Paint("#B9B4FA");
            preview.BorderThickness = new(1);
            preview.Effect = Shadow(16, 4, .2);
            Layer.Place(root);
        }

        public void Show(Point point, Rect bounds, object? target)
        {
            frame.Visibility = bounds.IsEmpty ? Visibility.Hidden : Visibility.Visible;
            if (!bounds.IsEmpty)
            {
                frame.Width = bounds.Width; frame.Height = bounds.Height;
                Canvas.SetLeft(frame, bounds.Left);
                Canvas.SetTop(frame, bounds.Top);
            }
            hint.Text = target switch
            {
                Board board => $"移到「{board.Name}」",
                AppEntry => "松开后排到此位置",
                _ => "拖到其他应用或工作台"
            };
            double x = point.X + Width + 20 > root.ActualWidth ? point.X - Width - 14 : point.X + 14;
            double y = point.Y + Height + 20 > root.ActualHeight ? point.Y - Height - 14 : point.Y + 14;
            Canvas.SetLeft(preview, Math.Clamp(x, 0, Math.Max(0, root.ActualWidth - Width)));
            Canvas.SetTop(preview, Math.Clamp(y, 0, Math.Max(0, root.ActualHeight - Height)));
        }
    }
}
