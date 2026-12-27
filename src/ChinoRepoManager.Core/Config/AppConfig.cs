using System.Text.Json.Serialization;
using YamlDotNet.Serialization;

namespace ChinoRepoManager.Core.Config;

/// <summary>Which local branches are checked for unpushed commits.</summary>
public enum PushScope
{
    AllBranches,
    CurrentBranch,
}

/// <summary>What double-clicking a repository (or pressing Enter on it) does.</summary>
public enum RepoOpenAction
{
    Folder,
    GitExtensions,
}

/// <summary>Everything the user can configure. Stored as config.yaml next to the exe.</summary>
public sealed class AppConfig
{
    /// <summary>1: repositories and scan roots could have several tags. 2: at most one.</summary>
    public const int CurrentVersion = 2;

    public int Version { get; set; } = CurrentVersion;

    /// <summary>auto | zh-CN | en-US</summary>
    public string Language { get; set; } = "auto";

    /// <summary>system | light | dark</summary>
    public string Theme { get; set; } = "system";

    /// <summary>Full path of git.exe; empty = the git found on PATH.</summary>
    public string? GitPath { get; set; }

    /// <summary>Full path of GitExtensions.exe; empty = detect automatically.</summary>
    public string? GitExtensionsPath { get; set; }

    /// <summary>Double-click / Enter on a repository opens its folder or Git Extensions.</summary>
    public RepoOpenAction DoubleClickAction { get; set; } = RepoOpenAction.Folder;

    /// <summary>How many git processes may run at once; 0 = automatic.</summary>
    public int MaxParallelism { get; set; }

    public bool RefreshOnStartup { get; set; } = true;

    /// <summary>Repositories added from the main window get the tag selected in its side bar.</summary>
    public bool TagAddedRepos { get; set; } = true;

    /// <summary>Remember the tag selected in the side bar and select it again at start-up.</summary>
    public bool RememberTagFilter { get; set; } = true;

    /// <summary>
    /// Tags of either level in the order they were dragged to. Off: in the order of their definitions; the
    /// dragged order is kept for when it is turned on again.
    /// </summary>
    public bool CustomTagOrder { get; set; } = true;

    /// <summary>Untracked files count as uncommitted changes (ignored files never do).</summary>
    public bool CountUntracked { get; set; } = true;

    /// <summary>Stash entries count as uncommitted changes.</summary>
    public bool CountStash { get; set; } = true;

    public PushScope PushScope { get; set; } = PushScope.AllBranches;

    /// <summary>Check remotes with git ls-remote every N minutes; 0 = only when asked.</summary>
    public int RemoteCheckIntervalMinutes { get; set; }

    public int RemoteTimeoutSeconds { get; set; } = 20;

    /// <summary>Whitelist: folders to scan, or single repositories.</summary>
    public List<ScanRoot> Roots { get; set; } = [];

    /// <summary>Whitelist: repositories added one by one; shown whether or not a root finds them.</summary>
    public List<AddedRepo> Repositories { get; set; } = [];

    /// <summary>Blacklist: glob patterns for folders that are never scanned.</summary>
    public List<string> Excludes { get; set; } = DefaultExcludes();

    /// <summary>Repositories removed from the list; they and what scanning finds below them stay hidden.</summary>
    public List<string> HiddenRepos { get; set; } = [];

    public List<TagDefinition> Tags { get; set; } = [];

