using System.Windows;
using System.Windows.Threading;
using ChinoRepoManager.Localization;
using ChinoRepoManager.Services;
using ChinoRepoManager.ViewModels;
using ChinoRepoManager.Views;

namespace ChinoRepoManager;

public partial class App : Application
{
    private SingleInstance? _instance;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // A second launch from the same folder shows the running window instead of opening another.
        _instance = SingleInstance.TryAcquire();
        if (_instance is null)
        {
            Shutdown();
            return;
        }

        DispatcherUnhandledException += OnUnhandled;

        var vm = new MainViewModel();
        Loc.Instance.SetLanguage(vm.Config.Language);
        ThemeService.Apply(vm.Config.Theme);

        var window = new MainWindow(vm);
        MainWindow = window;
        window.Show();
        vm.Start();
        _instance.Listen(() => Dispatcher.BeginInvoke(() => SingleInstance.Reveal(window)));
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _instance?.Dispose();
        base.OnExit(e);
    }

    private static void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        System.Windows.MessageBox.Show(e.Exception.ToString(), "Chino Repo Manager", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
