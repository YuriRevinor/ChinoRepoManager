using System.Windows;
using RepoRadar.Services;
using RepoRadar.ViewModels;

namespace RepoRadar.Views;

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

    private void OnSave(object sender, RoutedEventArgs e)
    {
        if (!_vm.Apply(out var rescan, out var gitChanged)) return;
        _main.ApplySettings(rescan, gitChanged);
        DialogResult = true;
    }
}
