using System.Collections.Concurrent;
using System.Diagnostics;
using ChinoRepoManager.Core.Config;
using ChinoRepoManager.Core.Git;
using ChinoRepoManager.Core.Model;

namespace ChinoRepoManager.Core.Scanning;

public sealed class DiscoveryResult
{
    public List<RepoEntry> Repos { get; init; } = [];
    public List<string> Problems { get; init; } = [];
    public TimeSpan Elapsed { get; init; }
}

/// <summary>
/// Finds working trees under the configured roots.
/// <list type="bullet">
/// <item>Recursive root: walks folders up to MaxDepth, also inside repositories, so nested
/// repositories and submodules are found and placed under their parent.</item>
/// <item>Non-recursive root: the folder itself if it is a repository, otherwise its direct
/// sub-folders that are repositories. Nothing inside a repository is scanned.</item>
/// <item>Linked worktrees always come from <c>git worktree list</c> of their main repository,
/// whatever the root's setting, and are never listed twice. They are left out unless the main
/// repository's <see cref="RepoSettings.ShowWorktrees"/> is on.</item>
/// </list>
/// </summary>
public sealed class RepoDiscovery(GitRunner git)
{
    private static readonly EnumerationOptions DirOptions = new()
    {
        IgnoreInaccessible = true,
        RecurseSubdirectories = false,
        // Hidden and system folders can hold repositories; only links are skipped (no cycles).
        AttributesToSkip = FileAttributes.ReparsePoint,
        ReturnSpecialDirectories = false,
    };

