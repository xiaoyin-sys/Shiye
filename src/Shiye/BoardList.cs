using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Shiye.Core;
using static Shiye.Ui;

namespace Shiye;

// Keep the application panel intact while reordering the sidebar, including its search text.
internal sealed class BoardList : Grid
{
    const double HeightPerRow = 44, Gap = 5, ScrollZone = 28;
    readonly StackPanel rows = new();
    readonly ScrollViewer scroll;
    readonly Func<string, int, bool> save;
    readonly DispatcherTimer autoScroll = new() { Interval = TimeSpan.FromMilliseconds(35) };
    Button? source;
    Brush? originalBackground;
    Point start, pointer;
    double initialOffset, pitch;
    int from, target;
    bool dragging;

    internal BoardList(Func<string, int, bool> save)
    {
        this.save = save;
        scroll = new ScrollViewer { Content = rows, CanContentScroll = false }.Place(this);
        autoScroll.Tick += (_, _) =>
        {
            double shift = pointer.Y < ScrollZone ? -12 : pointer.Y > ActualHeight - ScrollZone ? 12 : 0;
            if (shift != 0) scroll.ScrollToVerticalOffset(scroll.VerticalOffset + shift);
        };
        scroll.ScrollChanged += (_, _) => { if (dragging) Track(pointer); };
        Unloaded += (_, _) => Cancel();
    }

    internal void AddBoard(Button row, Board board, bool active, bool sortable)
    {
        row.Tag = board;
        row.Height = HeightPerRow;
        row.Margin = new(0, 0, 0, Gap);
        row.Place(rows);
        if (active) row.Loaded += (_, _) => row.BringIntoView();
        if (!sortable) return;

        var top = new MenuItem { Header = "移到最上方" };
        var up = new MenuItem { Header = "上移" };
        var down = new MenuItem { Header = "下移" };
        top.Click += (_, _) => Move(row, 0);
        up.Click += (_, _) => Move(row, rows.Children.IndexOf(row) - 1);
        down.Click += (_, _) => Move(row, rows.Children.IndexOf(row) + 1);
        var menu = row.ContextMenu;
        menu.Items.Add(new Separator());
        menu.Items.Add(top);
        menu.Items.Add(up);
        menu.Items.Add(down);
        menu.Opened += (_, _) =>
        {
            int index = rows.Children.IndexOf(row);
            top.IsEnabled = up.IsEnabled = index > 0;
            down.IsEnabled = index < rows.Children.Count - 1;
        };

        // Button captures the mouse on press. Leave its normal click behavior alone
        // until the pointer has crossed the Windows drag threshold.
        row.PreviewMouseLeftButtonDown += (_, e) => Press(row, e.GetPosition(this));
        row.PreviewMouseMove += (_, e) =>
        {
            if (source != row || !row.IsMouseCaptured || e.LeftButton != MouseButtonState.Pressed) return;
            Track(e.GetPosition(this));
            e.Handled = dragging;
        };
        row.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (source != row || !dragging) return;
            e.Handled = true;
            Release(e.GetPosition(this));
        };
        row.LostMouseCapture += (_, _) => { if (source == row) Cancel(); };
    }

    internal void Press(Button row, Point location)
    {
        if (rows.Children.Count < 2) return;
        source = row;
        start = location;
        initialOffset = scroll.VerticalOffset;
        // Use the measured spacing so display scaling doesn't accumulate rounding
        // errors when the pointer moves through a long, scrolled list.
        pitch = VisualTreeHelper.GetOffset(rows.Children[1]).Y - VisualTreeHelper.GetOffset(rows.Children[0]).Y;
        if (pitch <= 0) pitch = HeightPerRow + Gap;
        from = target = rows.Children.IndexOf(row);
    }

    internal void Track(Point location)
    {
        if (source == null) return;
        if (!dragging)
        {
            if (Math.Abs(location.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            dragging = true;
            Panel.SetZIndex(source, 1);
            originalBackground = source.Background;
            source.Background = Paint("#F6F5FF");
            source.Effect = Shadow(10, 3, .16);
            source.BorderBrush = Paint(Accent);
            ToolTipService.SetIsEnabled(source, false);
            ForceCursor = true;
        }
        pointer = location;
        bool inside = new Rect(RenderSize).Contains(location);
        Cursor = inside ? Cursors.SizeNS : Cursors.No;
        autoScroll.IsEnabled = inside && scroll.ScrollableHeight > 0 &&
            (pointer.Y < ScrollZone || pointer.Y > ActualHeight - ScrollZone);

        // A row under the pointer is the final position in either direction.
        // Preview with transforms only. SQLite and the actual list change on drop.
        int next = inside ? Math.Clamp((int)((location.Y + scroll.VerticalOffset) / pitch), 0, rows.Children.Count - 1) : -1;
        if (next != target)
        {
            target = next;
            for (int i = 0; i < rows.Children.Count; i++)
            {
                if (i == from) continue;
                int shift = target >= 0 && i >= target && i < from ? 1 : i > from && i <= target ? -1 : 0;
                rows.Children[i].RenderTransform = shift == 0 ? Transform.Identity : new TranslateTransform(0, shift * pitch);
            }
        }
        double y = location.Y - start.Y + scroll.VerticalOffset - initialOffset;
        double delta = inside ? Math.Clamp(y, -from * pitch, (rows.Children.Count - 1 - from) * pitch) : 0;
        source.RenderTransform = new TranslateTransform(0, delta);
    }

    internal void Release(Point location)
    {
        if (source == null) return;
        var row = source;
        if (dragging) Track(location);
        int destination = target;
        Cancel(restoreScroll: destination < 0);
        Move(row, destination);
    }

    internal void Cancel(bool restoreScroll = true)
    {
        if (source == null) return;
        var row = source;
        source = null;
        if (!dragging) return;
        dragging = false;
        autoScroll.Stop();
        if (restoreScroll) scroll.ScrollToVerticalOffset(initialOffset);
        ForceCursor = false;
        Cursor = null;
        foreach (UIElement item in rows.Children) item.RenderTransform = Transform.Identity;
        row.ClearValue(Panel.ZIndexProperty);
        row.ClearValue(EffectProperty);
        row.ClearValue(Control.BorderBrushProperty);
        row.Background = originalBackground;
        originalBackground = null;
        ToolTipService.SetIsEnabled(row, true);
        if (row.IsMouseCaptured) row.ReleaseMouseCapture();
    }

    void Move(Button row, int destination)
    {
        if (destination < 0 || destination >= rows.Children.Count || rows.Children.IndexOf(row) == destination) return;
        if (!save(((Board)row.Tag).Id, destination)) return;
        rows.Children.Remove(row);
        rows.Children.Insert(destination, row);
        rows.UpdateLayout();
        row.BringIntoView();
    }
}
