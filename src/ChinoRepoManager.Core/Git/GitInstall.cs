namespace ChinoRepoManager.Core.Git;

/// <param name="DisplayPath">The git.exe the user configured or that PATH resolves to.</param>
/// <param name="Executable">The git.exe actually started (may skip the Git for Windows wrapper).</param>
/// <param name="ExtraPath">Folders to prepend to PATH when <paramref name="Executable"/> is not the wrapper.</param>
public sealed record GitInstall(string DisplayPath, string Executable, string? ExtraPath)
{
    /// <summary>Finds git: the configured path first, then PATH, then the usual install folders.</summary>
    public static GitInstall? Locate(string? configured)
    {
        var found = Find(configured);
        return found is null ? null : Optimize(found);
    }

    private static string? Find(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            var p = Environment.ExpandEnvironmentVariables(configured.Trim().Trim('"'));
            if (Directory.Exists(p)) p = Path.Combine(p, "git.exe");
            return File.Exists(p) ? Path.GetFullPath(p) : null;
        }

        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            try
            {
                var candidate = Path.Combine(Environment.ExpandEnvironmentVariables(dir.Trim().Trim('"')), "git.exe");
                if (File.Exists(candidate)) return Path.GetFullPath(candidate);
            }
            catch (ArgumentException) { /* malformed PATH entry */ }
        }

        string[] fallbacks =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "cmd", "git.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Git", "cmd", "git.exe"),
        ];
        return fallbacks.FirstOrDefault(File.Exists);
    }

    /// <summary>
    /// Git for Windows ships cmd\git.exe and bin\git.exe as small launchers for
    /// mingw64\bin\git.exe. Starting the real binary saves one process per call.
    /// </summary>
    private static GitInstall Optimize(string path)
    {
        var dir = Path.GetDirectoryName(path)!;
        var dirName = Path.GetFileName(dir);
        if (dirName.Equals("cmd", StringComparison.OrdinalIgnoreCase) ||
            dirName.Equals("bin", StringComparison.OrdinalIgnoreCase))
        {
            var root = Path.GetDirectoryName(dir);
            if (root is not null)
            {
                foreach (var mingw in new[] { "mingw64", "clangarm64", "mingw32" })
                {
                    var real = Path.Combine(root, mingw, "bin", "git.exe");
                    var usrBin = Path.Combine(root, "usr", "bin");
                    if (File.Exists(real) && Directory.Exists(usrBin) &&
                        !string.Equals(real, path, StringComparison.OrdinalIgnoreCase))
                    {
                        return new GitInstall(path, real, $"{Path.Combine(root, mingw, "bin")};{usrBin}");
                    }
                }
            }
        }
        return new GitInstall(path, path, null);
    }
}
