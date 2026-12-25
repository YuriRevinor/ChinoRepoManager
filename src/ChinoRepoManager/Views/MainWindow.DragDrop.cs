using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ChinoRepoManager.ViewModels;

namespace ChinoRepoManager.Views;

/// <summary>
/// Dragging onto the side bar's tags: repositories of the list (sets their tag), folders from outside (adds
/// them with that tag) and tags themselves (see MainWindow.TagDrag.cs).
/// Only folders use the system's drag and drop. Inside the window the mouse is followed directly, which keeps
/// the normal cursor and moves things without delay.
/// </summary>
public partial class MainWindow
{
    private sealed record RepoDrag(ListBox List, IReadOnlyList<RepoItem> Items);
    private sealed record TagDrag(NavEntry Entry, string Path);

    /// <summary>What the left button went down on, until it is released or a drag starts.</summary>
    private sealed record Press(ListBox List, object Entry, Point At, bool Deferred);

    private Press? _press;
    private object? _dragged;
    private NavEntry? _dropTarget;
    private string? _unfoldTag;
    private readonly DispatcherTimer _unfoldTimer = new() { Interval = TimeSpan.FromMilliseconds(700) };

    private void HookDragging()
    {
        PreviewMouseMove += (_, e) =>
        {
            if (_dragged is null) return;
            e.Handled = true;
            if (e.LeftButton == MouseButtonState.Pressed) DragTo(e.GetPosition(this));
            else EndDrag(drop: false);
        };
        PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (_dragged is null) return;
            e.Handled = true;
            DragTo(e.GetPosition(this));
            EndDrag(drop: true);
        };
        PreviewKeyDown += (_, e) =>
        {
            if (_dragged is null) return;
            e.Handled = true; // nothing else while dragging
            if (e.Key == Key.Escape) EndDrag(drop: false);
        };
        PreviewMouseWheel += (_, e) =>
        {
            if (_dragged is null) return;
            e.Handled = true;
            ScrollTags(-e.Delta / 3.0);
            DragTo(e.GetPosition(this));
        };
        // Another window came to the front, for example.
        LostMouseCapture += (_, _) =>
        {
            if (_dragged is not null && Mouse.Captured != this) EndDrag(drop: false);
        };
        // The list of tags was rebuilt under a dragged tag, for example by a refresh that ended.
        _vm.TagNav.CollectionChanged += (_, _) =>
        {
            if (_dragged is TagDrag) EndDrag(drop: false);
        };
    }

    // ------------------------------------------------------------ starting a drag

    private void OnListMouseDown(object sender, MouseButtonEventArgs e)
    {
        _press = null;
        if (sender is not ListBox list || e.OriginalSource is not DependencyObject d ||
            FindItem(d) is not { DataContext: RepoRow row } item) return;
        // On one of several selected rows the list would select just that one; wait for the release, as this
        // may be the start of dragging all of them.
        var defer = e.ClickCount == 1 && Keyboard.Modifiers == ModifierKeys.None && item.IsSelected && list.SelectedItems.Count > 1;
        _press = new Press(list, row, e.GetPosition(this), defer);
        if (!defer) return;
        item.Focus();
        e.Handled = true;
    }

    private void OnListMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_press is { Deferred: true, Entry: RepoRow row, List: var list })
        {
            list.UnselectAll();
            list.SelectedItem = row;
        }
        _press = null;
    }

    private void OnTagMouseDown(object sender, MouseButtonEventArgs e)
    {
        _press = null;
        if (sender is not ListBox list || e.OriginalSource is not DependencyObject d ||
            FindItem(d) is not { DataContext: NavEntry { IsTag: true } entry }) return;
        // Selected on release, so dragging a tag does not change what the list shows.
        _press = new Press(list, entry, e.GetPosition(this), true);
        e.Handled = true;
    }

    private void OnTagMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_press is { Entry: NavEntry entry } && e.OriginalSource is DependencyObject d &&
            FindItem(d) is { } item && item.DataContext == entry)
        {
            _vm.SelectedTag = entry;
            item.Focus();
        }
        _press = null;
    }

    private void OnDragSourceMouseMove(object sender, MouseEventArgs e)
    {
        if (_press is not { } press) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            _press = null; // released somewhere else
            return;
        }
        var at = e.GetPosition(this);
        if (Math.Abs(at.X - press.At.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(at.Y - press.At.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        _press = null;
        e.Handled = true;
        // Taken from the list, which would go on selecting the rows passed over.
        if (!Mouse.Capture(this)) return;
        BeginDrag(press);
        DragTo(at);
    }

    // ------------------------------------------------------------ while dragging

    private void BeginDrag(Press press)
    {
        if (press.Entry is RepoRow row)
        {
            var selected = press.List.SelectedItems.OfType<RepoRow>().ToList();
            var items = selected.Contains(row) ? selected.Select(r => r.Item).Distinct().ToList() : [row.Item];
            _dragged = new RepoDrag(press.List, items);
            var at = TranslatePoint(press.At, DragLayer);
            ShowGhost(press.At, new Point(at.X + 14, at.Y + 12), null,
                items.Count == 1 ? items[0].Name : Localization.Loc.F("DragRepos", items.Count));
        }
        else if (press.Entry is NavEntry { TagName: { } path } entry)
        {
            _dragged = new TagDrag(entry, path);
            BeginTagDrag(entry, press.At);
        }
    }

    private void DragTo(Point mouse)
    {
        MoveGhost(mouse);
        if (_dragged is TagDrag tag)
            UpdateTagSlot(tag, mouse);
        else
            ShowDropTarget(RepoTargetOf(TagList.InputHitTest(TranslatePoint(mouse, TagList)) as DependencyObject));
    }

    private void EndDrag(bool drop)
    {
        var dragged = _dragged;
        var target = _dropTarget;
        _dragged = null; // first, as giving up the mouse calls back
        if (Mouse.Captured == this) Mouse.Capture(null);
        ShowDropTarget(null);
        if (dragged is TagDrag tag)
        {
            _ = EndTagDragAsync(tag, drop);
            return;
        }
        if (dragged is not RepoDrag repos) return;
        drop &= target is not null;
        HideGhost(back: !drop);
        if (drop) KeepSelection(repos.List, repos.Items, () => _vm.SetRepoTag(repos.Items, target!.TagName));
    }

    // ------------------------------------------------------------ targets of repositories and folders

    /// <summary>The tag or "untagged" entry an element of the side bar belongs to; null when it is none.</summary>
    private NavEntry? RepoTargetOf(DependencyObject? d)
    {
        // Unlike FindItem, this goes on through buttons: the fold area is a button.
        ListBoxItem? item = null;
        while (d is not null && d != TagList)
        {
            item ??= d as ListBoxItem;
            d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return d is not null && item?.DataContext is NavEntry { Kind: NavKind.Tag or NavKind.Untagged } entry ? entry : null;
    }

    private bool HasFolders(DragEventArgs e) => e.Data.GetDataPresent(DataFormats.FileDrop) && _vm.IsIdle;

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var folders = HasFolders(e);
        ShowDropTarget(folders ? RepoTargetOf(e.OriginalSource as DependencyObject) : null);
        // Folders may be dropped anywhere; without a tag they are added as before.
        e.Effects = folders ? DragDropEffects.Link : DragDropEffects.None;
    }

    // Raised between the elements of the window too (the next drag-over marks the entry again), but also when a
    // drag from outside is cancelled over a tag.
    private void OnDragLeave(object sender, DragEventArgs e) => ShowDropTarget(null);

    private void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var target = RepoTargetOf(e.OriginalSource as DependencyObject);
        var paths = HasFolders(e) ? e.Data.GetData(DataFormats.FileDrop) as string[] : null;
        // Told to the source, which by default would hear every effect it allows, "move" included.
        e.Effects = paths is not null ? DragDropEffects.Link : DragDropEffects.None;
        ShowDropTarget(null);
        // After the drop has returned, as the source waits until then.
        if (paths is { Length: > 0 }) Dispatcher.BeginInvoke(() => _vm.AddReposAsync(paths, target));
    }

    /// <summary>Marks the entry a drop would go to, and unfolds a folded tag after staying on it for a moment.</summary>
    private void ShowDropTarget(NavEntry? entry)
    {
        if (_dropTarget != entry)
        {
            if (_dropTarget is not null) _dropTarget.IsDropTarget = false;
            _dropTarget = entry;
            if (entry is not null) entry.IsDropTarget = true;
        }
        // A dragged tag goes behind the folded ones, so there is nothing to unfold for it.
        var unfold = _dragged is not TagDrag && entry is { HasChildren: true, IsExpanded: false } ? entry.TagName : null;
        if (unfold == _unfoldTag) return;
        _unfoldTag = unfold;
        _unfoldTimer.Stop();
        if (unfold is not null) _unfoldTimer.Start();
    }

    private void OnUnfoldTimer(object? sender, EventArgs e)
    {
        _unfoldTimer.Stop();
        if (_unfoldTag is not { } top) return;
        _vm.UnfoldTag(top);
    }
}
