namespace ChinoRepoManager.Core.Git;

public enum RepoOperation
{
    None,
    Merging,
    Rebasing,
    CherryPicking,
    Reverting,
    Bisecting,
}

/// <summary>Where a working tree keeps its git data, read straight from disk without starting git.</summary>
/// <param name="GitDir">The per-worktree git dir (e.g. .git, or .git/worktrees/name, or .git/modules/sub).</param>
/// <param name="CommonDir">The shared git dir holding refs and objects.</param>
public sealed record GitDirInfo(string WorkTree, string GitDir, string CommonDir, bool IsGitFile)
{
    public bool IsLinkedWorktree =>
        !string.Equals(GitDir, CommonDir, StringComparison.OrdinalIgnoreCase);

    /// <summary>Main working tree of a linked worktree (null when the common dir is bare).</summary>
    public string? MainWorkTree =>
        Path.GetFileName(CommonDir).Equals(".git", StringComparison.OrdinalIgnoreCase)
            ? Path.GetDirectoryName(CommonDir)
            : null;

    public bool HasLinkedWorktrees => Directory.Exists(Path.Combine(CommonDir, "worktrees"));

    public static bool LooksLikeRepo(string dir) => Path.Exists(Path.Combine(dir, ".git"));

    public static GitDirInfo? Resolve(string workTree)
    {
        var dotGit = Path.Combine(workTree, ".git");
        try
        {
            if (Directory.Exists(dotGit))
            {
                return File.Exists(Path.Combine(dotGit, "HEAD"))
                    ? new GitDirInfo(workTree, dotGit, ReadCommonDir(dotGit), false)
                    : null;
            }
            if (!File.Exists(dotGit)) return null;

            var text = File.ReadAllText(dotGit).Trim();
            if (!text.StartsWith("gitdir:", StringComparison.OrdinalIgnoreCase)) return null;
            var target = text[7..].Trim();
            var gitDir = PathUtil.Normalize(Path.IsPathRooted(target) ? target : Path.Combine(workTree, target));
            return Directory.Exists(gitDir) ? new GitDirInfo(workTree, gitDir, ReadCommonDir(gitDir), true) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string ReadCommonDir(string gitDir)
    {
        var file = Path.Combine(gitDir, "commondir");
        if (!File.Exists(file)) return PathUtil.Normalize(gitDir);
        var rel = File.ReadAllText(file).Trim();
        return PathUtil.Normalize(Path.IsPathRooted(rel) ? rel : Path.Combine(gitDir, rel));
    }

    public RepoOperation ReadOperation()
    {
        bool Has(string name) => Path.Exists(Path.Combine(GitDir, name));
        if (Has("rebase-merge") || Has("rebase-apply")) return RepoOperation.Rebasing;
        if (Has("MERGE_HEAD")) return RepoOperation.Merging;
        if (Has("CHERRY_PICK_HEAD")) return RepoOperation.CherryPicking;
        if (Has("REVERT_HEAD")) return RepoOperation.Reverting;
        if (Has("BISECT_LOG")) return RepoOperation.Bisecting;
        return RepoOperation.None;
    }

    /// <summary>Submodule paths (relative, forward slashes) listed in .gitmodules.</summary>
    public static HashSet<string> ReadSubmodulePaths(string workTree)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var file = Path.Combine(workTree, ".gitmodules");
        if (!File.Exists(file)) return set;
        try
        {
            foreach (var raw in File.ReadLines(file))
            {
                var line = raw.Trim();
                if (!line.StartsWith("path", StringComparison.OrdinalIgnoreCase)) continue;
                var eq = line.IndexOf('=');
                if (eq < 0 || line[..eq].Trim().Length != 4) continue;
                var value = line[(eq + 1)..].Trim().Trim('"').Replace('\\', '/').TrimEnd('/');
                if (value.Length > 0) set.Add(value);
            }
        }
        catch (IOException) { /* unreadable: treat as no submodules */ }
        return set;
    }
}
