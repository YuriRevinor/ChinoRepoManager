using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace ChinoRepoManager.Services;

public enum GitExtCommand
{
    Browse,
    Commit,
    Push,
    Pull,
}

/// <summary>Finds and starts Git Extensions, the default file manager, a terminal and the browser. Only reads the registry.</summary>
public static class ExternalTools
{
    /// <summary>Configured path first, then the Git Extensions installer's registry value, then Program Files.</summary>
    public static string? LocateGitExtensions(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            var p = Environment.ExpandEnvironmentVariables(configured.Trim().Trim('"'));
            if (Directory.Exists(p)) p = Path.Combine(p, "GitExtensions.exe");
            return File.Exists(p) ? p : null;
        }

        foreach (var (hive, view) in new[]
                 {
                     (RegistryHive.CurrentUser, RegistryView.Default),
                     (RegistryHive.LocalMachine, RegistryView.Registry64),
                     (RegistryHive.LocalMachine, RegistryView.Registry32),
                 })
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var key = root.OpenSubKey(@"Software\GitExtensions");
                if (key?.GetValue("InstallDir") is string dir)
                {
                    var exe = Path.Combine(dir, "GitExtensions.exe");
                    if (File.Exists(exe)) return exe;
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
                // not readable: try the next place
            }
        }

        string[] fallbacks =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "GitExtensions", "GitExtensions.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "GitExtensions", "GitExtensions.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "GitExtensions", "GitExtensions.exe"),
        ];
        return fallbacks.FirstOrDefault(File.Exists);
    }

    /// <summary>Starts Git Extensions for a repository. Returns an error message, or null on success.</summary>
    public static string? StartGitExtensions(string? exe, GitExtCommand command, string repoPath)
    {
        if (exe is null) return Localization.Loc.Get("GitExtNotFound");
        var psi = new ProcessStartInfo(exe) { WorkingDirectory = repoPath, UseShellExecute = false };
        psi.ArgumentList.Add(command switch
        {
            GitExtCommand.Commit => "commit",
            GitExtCommand.Push => "push",
            GitExtCommand.Pull => "pull",
            _ => "browse",
        });
        if (command == GitExtCommand.Browse) psi.ArgumentList.Add(repoPath);
        return Start(psi);
    }

    /// <summary>Opens a folder via the Windows shell so default file manager replacements can handle it directly.</summary>
    public static string? OpenFolder(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
            return Localization.Loc.F("FolderNotFound", path);

        var fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        return Start(new ProcessStartInfo(fullPath) { UseShellExecute = true });
    }

    /// <summary>Opens a web page in the default browser. Only http(s) addresses are passed to the shell.</summary>
    public static string? OpenUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            return Localization.Loc.F("BadUrl", url);
        return Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
    }

    /// <summary>Windows Terminal when installed, otherwise PowerShell 7, otherwise Windows PowerShell.</summary>
    public static string? OpenTerminal(string path)
    {
        var wt = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "WindowsApps", "wt.exe");
        if (File.Exists(wt))
            return Start(new ProcessStartInfo(wt) { ArgumentList = { "-d", path }, UseShellExecute = false });

        var shell = FindOnPath("pwsh.exe") ?? "powershell.exe";
        return Start(new ProcessStartInfo(shell) { WorkingDirectory = path, UseShellExecute = true });
    }

    private static string? FindOnPath(string exe) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "")
        .Split(';', StringSplitOptions.RemoveEmptyEntries)
        .Select(d => { try { return Path.Combine(d.Trim(), exe); } catch (ArgumentException) { return null; } })
        .FirstOrDefault(p => p is not null && File.Exists(p));

    private static string? Start(ProcessStartInfo psi)
    {
        try
        {
            using var _ = Process.Start(psi);
            return null;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }
}
