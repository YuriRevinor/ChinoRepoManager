using System.Windows;
using System.Windows.Interop;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace ChinoRepoManager.Services;

/// <summary>Applies the theme setting (system | light | dark) to the app and keeps every open window in step.</summary>
public static class ThemeService
{
    private static string _setting = "system";
    private static readonly List<Window> Windows = [];

    private static bool FollowSystem => _setting is not ("light" or "dark");

    public static void Apply(string? setting)
    {
        _setting = setting ?? "system";
        foreach (var w in Windows) Unwatch(w);

        ApplicationTheme theme;
        if (FollowSystem)
        {
            ApplicationThemeManager.ApplySystemTheme(true);
            theme = ApplicationThemeManager.GetAppTheme();
        }
        else
        {
            theme = _setting == "light" ? ApplicationTheme.Light : ApplicationTheme.Dark;
            ApplicationThemeManager.Apply(theme, WindowBackdropType.Mica, true);
        }

        foreach (var w in Windows)
        {
            UpdateWindow(w, theme);
            if (FollowSystem) SystemThemeWatcher.Watch(w, WindowBackdropType.Mica, true);
        }
    }

    /// <summary>Registers a window so it follows the theme; call from its constructor.</summary>
    public static void Attach(Window window)
    {
        Windows.Add(window);
        // The handle is gone by the time Closed fires, so stop watching while closing.
        window.Closing += (_, e) =>
        {
            if (e.Cancel) return;
            Unwatch(window);
            Windows.Remove(window);
        };
        window.SourceInitialized += (_, _) => UpdateWindow(window, ApplicationThemeManager.GetAppTheme());
        if (FollowSystem) SystemThemeWatcher.Watch(window, WindowBackdropType.Mica, true);
    }

    private static void UpdateWindow(Window window, ApplicationTheme theme)
    {
        ApplicationThemeManager.Apply(window);
        if (new WindowInteropHelper(window).Handle != IntPtr.Zero)
            WindowBackgroundManager.UpdateBackground(window, theme, WindowBackdropType.Mica);
    }

    private static void Unwatch(Window window)
    {
        try
        {
            SystemThemeWatcher.UnWatch(window);
        }
        catch (InvalidOperationException)
        {
            // Not watched, or the window has no handle any more.
        }
    }
}
