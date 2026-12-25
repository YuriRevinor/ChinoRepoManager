using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ChinoRepoManager.Core.Config;
using ChinoRepoManager.ViewModels;

namespace ChinoRepoManager.Views;

/// <summary>
/// Dragging a tag in the side bar. The mouse in the left half of the list makes it a top-level tag, in the right
/// half a second-level one; the height decides where among them. The list stays as it is meanwhile; a line
/// shows where the tag would go.
/// </summary>
public partial class MainWindow
{
    /// <summary>
    /// A place for the dragged tag: under <paramref name="Parent"/> (null: top-level), in front of
    /// <paramref name="Before"/> (null: last). The line is drawn above the row <paramref name="Index"/>.
    /// </summary>
    private sealed record TagSlot(int Index, string? Parent, string? Before);

    private const double ChildIndent = 18; // of second-level tags, see NavTemplate

    private TagSlot? _slot;                  // null: it stays where it is
    private List<NavEntry> _dragRows = [];   // the dragged tag and its visible second-level tags
    private double _pitch;                   // height of a row with its margins

    private ListBoxItem? TagItem(NavEntry entry) => TagList.ItemContainerGenerator.ContainerFromItem(entry) as ListBoxItem;

    private void BeginTagDrag(NavEntry entry, Point grab)
    {
        // What an earlier drag still animates.
        foreach (var e in _vm.TagNav)
        {
            e.IsDragged = false;
            TagItem(e)?.ClearValue(RenderTransformProperty);
        }

        var item = TagItem(entry);
        _pitch = item is null ? 0 : item.ActualHeight + item.Margin.Top + item.Margin.Bottom;
        ShowGhost(grab, TagPlace(entry) ?? TranslatePoint(grab, DragLayer), entry.Brush, entry.Title,
            item is null ? null : new Size(Math.Max(0, item.ActualWidth - entry.Level * ChildIndent), item.ActualHeight));
        _dragRows = _vm.TagNav.Where(n => n == entry ||
            (entry.Level == 0 && n.IsTag && n.Level == 1 && TagPath.Comparer.Equals(TagPath.Top(n.TagName!), entry.TagName))).ToList();
        _slot = null;
        foreach (var e in _dragRows) e.IsDragged = true;
    }

    /// <summary>Works out where the tag would go with the mouse here, and shows it.</summary>
    private void UpdateTagSlot(TagDrag drag, Point mouse)
    {
        if (_pitch <= 0 || FirstRowTop() is not { } top) return;
        var at = TranslatePoint(mouse, TagList);
        var inside = at.X > -40 && at.X < TagList.ActualWidth + 40 && at.Y > -40 && at.Y < TagList.ActualHeight + 40;
        // A click with an unsteady hand must not change the level, whichever half it was in.
        var moved = Math.Abs(mouse.X - _grab.X) >= 16 || Math.Abs(mouse.Y - _grab.Y) >= _pitch / 2;
        // The middle of the frame, not the mouse, is what the user lines up with the entries.
        var middle = (GhostMove.Y + DragGhost.ActualHeight / 2 + DragLayer.TranslatePoint(default, TagList).Y - top) / _pitch;
        _slot = !inside || !moved ? null
            : at.X < TagList.ActualWidth / 2 ? TopLevelSlot(drag, middle)
            : SecondLevelSlot(drag, middle);

        // Dropping on a tag of the same name merges the two: mark that one.
        ShowDropTarget(_slot is { } s && TagMove.Plan(_vm.Config, drag.Path, s.Parent) is [{ Merges: true, To: var to }, ..]
            ? _vm.TagNav.FirstOrDefault(n => TagPath.Comparer.Equals(n.TagName, to))
            : null);
        ShowLine(top);
    }

