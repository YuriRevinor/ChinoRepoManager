using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ChinoRepoManager.Core.Config;
using ChinoRepoManager.ViewModels;

namespace ChinoRepoManager.Views;

/// <summary>
/// Dragging onto the side bar's tags: repositories of the list (sets their tag), folders from outside (adds
/// them with that tag) and tags themselves (moves them to another level).
/// </summary>
public partial class MainWindow
{
    // Only marks the data as ours; what is dragged is in _dragged. Other programs do not know the format.
    private const string DragFormat = "ChinoRepoManager.Drag";

    private sealed record RepoDrag(ListBox List, IReadOnlyList<RepoItem> Items);
    private sealed record TagDrag(string Path);

    /// <summary>What the left button went down on, until it is released or a drag starts.</summary>
    private sealed record Press(ListBox List, object Entry, Point At, bool Deferred);

    private Press? _press;
    private object? _dragged;
    private NavEntry? _dropTarget;
    private string? _unfoldTag;
    private readonly DispatcherTimer _unfoldTimer = new() { Interval = TimeSpan.FromMilliseconds(700) };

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
        var moved = e.GetPosition(this) - press.At;
        if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        _press = null;
        if (press.Entry is RepoRow row)
        {
            var selected = press.List.SelectedItems.OfType<RepoRow>().ToList();
            _dragged = new RepoDrag(press.List,
                selected.Contains(row) ? selected.Select(r => r.Item).Distinct().ToList() : [row.Item]);
        }
        else if (press.Entry is NavEntry { TagName: { } tag })
        {
            _dragged = new TagDrag(tag);
        }
        if (_dragged is null) return;

        e.Handled = true;
        press.List.ReleaseMouseCapture(); // or the list goes on selecting the rows passed over
        try
        {
            DragDrop.DoDragDrop(press.List, new DataObject(DragFormat, "1"), DragDropEffects.Move);
        }
        finally
        {
            _dragged = null;
            ShowDropTarget(null);
        }
    }

    // ------------------------------------------------------------ over the window

    /// <summary>The side bar entry something would be dropped on; null when it is not one that takes it.</summary>
    private NavEntry? DropTargetOf(DragEventArgs e)
    {
        // Unlike FindItem, this goes on through buttons: the fold area is a button.
        var d = e.OriginalSource as DependencyObject;
        ListBoxItem? item = null;
        while (d is not null && d != TagList)
        {
            item ??= d as ListBoxItem;
            d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        if (d is null) return null;
        // The empty space below the tags stands for "All".
        var entry = item is null ? _vm.TagNav.FirstOrDefault(n => n.Kind == NavKind.AllTags) : item.DataContext as NavEntry;
        return _dragged switch
        {
            TagDrag { Path: var path } => entry switch
            {
                { Kind: NavKind.AllTags } when TagMove.CanMove(_vm.Config, path, null) => entry,
                { Kind: NavKind.Tag, TagName: { } parent } when TagMove.CanMove(_vm.Config, path, parent) => entry,
                _ => null,
            },
            _ => entry?.Kind is NavKind.Tag or NavKind.Untagged ? entry : null,
        };
    }

    private bool HasFolders(DragEventArgs e) =>
        _dragged is null && e.Data.GetDataPresent(DataFormats.FileDrop) && _vm.IsIdle;

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var folders = HasFolders(e);
        var target = _dragged is not null || folders ? DropTargetOf(e) : null;
        ShowDropTarget(target);
        // Folders may be dropped anywhere; without a tag they are added as before.
        e.Effects = folders ? DragDropEffects.Link : target is not null ? DragDropEffects.Move : DragDropEffects.None;
    }

    // Raised between the elements of the window too (the next drag-over marks the entry again), but also when a
    // drag from outside is cancelled over a tag.
    private void OnDragLeave(object sender, DragEventArgs e) => ShowDropTarget(null);

    private void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var target = DropTargetOf(e);
        var paths = HasFolders(e) ? e.Data.GetData(DataFormats.FileDrop) as string[] : null;
        var dragged = _dragged;
        // Told to the source, which by default would hear every effect it allows, "move" included.
        e.Effects = paths is not null ? DragDropEffects.Link : dragged is not null && target is not null ? DragDropEffects.Move : DragDropEffects.None;
        ShowDropTarget(null);
        // After the drop has returned: these may ask something, and the drag source waits until then.
        Dispatcher.BeginInvoke(async () =>
        {
            if (paths is { Length: > 0 })
                await _vm.AddReposAsync(paths, target);
            else if (target is null)
                return;
            else if (dragged is RepoDrag repos)
                KeepSelection(repos.List, repos.Items, () => _vm.SetRepoTag(repos.Items, target.TagName));
            else if (dragged is TagDrag tag)
                await _vm.MoveTagAsync(tag.Path, target.TagName);
        });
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
        // A dragged tag only goes to top-level tags, so there is nothing to unfold for it.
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
