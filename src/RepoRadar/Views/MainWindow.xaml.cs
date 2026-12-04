using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using RepoRadar.Services;
using RepoRadar.ViewModels;

namespace RepoRadar.Views;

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
        // Only a double click on a repository row (not on a chevron or the empty area) opens it.
        if (e.OriginalSource is DependencyObject d && FindItem(d) is { DataContext: RepoRow row })
        {
            _vm.OpenCommand.Execute(row.Item);
            e.Handled = true;
        }
    }

    private void OnListKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _vm.SelectedItem is { } item)
        {
            _vm.OpenCommand.Execute(item);
            e.Handled = true;
        }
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