    /// <summary>The nearest place between two top-level tags, each with its second-level tags.</summary>
    /// <param name="middle">Height in rows from the top of the list.</param>
    private TagSlot? TopLevelSlot(TagDrag drag, double middle)
    {
        if (!_vm.Config.CustomTagOrder) return DefaultSlot(drag, null);
        var rows = _vm.TagNav;
        var index = Enumerable.Range(0, rows.Count).Where(i => rows[i] is { IsTag: true, Level: 0 })
            .Append(TagsEnd).MinBy(i => Math.Abs(middle - i));
        // Right before or behind itself nothing would change.
        var own = rows.IndexOf(drag.Entry);
        if (drag.Entry.Level == 0 && (index == own || index == own + _dragRows.Count)) return null;
        return new TagSlot(index, null, index == TagsEnd ? null : rows[index].TagName);
    }

    /// <summary>The nearest place between two rows, under the top-level tag above it.</summary>
    private TagSlot? SecondLevelSlot(TagDrag drag, double middle)
    {
        var rows = _vm.TagNav;
        var first = rows.TakeWhile(n => !n.IsTag).Count();
        // Above the first tag there is none to go under: behind that one, then.
        var index = Math.Clamp((int)Math.Round(middle), Math.Min(first + 1, TagsEnd), TagsEnd);
        var own = rows.IndexOf(drag.Entry);
        if (drag.Entry.Level == 0 && index > own && index <= own + _dragRows.Count) index = own; // not under itself
        var above = rows.Take(index).LastOrDefault(n => n.IsTag && !_dragRows.Contains(n));
        if (above is null) return null;

        var parent = TagPath.Top(above.TagName!);
        if (!_vm.Config.CustomTagOrder) return DefaultSlot(drag, parent);
        if (drag.Entry.Level == 1 && TagPath.Comparer.Equals(TagPath.Top(drag.Path), parent) && index - own is 0 or 1) return null;
        var next = rows.Skip(index).FirstOrDefault(n => !_dragRows.Contains(n));
        var before = next is { IsTag: true, Level: 1 } && TagPath.IsAtOrUnder(next.TagName!, parent) ? next.TagName : null;
        return new TagSlot(index, parent, before);
    }

    /// <summary>Index behind the last tag.</summary>
    private int TagsEnd => _vm.TagNav.IndexOf(_vm.TagNav.LastOrDefault(n => n.IsTag)!) + 1;

    /// <summary>With the default order a tag cannot be put anywhere among its siblings; this is where it will be.</summary>
    private TagSlot? DefaultSlot(TagDrag drag, string? parent)
    {
        if (!TagMove.CanMove(_vm.Config, drag.Path, parent)) return null;
        var rows = _vm.TagNav;
        var own = Defined(drag.Path);
        var index = parent is null
            ? Enumerable.Range(0, rows.Count).FirstOrDefault(i => rows[i] is { IsTag: true, Level: 0 } n && Defined(n.TagName!) > own, TagsEnd)
            : rows.TakeWhile(n => !TagPath.Comparer.Equals(n.TagName, parent)).Count() + 1;
        while (parent is not null && rows.ElementAtOrDefault(index) is { IsTag: true, Level: 1, TagName: { } sibling } && Defined(sibling) < own) index++;
        return new TagSlot(index, parent, null);

        int Defined(string path) => _vm.Config.Tags.FindIndex(t => TagPath.Comparer.Equals(t.Path, path));
    }

    private async Task EndTagDragAsync(TagDrag drag, bool drop)
    {
        DropLine.Visibility = Visibility.Collapsed;
        var rows = _dragRows;
        if (drop && _slot is { } slot)
        {
            var from = new Point(GhostMove.X, GhostMove.Y);
            HideGhost(back: false);
            if (await MoveTagAnimatedAsync(drag.Path, slot, from)) return;
            foreach (var e in rows) e.IsDragged = false; // cancelled
            return;
        }
        var run = _ghostRun;
        HideGhost(back: true, () =>
        {
            if (run != _ghostRun) return; // the next drag has begun
            foreach (var e in rows) e.IsDragged = false;
        });
    }

    /// <summary>Top of the first row in TagList, also when it is scrolled out of view.</summary>
    private double? FirstRowTop()
    {
        for (var i = 0; i < _vm.TagNav.Count; i++)
            if (TagItem(_vm.TagNav[i]) is { IsVisible: true } item)
                return item.TranslatePoint(default, TagList).Y - item.Margin.Top - i * _pitch;
        return null;
    }

