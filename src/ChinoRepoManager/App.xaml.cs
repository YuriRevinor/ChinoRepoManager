using System.Windows;
using System.Windows.Threading;
using ChinoRepoManager.Localization;
using ChinoRepoManager.Services;
using ChinoRepoManager.ViewModels;
using ChinoRepoManager.Views;

namespace ChinoRepoManager;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandled;

        var vm = new MainViewModel();
        Loc.Instance.SetLanguage(vm.Config.Language);
        ThemeService.Apply(vm.Config.Theme);

        var window = new MainWindow(vm);
        MainWindow = window;
        window.Show();
        vm.Start();
    }

    private static void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        System.Windows.MessageBox.Show(e.Exception.ToString(), "Chino Repo Manager", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
