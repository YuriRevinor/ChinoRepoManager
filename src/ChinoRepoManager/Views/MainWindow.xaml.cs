using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ChinoRepoManager.Core.Config;
using ChinoRepoManager.Localization;
using ChinoRepoManager.Services;
using ChinoRepoManager.ViewModels;

namespace ChinoRepoManager.Views;

public partial class MainWindow
{
    private readonly MainViewModel _vm;

    public MainWindow(MainViewModel vm)
    {
        _vm = vm;
        DataContext = vm;
        InitializeComponent();
        ThemeService.Attach(this);
        RestoreLayout();
        PreviewKeyDown += OnPreviewKeyDown;
        // Preview events, so the search box does not take dropped folders as text.
        PreviewDragOver += OnDragOver;
        PreviewDragEnter += OnDragOver;
        PreviewDrop += OnDrop;
        Closing += OnClosing;
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) && _vm.IsIdle ? DragDropEffects.Link : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths || paths.Length == 0) return;
        await _vm.AddReposAsync(paths);
    }

    private void RestoreLayout()
    {
        var ui = _vm.Config.Ui;
        Width = Math.Max(MinWidth, ui.Width);
        Height = Math.Max(MinHeight, ui.Height);
        if (!double.IsNaN(ui.Left) && !double.IsNaN(ui.Top))
        {
            // Only restore a position that is still on a screen.
            var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
                SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            if (screen.IntersectsWith(new Rect(ui.Left, ui.Top, Width, Height)))
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = ui.Left;
                Top = ui.Top;
            }
        }
        if (ui.Maximized) WindowState = WindowState.Maximized;
        DetailColumn.Width = new GridLength(Math.Clamp(ui.DetailWidth, DetailColumn.MinWidth, DetailColumn.MaxWidth));
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        var ui = _vm.Config.Ui;
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        ui.Left = bounds.Left;
        ui.Top = bounds.Top;
        ui.Width = bounds.Width;
        ui.Height = bounds.Height;
        ui.Maximized = WindowState == WindowState.Maximized;
        ui.DetailWidth = DetailColumn.ActualWidth;
        _vm.RememberNavSelection();
        _vm.SaveConfig();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && SearchBox.IsKeyboardFocusWithin && _vm.SearchText.Length > 0)
        {
            _vm.SearchText = "";
            e.Handled = true;
        }
    }

    private void OnListDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Only a double click on a repository row (not on a chevron or the empty area) runs the configured action.
        if (e.OriginalSource is DependencyObject d && FindItem(d) is { DataContext: RepoRow row })
        {
            _vm.ActivateCommand.Execute(row.Item);
            e.Handled = true;
        }
    }

    private void OnListKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _vm.SelectedItem is { } item)
        {
            _vm.ActivateCommand.Execute(item);
            e.Handled = true;
        }
        else if (e.Key == Key.F2 && _vm.SelectedItem is { } renamed)
        {
            _vm.RenameRepoCommand.Execute(renamed);
            e.Handled = true;
        }
    }

    private const string RemoteItemTag = "RemotePage";

    /// <summary>
    /// Puts "open in browser" entries for the clicked repository's remotes that have a web page before "Copy path": one entry
    /// each for origin and the remotes its push settings name, the other remotes in a sub menu.
    /// </summary>
    private void BuildRemoteItems(ContextMenu menu, RepoItem item)
    {
        foreach (var old in menu.Items.OfType<MenuItem>().Where(m => Equals(m.Tag, RemoteItemTag)).ToList())
            menu.Items.Remove(old);
        if (menu.Items.OfType<MenuItem>().FirstOrDefault(m => Equals(m.Tag, "CopyPathItem")) is not { } anchor) return;

        var (pinned, others) = RemotePage.Split(item.Status?.RemotePages, _vm.Config.FindRepo(item.Path));
        var entries = pinned.Select(p => RemoteItem(Loc.F("MenuOpenRemote", p.Name), p)).ToList();
        if (others.Count > 0)
        {
            var sub = new MenuItem
            {
                Header = Loc.Get(pinned.Count > 0 ? "MenuOpenOtherRemotes" : "MenuOpenRemotes"),
                Tag = RemoteItemTag, Icon = GlobeIcon(),
            };
            foreach (var page in others) sub.Items.Add(RemoteItem(page.Name, page));
            entries.Add(sub);
        }

        var at = menu.Items.IndexOf(anchor);
        foreach (var entry in entries) menu.Items.Insert(at++, entry);
    }

    private MenuItem RemoteItem(string header, RemotePage page) => new()
    {
        Header = header, Tag = RemoteItemTag, ToolTip = page.Url, Icon = GlobeIcon(),
        Command = _vm.OpenUrlCommand, CommandParameter = page.Url,
    };

    private static Wpf.Ui.Controls.SymbolIcon GlobeIcon() => new() { Symbol = Wpf.Ui.Controls.SymbolRegular.Globe24 };

    /// <summary>
    /// Rebuilds the "Tags" sub menu of a repository's context menu just before it opens. It acts on every
    /// selected repository when the clicked one is part of the selection, otherwise on the clicked one.
    /// </summary>
    private void OnRepoMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var owner = e.OriginalSource as DependencyObject;
        while (owner is not null and not FrameworkElement { ContextMenu: not null })
            owner = owner is Visual ? VisualTreeHelper.GetParent(owner) : LogicalTreeHelper.GetParent(owner);
        if (owner is not FrameworkElement { ContextMenu: { } menu, DataContext: RepoRow { Item: var clicked } }) return;
        BuildRemoteItems(menu, clicked);
        if (menu.Items.OfType<MenuItem>().FirstOrDefault(m => Equals(m.Tag, "TagsMenu")) is not { } tagsMenu) return;
        if (sender is not ListBox list) return;

        var selected = list.SelectedItems.OfType<RepoRow>().Select(r => r.Item).ToList();
        IReadOnlyList<RepoItem> targets = selected.Contains(clicked) ? selected : [clicked];
        tagsMenu.Header = targets.Count > 1 ? Loc.F("MenuTagsMany", targets.Count) : Loc.Get("MenuTags");

        // Ticking a tag keeps the menu open, so the changes are collected and saved together when it closes:
        // saving rebuilds the list, which would take the menu's owner away under it.
        var pending = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        _flushTags = () =>
        {
            if (pending.Count == 0) return;
            var changes = new Dictionary<string, bool>(pending, StringComparer.OrdinalIgnoreCase);
            pending.Clear();
            KeepSelection(list, targets, () => _vm.SetRepoTags(targets, changes));
        };
        menu.Closed -= OnRepoMenuClosed;
        menu.Closed += OnRepoMenuClosed;

        tagsMenu.Items.Clear();
        // One tick-able entry for a tag path; a top-level tag with second-level tags opens a sub menu instead,
        // whose first entry is the top-level tag itself.
        MenuItem TagEntry(string path, string text)
        {
            var chips = targets
                .Select(i => i.Tags.FirstOrDefault(t => TagPath.Comparer.Equals(t.Name, path)))
                .ToList();
            var have = chips.Count(c => c is not null);
            var brush = _vm.TagBrush(path);
            var entry = new MenuItem
            {
                Header = TagHeader(text, brush, have > 0 && have < targets.Count ? $"{have}/{targets.Count}" : null),
                IsCheckable = true,
                IsChecked = have == targets.Count,
                StaysOpenOnClick = true,
            };
            if (chips.All(c => c is { Inherited: true }))
            {
                // Comes from the scan root: shown, but changed only in the settings.
                entry.IsEnabled = false;
                entry.ToolTip = Loc.Get("TagInheritedTip");
                ToolTipService.SetShowOnDisabled(entry, true);
            }
            entry.Click += (_, _) =>
            {
                // Same rule as before: tagged everywhere -> take it off all of them, otherwise put it on all of them.
                var all = pending.TryGetValue(path, out var add) ? add : have == targets.Count;
                var next = !all;
                if (next == (have == targets.Count) && (have == 0 || have == targets.Count)) pending.Remove(path);
                else pending[path] = next;
                entry.IsChecked = next;
                entry.Header = TagHeader(text, brush, null);
            };
            return entry;
        }

        foreach (var (top, children) in _vm.Config.TagTree())
        {
            if (children.Count == 0)
            {
                tagsMenu.Items.Add(TagEntry(top.Path, top.Name));
                continue;
            }
            var used = targets.Count(i => i.TagNames.Any(n => TagPath.IsAtOrUnder(n, top.Path)));
            var sub = new MenuItem { Header = TagHeader(top.Name, _vm.TagBrush(top.Path), used > 0 ? $"{used}/{targets.Count}" : null) };
            sub.Items.Add(TagEntry(top.Path, Loc.F("TagItself", top.Name)));
            sub.Items.Add(new Separator());
            foreach (var child in children) sub.Items.Add(TagEntry(child.Path, child.Name));
            tagsMenu.Items.Add(sub);
        }
        if (tagsMenu.Items.Count > 0) tagsMenu.Items.Add(new Separator());
        var create = new MenuItem
        {
            Header = Loc.Get("MenuNewTag"),
            Icon = new Wpf.Ui.Controls.SymbolIcon { Symbol = Wpf.Ui.Controls.SymbolRegular.TagMultiple24 },
        };
        create.Click += (_, _) =>
        {
            _flushTags?.Invoke();
            KeepSelection(list, targets, () => _vm.NewTagFor(targets));
        };
        tagsMenu.Items.Add(create);
    }

    /// <summary>
    /// The tag area's menu: on a top-level tag with second-level tags, "Fold"/"Unfold" them; on any tag,
    /// "New second-level tag…" below that tag's top-level tag.
    /// </summary>
    private void OnTagNavMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is not FrameworkElement { ContextMenu: { } menu }) return;
        // Unlike FindItem, this goes on through buttons: the fold area is a button.
        var d = e.OriginalSource as DependencyObject;
        while (d is not null and not ListBoxItem)
            d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        var entry = (d as ListBoxItem)?.DataContext as NavEntry;
        if (menu.Items.OfType<MenuItem>().FirstOrDefault(m => Equals(m.Tag, "FoldTag")) is { } fold)
        {
            fold.Visibility = entry is { HasChildren: true } ? Visibility.Visible : Visibility.Collapsed;
            fold.Header = Loc.Get(entry is { IsExpanded: false } ? "MenuUnfoldTag" : "MenuFoldTag");
            fold.CommandParameter = entry;
        }
        if (menu.Items.OfType<MenuItem>().FirstOrDefault(m => Equals(m.Tag, "NewChildTag")) is not { } item) return;
        if (entry is { Kind: NavKind.Tag, TagName: { } path })
        {
            item.Header = Loc.F("MenuNewChildTag", TagPath.Top(path));
            item.CommandParameter = entry;
            item.Visibility = Visibility.Visible;
        }
        else
        {
            item.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>Saves the tag changes made in the repository menu that just closed.</summary>
    private Action? _flushTags;

    private void OnRepoMenuClosed(object sender, RoutedEventArgs e)
    {
        var flush = _flushTags;
        _flushTags = null;
        flush?.Invoke();
    }

    /// <summary>Runs a change that rebuilds the list, then selects the same repositories again.</summary>
    private void KeepSelection(ListBox list, IReadOnlyList<RepoItem> targets, Action change)
    {
        change();
        if (targets.Count < 2) return;
        foreach (var row in _vm.Rows.OfType<RepoRow>())
            if (targets.Contains(row.Item) && !list.SelectedItems.Contains(row))
                list.SelectedItems.Add(row);
    }

    private StackPanel TagHeader(string name, Brush brush, string? count)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Width = 9, Height = 9, Fill = brush, Margin = new Thickness(0, 1, 8, 0), VerticalAlignment = VerticalAlignment.Center,
        });
        panel.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
        if (count is not null)
            panel.Children.Add(new TextBlock
            {
                Text = count, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)FindResource("TextFillColorTertiaryBrush"),
            });
        return panel;
    }

    private static ListBoxItem? FindItem(DependencyObject? d)
    {
        while (d is not null and not ListBoxItem)
        {
            if (d is ButtonBase) return null;
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return d as ListBoxItem;
    }

    private void OnSettingsClick(object sender, RoutedEventArgs e)
    {
        var window = new SettingsWindow(_vm) { Owner = this };
        window.ShowDialog();
    }
}