    /// <summary>The line between the rows, as far right as the level the tag would get.</summary>
    private void ShowLine(double firstRowTop)
    {
        var y = _slot is null ? -1 : firstRowTop + _slot.Index * _pitch;
        if (_slot is null || y < 0 || y > TagList.ActualHeight)
        {
            DropLine.Visibility = Visibility.Collapsed;
            return;
        }
        var indent = _slot.Parent is null ? 0 : ChildIndent + 10;
        var corner = TagList.TranslatePoint(new Point(indent, y - DropLine.Height / 2), DragLayer);
        DropLine.Width = Math.Max(0, TagList.ActualWidth - indent);
        LineMove.X = corner.X;
        if (LineMove.Y.Equals(corner.Y) && DropLine.IsVisible) return;
        // Slides from the place it was at, or appears where it is needed.
        var slide = DropLine.IsVisible && SystemParameters.ClientAreaAnimation;
        if (!slide)
        {
            LineMove.BeginAnimation(TranslateTransform.YProperty, null);
            LineMove.Y = corner.Y;
        }
        else if (!_lineTo.Equals(corner.Y))
        {
            Animate(LineMove, TranslateTransform.YProperty, LineMove.Y, corner.Y, 90);
        }
        _lineTo = corner.Y;
        DropLine.Visibility = Visibility.Visible;
    }

    private double _lineTo;

    private void ScrollTags(double by)
    {
        if (Part<ScrollViewer>(TagList) is not { } view) return;
        view.ScrollToVerticalOffset(view.VerticalOffset + by);
        TagList.UpdateLayout();
    }

    // ------------------------------------------------------------ after the drop

    /// <summary>Moves the tag; it slides from where it was dropped into its place.</summary>
    private async Task<bool> MoveTagAnimatedAsync(string path, TagSlot slot, Point from)
    {
        // Entries are made anew by the move; the tag paths tell which one was which.
        var places = new Dictionary<string, Point>();
        foreach (var entry in _vm.TagNav)
            if (TagItem(entry) is { } item) places[entry.Key] = item.TranslatePoint(default, TagList);
        var steps = TagMove.Plan(_vm.Config, path, slot.Parent);
        if (!await _vm.MoveTagAsync(path, slot.Parent, slot.Before)) return false;

        var moved = steps.Count == 0 ? [path] : steps.Select(s => s.To).ToHashSet(TagPath.Comparer);
        TagList.UpdateLayout();
        foreach (var entry in _vm.TagNav)
        {
            if (TagItem(entry) is not { } item) continue;
            item.ClearValue(RenderTransformProperty); // containers may be reused
            if (!SystemParameters.ClientAreaAnimation) continue;
            Vector offset;
            var isMoved = entry.TagName is { } name && moved.Contains(name);
            if (isMoved && TagPlace(entry) is { } place) offset = from - place;
            else if (places.TryGetValue(entry.Key, out var old)) offset = old - item.TranslatePoint(default, TagList);
            else continue;
            if (offset.Length < 0.5) continue;
            var slide = new TranslateTransform();
            item.RenderTransform = slide;
            if (isMoved) Panel.SetZIndex(item, 1);
            Animate(slide, TranslateTransform.XProperty, offset.X, 0, SlideTime);
            Animate(slide, TranslateTransform.YProperty, offset.Y, 0, SlideTime, () =>
            {
                item.ClearValue(Panel.ZIndexProperty);
                if (item.RenderTransform == slide) item.ClearValue(RenderTransformProperty);
            });
        }
        return true;
    }

    /// <summary>Where the ghost has to be to cover a tag's entry.</summary>
    private Point? TagPlace(NavEntry entry) =>
        TagItem(entry)?.TranslatePoint(new Point(entry.Level * ChildIndent, 0), DragLayer);

    private static T? Part<T>(DependencyObject parent, string? name = null) where T : FrameworkElement
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T e && (name is null || e.Name == name)) return e;
            if (Part<T>(child, name) is { } found) return found;
        }
        return null;
    }
}