    public async Task<DiscoveryResult> DiscoverAsync(AppConfig config, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var excludes = new GlobSet(config.Excludes);
        var found = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase); // path → root
        var problems = new ConcurrentBag<string>();
        var parallel = new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = 8 };

        var roots = config.Roots
            .Where(r => r.Enabled && !string.IsNullOrWhiteSpace(r.Path))
            .Select(r => (Root: r, Path: SafeNormalize(r.Path)))
            .Where(r => r.Path.Length > 0)
            .ToList();

        await Task.Run(() =>
        {
            foreach (var (root, rootPath) in roots)
            {
                ct.ThrowIfCancellationRequested();
                if (!Directory.Exists(rootPath))
                {
                    problems.Add($"Folder not found: {rootPath}");
                    continue;
                }
                if (root.Recursive)
                    WalkRecursive(rootPath, root.MaxDepth, excludes, found, parallel);
                else
                    WalkShallow(rootPath, excludes, found);
            }
        }, ct).ConfigureAwait(false);

        var list = await AssembleAsync(found, config, problems, ct).ConfigureAwait(false);
        return new DiscoveryResult { Repos = list, Problems = [.. problems], Elapsed = sw.Elapsed };
    }

    /// <summary>
    /// Rebuilds the list without walking the disk: repositories the roots found last time are kept,
    /// the added list and the hidden list are applied again. Used after adding or removing one repository.
    /// </summary>
    public async Task<DiscoveryResult> RebuildAsync(AppConfig config, IEnumerable<RepoEntry> current, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var found = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in current)
        {
            // Worktrees below a main repository come back from git worktree list.
            if (e.RootPath.Length == 0 || (e.Kind == RepoKind.Worktree && e.ParentPath is not null)) continue;
            found.TryAdd(e.Path, e.RootPath);
        }
        var problems = new ConcurrentBag<string>();
        var list = await AssembleAsync(found, config, problems, ct).ConfigureAwait(false);
        return new DiscoveryResult { Repos = list, Problems = [.. problems], Elapsed = sw.Elapsed };
    }

    /// <summary>Adds the added repositories, drops hidden ones, builds the tree and attaches worktrees.</summary>
    private async Task<List<RepoEntry>> AssembleAsync(
        ConcurrentDictionary<string, string> found, AppConfig config, ConcurrentBag<string> problems, CancellationToken ct)
    {
        var hidden = config.HiddenRepos;
        bool IsHidden(string path) => hidden.Any(h => PathUtil.IsUnder(path, h));

        foreach (var key in found.Keys.Where(IsHidden).ToList()) found.TryRemove(key, out _);

        var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var repo in config.Repositories)
        {
            ct.ThrowIfCancellationRequested();
            var path = SafeNormalize(repo.Path);
            if (path.Length == 0 || GitDirInfo.Resolve(path) is null)
            {
                problems.Add($"Repository not found: {repo.Path}");
                continue;
            }
            added.Add(path);
            found.TryAdd(path, "");
            if (repo.Submodules) AddSubmodules(path, found, added, IsHidden);
        }

        var entries = BuildTree(found);
        await AddWorktreesAsync(entries, found, config.EffectiveParallelism, ct).ConfigureAwait(false);
        foreach (var e in entries.Values.Where(e => e.Kind == RepoKind.Worktree && IsHidden(e.Path) && !added.Contains(e.Path)).ToList())
            entries.Remove(e.Path);
        foreach (var e in entries.Values)
        {
            e.Added = added.Contains(e.Path);
            if (e.Kind == RepoKind.Worktree && e.ParentPath is { } main) entries[main].WorktreeCount++;
        }
        // Filtered last: git's list tells which of the folders the walker found belong to a listed repository.
        foreach (var e in entries.Values.Where(e => !IsShown(config, e) || IsLeftBehind(e)).ToList())
            entries.Remove(e.Path);

        // A worktree on its own only because its main repository was removed from the list goes with it.
        bool IsLeftBehind(RepoEntry e) =>
            e is { Kind: RepoKind.Worktree, ParentPath: null, Added: false } &&
            GitDirInfo.Resolve(e.Path)?.MainWorkTree is { } main &&
            IsHidden(main) && config.FindRepo(main)?.ShowWorktrees != true;

        return entries.Values.OrderBy(e => e.Path, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// False for a worktree whose main repository does not show its worktrees. One added by itself, or
    /// whose main repository is not listed, is always shown.
    /// </summary>
    public static bool IsShown(AppConfig config, RepoEntry entry) =>
        entry.Kind != RepoKind.Worktree || entry.Added || entry.ParentPath is null ||
        config.FindRepo(entry.ParentPath)?.ShowWorktrees == true;

    /// <summary>Checked-out submodules of an added repository, level by level.</summary>
    private static void AddSubmodules(
        string repo, ConcurrentDictionary<string, string> found, HashSet<string> added, Func<string, bool> isHidden)
    {
        var queue = new Queue<string>([repo]);
        while (queue.Count > 0)
        {
            var parent = queue.Dequeue();
            foreach (var rel in GitDirInfo.ReadSubmodulePaths(parent))
            {
                var path = SafeNormalize(Path.Combine(parent, rel));
                if (path.Length == 0 || !PathUtil.IsUnder(path, parent) || !GitDirInfo.LooksLikeRepo(path)) continue;
                if (isHidden(path) && !added.Contains(path)) continue;
                if (found.TryAdd(path, "")) queue.Enqueue(path);
            }
        }
    }

    private static string SafeNormalize(string path)
    {
        try { return PathUtil.Normalize(Environment.ExpandEnvironmentVariables(path)); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return ""; }
    }

    private static void WalkShallow(string rootPath, GlobSet excludes, ConcurrentDictionary<string, string> found)
    {
        if (GitDirInfo.LooksLikeRepo(rootPath))
        {
            found.TryAdd(rootPath, rootPath);
            return;
        }
        foreach (var sub in SubDirectories(rootPath))
        {
            if (!excludes.IsExcluded(sub) && GitDirInfo.LooksLikeRepo(sub))
                found.TryAdd(sub, rootPath);
        }
    }

    private static void WalkRecursive(
        string rootPath, int maxDepth, GlobSet excludes,
        ConcurrentDictionary<string, string> found, ParallelOptions parallel)
    {
        var limit = maxDepth <= 0 ? int.MaxValue : maxDepth;
        List<string> level = [rootPath];
        for (var depth = 0; level.Count > 0; depth++)
        {
            var next = new ConcurrentBag<string>();
            var d = depth;
            Parallel.ForEach(level, parallel, dir =>
            {
                if (GitDirInfo.LooksLikeRepo(dir)) found.TryAdd(dir, rootPath);
                if (d >= limit) return;
                foreach (var sub in SubDirectories(dir))
                {
                    if (!excludes.IsExcluded(sub)) next.Add(sub);
                }
            });
            level = [.. next];
        }
    }

    private static IEnumerable<string> SubDirectories(string dir)
    {
        IEnumerable<string> subs;
        try
        {
            subs = Directory.EnumerateDirectories(dir, "*", DirOptions).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            yield break;
        }
        foreach (var s in subs)
        {
            if (Path.GetFileName(s).Equals(".git", StringComparison.OrdinalIgnoreCase)) continue;
            yield return s;
        }
    }

    private static Dictionary<string, RepoEntry> BuildTree(ConcurrentDictionary<string, string> found)
    {
        var entries = new Dictionary<string, RepoEntry>(StringComparer.OrdinalIgnoreCase);
        var submoduleCache = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        // Shorter paths first, so a parent is always known before its children.
        foreach (var path in found.Keys.OrderBy(p => p.Length).ThenBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            var info = GitDirInfo.Resolve(path);
            if (info is null || info.IsLinkedWorktree) continue; // worktrees are attached below

            var parent = NearestAncestor(path, entries);
            var kind = RepoKind.Repository;
            if (parent is not null)
            {
                if (!submoduleCache.TryGetValue(parent.Path, out var subs))
                    submoduleCache[parent.Path] = subs = GitDirInfo.ReadSubmodulePaths(parent.Path);
                kind = subs.Contains(PathUtil.RelativeGit(parent.Path, path)) ? RepoKind.Submodule : RepoKind.Nested;
            }
            entries[path] = new RepoEntry
            {
                Path = path,
                Kind = kind,
                ParentPath = parent?.Path,
                RootPath = found[path],
            };
        }
        return entries;
    }

    private static RepoEntry? NearestAncestor(string path, Dictionary<string, RepoEntry> entries)
    {
        var dir = Path.GetDirectoryName(path);
        while (!string.IsNullOrEmpty(dir))
        {
            if (entries.TryGetValue(dir, out var e)) return e;
            dir = Path.GetDirectoryName(dir);
        }
        return null;
    }

    private async Task AddWorktreesAsync(
        Dictionary<string, RepoEntry> entries, ConcurrentDictionary<string, string> found,
        int parallelism, CancellationToken ct)
    {
        var mains = entries.Values
            .Where(e => GitDirInfo.Resolve(e.Path)?.HasLinkedWorktrees == true)
            .ToList();

        var linked = new ConcurrentBag<RepoEntry>();
        await Parallel.ForEachAsync(mains, new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = parallelism },
            async (main, token) =>
            {
                var r = await git.RunAsync(main.Path, ["worktree", "list", "--porcelain"], null, token).ConfigureAwait(false);
                if (!r.Ok) return;
                foreach (var wt in ParseWorktreeList(r.StdOut).Skip(1)) // the first one is the main worktree
                {
                    if (wt.Bare || !Directory.Exists(wt.Path)) continue;
                    linked.Add(new RepoEntry
                    {
                        Path = wt.Path,
                        Kind = RepoKind.Worktree,
                        ParentPath = main.Path,
                        RootPath = main.RootPath,
                    });
                }
            }).ConfigureAwait(false);

        foreach (var wt in linked)
        {
            if (!entries.ContainsKey(wt.Path)) entries[wt.Path] = wt;
        }

        // A linked worktree the walker found whose main repository is not being tracked: show it alone.
        foreach (var (path, root) in found)
        {
            if (entries.ContainsKey(path)) continue;
            var info = GitDirInfo.Resolve(path);
            if (info is null || !info.IsLinkedWorktree) continue;
            entries[path] = new RepoEntry { Path = path, Kind = RepoKind.Worktree, RootPath = root };
        }
    }

    public sealed record WorktreeInfo(string Path, bool Bare);

    public static List<WorktreeInfo> ParseWorktreeList(string output)
    {
        var list = new List<WorktreeInfo>();
        string? path = null;
        var bare = false;
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith("worktree ", StringComparison.Ordinal))
            {
                if (path is not null) list.Add(new WorktreeInfo(path, bare));
                path = SafeNormalize(line[9..]);
                bare = false;
            }
            else if (line == "bare")
            {
                bare = true;
            }
        }
        if (path is not null) list.Add(new WorktreeInfo(path, bare));
        return list;
    }
}
