using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace ChinoRepoManager.Services;

/// <summary>
/// One running instance per program folder. The config and cache live next to the exe, so copies in
/// different folders are separate apps and may run side by side. A second launch from the same folder
/// asks the running instance to show its window and then exits.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _showRequest;
    private RegisteredWaitHandle? _wait;

    private SingleInstance(Mutex mutex, EventWaitHandle showRequest)
    {
        _mutex = mutex;
        _showRequest = showRequest;
    }

    /// <summary>
    /// The first instance gets an object to keep for its lifetime; a later one signals the first and gets null.
    /// </summary>
    public static SingleInstance? TryAcquire()
    {
        var name = Name();
        var showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".show");
        var mutex = new Mutex(true, name + ".lock", out var createdNew);
        if (createdNew) return new SingleInstance(mutex, showRequest);

        mutex.Dispose();
        // The running instance is in the background; this one was just started by the user and may hand
        // the right to come to the front over to it.
        AllowSetForegroundWindow(AsfwAny);
        showRequest.Set();
        showRequest.Dispose();
        return null;
    }

    /// <summary>Runs <paramref name="onShow"/> (on a pool thread) each time another launch asks for the window.</summary>
    public void Listen(Action onShow)
    {
        _wait ??= ThreadPool.RegisterWaitForSingleObject(_showRequest, (_, _) => onShow(), null, Timeout.Infinite, false);
    }

    public void Dispose()
    {
        _wait?.Unregister(null);
        _showRequest.Dispose();
        _mutex.ReleaseMutex();
        _mutex.Dispose();
    }

    private static string Name()
    {
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppContext.BaseDirectory)).ToUpperInvariant();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(folder)))[..16];
        return @"Local\ChinoRepoManager." + hash;
    }

    private const int AsfwAny = -1;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(int processId);

    private const int SwRestore = 9;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    /// <summary>Brings a window to the front: shown, un-minimized (back to maximized if it was) and active.</summary>
    public static void Reveal(System.Windows.Window window)
    {
        window.Show();
        if (window.WindowState == System.Windows.WindowState.Minimized)
            ShowWindow(new System.Windows.Interop.WindowInteropHelper(window).Handle, SwRestore);
        window.Activate();
    }
}