    /// <summary>Per-repository settings, keyed by the repository's full path.</summary>
    public Dictionary<string, RepoSettings> Repos { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public UiState Ui { get; set; } = new();

    public static List<string> DefaultExcludes() =>
    [
        "node_modules",
        ".venv",
        "venv",
        "__pycache__",
        ".vs",
        "$RECYCLE.BIN",
        "System Volume Information",
    ];

    [YamlIgnore, JsonIgnore]
    public int EffectiveParallelism =>
        MaxParallelism > 0 ? MaxParallelism : Math.Clamp(Environment.ProcessorCount, 2, 16);

    /// <summary>How many repositories and scan roots lost tags because only one is allowed (set by Normalize).</summary>
    [YamlIgnore, JsonIgnore]
    public int ReducedTagLists { get; private set; }

    /// <summary>The file on disk holds tag settings this version rewrites; it is copied before the next save.</summary>
    [YamlIgnore, JsonIgnore]
    public bool NeedsBackup { get; set; }

    public RepoSettings? FindRepo(string path) =>
        Repos.TryGetValue(PathUtil.Normalize(path), out var s) ? s : null;

    public RepoSettings GetOrAddRepo(string path)
    {
        var key = PathUtil.Normalize(path);
        if (!Repos.TryGetValue(key, out var s))
        {
            s = new RepoSettings();
            Repos[key] = s;
        }
        return s;
    }

    /// <summary>Repairs values that may be missing or invalid after hand editing.</summary>
    public void Normalize()
    {
        Roots ??= [];
        Excludes ??= DefaultExcludes();
        Tags = NormalizeTags(Tags);
        Ui ??= new UiState();
        Ui.Collapsed ??= [];
        Ui.CollapsedGroups ??= [];
        Ui.CollapsedTags ??= [];
        Ui.SelectedTag = string.IsNullOrWhiteSpace(Ui.SelectedTag) ? null : Ui.SelectedTag.Trim();
        var repos = new Dictionary<string, RepoSettings>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in Repos ?? [])
        {
            if (string.IsNullOrWhiteSpace(k) || v is null) continue;
            v.Tags = NormalizeTagRefs(v.Tags);
            v.IgnoredBranches = (v.IgnoredBranches ?? [])
                .Where(b => !string.IsNullOrWhiteSpace(b)).Select(b => b.Trim()).Distinct(StringComparer.Ordinal).ToList();
            v.DisplayName = string.IsNullOrWhiteSpace(v.DisplayName) ? null : v.DisplayName.Trim();
            v.BranchTargets ??= new Dictionary<string, string>(StringComparer.Ordinal);
            repos[PathUtil.Normalize(k)] = v;
        }
        Repos = repos;
        foreach (var r in Roots) r.Tags = NormalizeTagRefs(r.Tags);
        Roots.RemoveAll(r => string.IsNullOrWhiteSpace(r.Path));
        Repositories = (Repositories ?? [])
            .Where(r => r is not null && !string.IsNullOrWhiteSpace(r.Path))
            .Select(r => new AddedRepo { Path = SafeNormalize(r.Path), Submodules = r.Submodules })
            .Where(r => r.Path.Length > 0)
            .DistinctBy(r => r.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();
        HiddenRepos = (HiddenRepos ?? [])
            .Select(SafeNormalize)
            .Where(p => p.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (ReducedTagLists > 0 ||
            (Version < 2 && (Repos.Values.Any(r => r.Tag is not null) || Roots.Any(r => r.Tag is not null))))
            NeedsBackup = true;
        Version = Math.Max(Version, CurrentVersion);
        if (RemoteTimeoutSeconds <= 0) RemoteTimeoutSeconds = 20;
        if (MaxParallelism < 0) MaxParallelism = 0;
    }

    /// <summary>Top-level tags in their order, each with its second-level tags in their order.</summary>
    public IEnumerable<(TagDefinition Top, IReadOnlyList<TagDefinition> Children)> TagTree() =>
        Ordered(null).Select(top => (top, Ordered(top.Name)));

    private IReadOnlyList<TagDefinition> Ordered(string? parent) =>
        Tags.Where(t => TagPath.Comparer.Equals(t.Parent, parent))
            .OrderBy(t => CustomTagOrder ? t.Order ?? int.MaxValue : 0).ToList();

    public TagDefinition? FindTag(string path) =>
        Tags.FirstOrDefault(t => TagPath.Comparer.Equals(t.Path, path));

    /// <summary>
    /// Repairs tag definitions after hand editing without dropping any: a '/' in a name becomes '-', a
    /// parent that is not a top-level tag is cleared (the tag becomes top-level), and of several tags with
    /// the same path the first is kept.
    /// </summary>
    private static List<TagDefinition> NormalizeTags(List<TagDefinition>? tags)
    {
        var list = (tags ?? []).Where(t => t is not null && !string.IsNullOrWhiteSpace(t.Name)).ToList();
        foreach (var t in list)
        {
            t.Name = t.Name.Trim().Replace(TagPath.Separator, '-');
            t.Parent = string.IsNullOrWhiteSpace(t.Parent) ? null : t.Parent.Trim();
            if (string.IsNullOrWhiteSpace(t.Color)) t.Color = "#3B82F6";
        }
        var tops = list.Where(t => t.IsTopLevel)
            .GroupBy(t => t.Name, TagPath.Comparer)
            .ToDictionary(g => g.Key, g => g.First().Name, TagPath.Comparer);
        // Children take the parent's spelling; an unknown parent (or one that is itself a child) is dropped.
        foreach (var t in list.Where(t => !t.IsTopLevel))
            t.Parent = tops.TryGetValue(t.Parent!, out var parent) ? parent : null;
        return list.DistinctBy(t => t.Path, TagPath.Comparer).ToList();
    }

    /// <summary>
    /// Trims the tag path of a repository or root and keeps only one of several; a path that cannot be read
    /// is kept as it is.
    /// </summary>
    private List<string> NormalizeTagRefs(List<string>? refs)
    {
        var tags = (refs ?? [])
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => TagPath.Normalize(t) ?? t.Trim())
            .Distinct(TagPath.Comparer)
            .ToList();
        if (tags.Count < 2) return tags;
        ReducedTagLists++;
        return [TagPath.PickOne(tags)!];
    }

    /// <summary>Follows renamed tags (old path → new path) in repositories, scan roots and the saved list state.</summary>
    public void RenameTagRefs(IReadOnlyDictionary<string, string> renames)
    {
        List<string> Rename(IEnumerable<string> list) =>
            list.Select(t => TagPath.Rename(t, renames)).Distinct(TagPath.Comparer).ToList();
        foreach (var repo in Repos.Values) repo.Tags = Rename(repo.Tags);
        foreach (var root in Roots) root.Tags = Rename(root.Tags);
        Ui.CollapsedTags = Rename(Ui.CollapsedTags);
        Ui.CollapsedGroups = Ui.CollapsedGroups
            .Select(k => k.StartsWith("tag:", StringComparison.Ordinal) ? "tag:" + TagPath.Rename(k[4..], renames) : k)
            .Distinct().ToList();
    }

    public AddedRepo? FindAdded(string path) =>
        Repositories.FirstOrDefault(r => PathUtil.Same(r.Path, path));

    public bool IsHidden(string path) => HiddenRepos.Any(h => PathUtil.Same(h, path));

    private static string SafeNormalize(string path)
    {
        try { return PathUtil.Normalize(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return ""; }
    }
}

public sealed class AddedRepo
{
    public string Path { get; set; } = "";

    /// <summary>Also show the repository's checked-out submodules (found through .gitmodules).</summary>
    public bool Submodules { get; set; }
}

public sealed class ScanRoot
{
    public string Path { get; set; } = "";

    public bool Enabled { get; set; } = true;

    /// <summary>
    /// true: walk sub-folders (up to <see cref="MaxDepth"/>) and look inside repositories for
    /// nested repositories and submodules.
    /// false: only the folder itself if it is a repository, otherwise its direct sub-folders.
    /// </summary>
    public bool Recursive { get; set; } = true;

    /// <summary>Maximum folder depth below the root when recursive; 0 = unlimited.</summary>
    public int MaxDepth { get; set; } = 6;

    /// <summary>The default tag as stored: a list of at most one.</summary>
    public List<string> Tags { get; set; } = [];

    /// <summary>Tag of the repositories found under this root that have no other one.</summary>
    [YamlIgnore, JsonIgnore]
    public string? Tag
    {
        get => Tags.FirstOrDefault();
        set => Tags = value is null ? [] : [value];
    }
}

public sealed class TagDefinition
{
    /// <summary>The tag's own name, without its parent.</summary>
    public string Name { get; set; } = "";

    /// <summary>Name of the top-level tag this one sits under; null for a top-level tag.</summary>
    public string? Parent { get; set; }

    /// <summary>How repositories and scan roots refer to this tag (see <see cref="TagPath"/>).</summary>
    [YamlIgnore, JsonIgnore]
    public string Path => TagPath.Combine(Parent, Name);

    [YamlIgnore, JsonIgnore]
    public bool IsTopLevel => Parent is null;

    /// <summary>#RRGGBB</summary>
    public string Color { get; set; } = "#3B82F6";

    /// <summary>Place among the tags of its level (and parent) when dragged there; the ones without come last.</summary>
    public int? Order { get; set; }
}

public sealed class RepoSettings
{
    /// <summary>The repository's own tag as stored: a list of at most one.</summary>
    public List<string> Tags { get; set; } = [];

    /// <summary>The repository's own tag; null = the one of its parent or scan root (see <see cref="RepoTags"/>).</summary>
    [YamlIgnore, JsonIgnore]
    public string? Tag
    {
        get => Tags.FirstOrDefault();
        set => Tags = value is null ? [] : [value];
    }

    /// <summary>null = use the global setting.</summary>
    public PushScope? PushScope { get; set; }

    /// <summary>Remote every branch is compared with (e.g. "myfork"); null = detect.</summary>
    public string? PushRemote { get; set; }

    /// <summary>Per-branch push target, branch name → "remote/branch".</summary>
    public Dictionary<string, string> BranchTargets { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Do not report unpushed commits for this repository (e.g. a local-only repo).</summary>
    public bool SkipPushCheck { get; set; }

    /// <summary>Local branches left out of the push checks (not reported as unpushed or behind).</summary>
    public List<string> IgnoredBranches { get; set; } = [];

    /// <summary>List the repository's linked worktrees below it.</summary>
    public bool ShowWorktrees { get; set; }

    /// <summary>Name shown in ChinoRepoManager only; null = the folder name.</summary>
    public string? DisplayName { get; set; }

    [YamlIgnore, JsonIgnore]
    public bool IsEmpty =>
        Tags.Count == 0 && PushScope is null && string.IsNullOrEmpty(PushRemote) &&
        BranchTargets.Count == 0 && !SkipPushCheck && DisplayName is null &&
        IgnoredBranches.Count == 0 && !ShowWorktrees;
}

public sealed class UiState
{
    public double Width { get; set; } = 1440;
    public double Height { get; set; } = 860;
    public double Left { get; set; } = double.NaN;
    public double Top { get; set; } = double.NaN;
    public bool Maximized { get; set; }
    public double DetailWidth { get; set; } = 380;
    /// <summary>The list is grouped by tag (set in the settings window).</summary>
    public bool GroupByTag { get; set; } = true;
    public bool CardView { get; set; }
    public List<string> Collapsed { get; set; } = [];
    public List<string> CollapsedGroups { get; set; } = [];

    /// <summary>Top-level tags whose second-level tags are folded away in the side bar.</summary>
    public List<string> CollapsedTags { get; set; } = [];

    /// <summary>
    /// The side bar's tag entry when the window was last closed: AllTags, Untagged or "tag:" + tag path;
    /// null = nothing remembered.
    /// </summary>
    public string? SelectedTag { get; set; }
}
