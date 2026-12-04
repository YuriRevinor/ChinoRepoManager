using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ChinoRepoManager.Localization;
using ChinoRepoManager.Services;
using ChinoRepoManager.ViewModels;

namespace ChinoRepoManager.Views;

public partial class SettingsWindow
{
    private readonly MainViewModel _main;
    private readonly SettingsViewModel _vm;

    public SettingsWindow(MainViewModel main)
    {
        _main = main;
        _vm = new SettingsViewModel(main.Config);
        DataContext = _vm;
        InitializeComponent();
        ThemeService.Attach(this);
    }

    /// <summary>Drops down the top-level tags the ticked tags can be moved under.</summary>
    private void OnMoveUnderClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement button) return;
        var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom };
        foreach (var top in _vm.TopTags)
        {
            var dot = new System.Windows.Shapes.Ellipse
            {
                Width = 9, Height = 9,
                Fill = Palette.Make(top.Color),
            };
            menu.Items.Add(new MenuItem
            {
                Header = top.Name, Icon = dot,
                Command = _vm.MoveCheckedUnderCommand, CommandParameter = top,
            });
        }
        if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = Loc.Get("NoTopTags"), IsEnabled = false });
        menu.IsOpen = true;
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        if (!_vm.Apply(out var rescan, out var gitChanged)) return;
        _main.ApplySettings(rescan, gitChanged);
        DialogResult = true;
    }
}
