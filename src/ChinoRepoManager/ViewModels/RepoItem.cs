using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using ChinoRepoManager.Core;
using ChinoRepoManager.Core.Config;
using ChinoRepoManager.Core.Git;
using ChinoRepoManager.Core.Model;
using ChinoRepoManager.Localization;
using Wpf.Ui.Controls;

namespace ChinoRepoManager.ViewModels;

/// <summary>One discovered working tree: a node of the repository tree with everything the list shows.</summary>
public sealed partial class RepoItem : ObservableObject
{
    public RepoItem(MainViewModel owner, RepoEntry entry)
    {
        Owner = owner;
        Entry = entry;
    }

    public MainViewModel Owner { get; }
    public RepoEntry Entry { get; private set; }
    public RepoStatus? Status { get; private set; }

    public RepoItem? Parent { get; set; }
    public List<RepoItem> Children { get; } = [];
    public int Level { get; set; }

    [ObservableProperty]
    private bool _isExpanded = true;

    [ObservableProperty]
    private bool _isBusy;

    partial void OnIsExpandedChanged(bool value)
    {
        OnPropertyChanged(nameof(KindIcon));
        OnPropertyChanged(nameof(IsFolded));
        Owner.OnItemExpandedChanged(this);
    }

    // ------------------------------------------------------------ identity

    public string Path => Entry.Path;
    public bool HasChildren => Children.Count > 0;
    public double IndentWidth => Level * 20;

    /// <summary>The name set in Chino Repo Manager, or else <see cref="DefaultName"/>.</summary>
    public string Name => DisplayName ?? DefaultName;

    /// <summary>Name given in Chino Repo Manager only (repository settings); null when none.</summary>
    public string? DisplayName { get; private set; }

    public bool HasDisplayName => DisplayName is not null;

    /// <summary>Tooltip of a renamed repository: its original name.</summary>
    public string? NameTip => DisplayName is null ? null : Loc.F("OriginalName", DefaultName);

    /// <summary>Folder name; children inside their parent show the relative path (e.g. libs/core).</summary>
    public string DefaultName
    {
        get
        {
            if (Parent is not null && Entry.Kind != RepoKind.Worktree && PathUtil.IsUnder(Path, Parent.Path))
                return PathUtil.RelativeGit(Parent.Path, Path);
            return PathUtil.Name(Path);
        }
    }

    public string? KindLabel => Entry.Kind switch
    {
        RepoKind.Submodule => Loc.Get("KindSubmodule"),
        RepoKind.Worktree => Loc.Get("KindWorktree"),
        RepoKind.Nested => Loc.Get("KindNested"),
        _ => null,
    };

    public SymbolRegular KindIcon => Entry.Kind switch
    {
        RepoKind.Submodule => SymbolRegular.Cube24,
        RepoKind.Worktree => SymbolRegular.BranchFork24,
        RepoKind.Nested => SymbolRegular.FolderLink24,
        _ => HasChildren && IsExpanded ? SymbolRegular.FolderOpen24 : SymbolRegular.Folder24,
    };

    /// <summary>Has children that are folded away: the icon is filled.</summary>
    public bool IsFolded => HasChildren && !IsExpanded;

    // ------------------------------------------------------------ derived state (rebuilt by Recompute)

    public Severity Severity { get; private set; }
    public Brush StatusBrush => Palette.For(Severity);
    public bool HasUncommitted { get; private set; }
    public bool HasUnpushed { get; private set; }
    public bool HasRemoteUpdates { get; private set; }
    public bool HasUpstreamUpdates { get; private set; }
    public bool HasError { get; private set; }
    public bool HasIssue => HasUncommitted || HasUnpushed || HasError;

    public string BranchText { get; private set; } = "";
    public string? OperationText { get; private set; }
    public IReadOnlyList<Chip> ChangeChips { get; private set; } = [];
    public IReadOnlyList<Chip> PushChips { get; private set; } = [];
    /// <summary>The repository's tag as a list of at most one.</summary>
    public IReadOnlyList<TagChip> Tags { get; private set; } = [];
    /// <summary>Path of the repository's tag, own or inherited; empty when it has none.</summary>
    public IReadOnlySet<string> TagNames { get; private set; } = new HashSet<string>();

    /// <summary>
    /// The tags a filter finds this repository under: its tag paths plus the top-level tag of each
    /// second-level one.
    /// </summary>
    public IReadOnlySet<string> TagHits { get; private set; } = new HashSet<string>();
    public string StatusTip { get; private set; } = "";

    /// <summary>Issues further down the tree, shown on a collapsed parent.</summary>
    public int DescendantIssueCount => Children.Sum(c => (c.HasIssue ? 1 : 0) + c.DescendantIssueCount);

    public bool ShowChildIssues => !IsExpanded && DescendantIssueCount > 0;
    public string ChildIssueText => Loc.F("ChildIssues", DescendantIssueCount);

    public void UpdateEntry(RepoEntry entry) => Entry = entry;

    public void SetStatus(RepoStatus? status)
    {
        Status = status;
        Recompute();
    }

    public bool SubtreeHasIssue => HasIssue || Children.Any(c => c.SubtreeHasIssue);

    public bool SubtreeHasUpstreamUpdates => HasUpstreamUpdates || Children.Any(c => c.SubtreeHasUpstreamUpdates);

    /// <summary>Tags of this node and every node below it (a tree is grouped by all of them).</summary>
    public IEnumerable<string> SubtreeTagNames => TagNames.Concat(Children.SelectMany(c => c.SubtreeTagNames));

    public IEnumerable<string> SubtreeTagHits => TagHits.Concat(Children.SelectMany(c => c.SubtreeTagHits));

    public bool Matches(string search) =>
        search.Length == 0 ||
        Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
        DefaultName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
        Path.Contains(search, StringComparison.OrdinalIgnoreCase) ||
        BranchText.Contains(search, StringComparison.OrdinalIgnoreCase);

    public void Recompute()
    {
        var cfg = Owner.Config;
        var s = Status;
        var settings = cfg.FindRepo(Path);
        DisplayName = settings?.DisplayName;

        // one tag: its own, or the one of its parent or scan root
        var tag = Owner.TagOf(Path);
        Tags = tag.Tag is { } t ? [new TagChip(t, Owner.TagBrush(t), !tag.Own)] : [];
        var names = new HashSet<string>(Tags.Select(c => c.Name), TagPath.Comparer);
        TagNames = names;
        var hits = new HashSet<string>(names, TagPath.Comparer);
        foreach (var n in names)
            if (TagPath.Split(n).Parent is { } parent) hits.Add(parent);
        TagHits = hits;

        var change = new List<Chip>();
        var push = new List<Chip>();
        HasError = s?.Error is not null || s?.Conflicts > 0;
        HasUncommitted = s?.HasUncommitted(cfg.CountUntracked, cfg.CountStash) == true;
        HasUnpushed = s?.HasUnpushed == true;
        HasRemoteUpdates = s?.RemoteHasUpdates == true;
        HasUpstreamUpdates = s?.HasUpstreamUpdates == true;
        OperationText = s is null || s.Operation == RepoOperation.None ? null : Loc.Get("Op" + s.Operation);

        if (s is null)
        {
            BranchText = "—";
            change.Add(new Chip(Loc.Get("NotScanned"), ChipKind.Neutral));
        }
        else
        {
            BranchText = s.Detached
                ? $"HEAD@{(s.HeadOid is { Length: >= 7 } oid ? oid[..7] : "?")}"
                : s.Branch ?? "—";
            if (s.Unborn) BranchText += " " + Loc.Get("Unborn");

            if (s.Error is not null)
            {
                change.Add(new Chip(Loc.Get("ChipError"), ChipKind.Danger, s.Error));
            }
            else
            {
                if (OperationText is not null) change.Add(new Chip(OperationText, ChipKind.Danger));
                if (s.Conflicts > 0) change.Add(new Chip(Loc.F("ChipConflicts", s.Conflicts), ChipKind.Danger));
                if (s.Staged > 0) change.Add(new Chip(Loc.F("ChipStaged", s.Staged), ChipKind.Warning));
                if (s.Modified > 0) change.Add(new Chip(Loc.F("ChipModified", s.Modified), ChipKind.Warning));
                if (s.Untracked > 0)
                    change.Add(new Chip(Loc.F("ChipUntracked", s.Untracked), cfg.CountUntracked ? ChipKind.Warning : ChipKind.Neutral));
                if (s.Stashes > 0)
                    change.Add(new Chip(Loc.F("ChipStash", s.Stashes), cfg.CountStash ? ChipKind.Warning : ChipKind.Neutral));
                if (change.Count == 0) change.Add(new Chip(Loc.Get("ChipClean"), ChipKind.Success));
                BuildPushChips(s, settings?.SkipPushCheck == true, push);
            }
        }

        ChangeChips = change;
        PushChips = push;
        Severity = s is null ? Severity.Unknown
            : HasError ? Severity.Error
            : HasUncommitted ? Severity.Uncommitted
            : HasUnpushed ? Severity.Unpushed
            : HasRemoteUpdates ? Severity.RemoteUpdates
            : Severity.Clean;
        StatusTip = Loc.Get("Sev" + Severity);

        OnPropertyChanged(string.Empty);
    }

    private static void BuildPushChips(RepoStatus s, bool skipped, List<Chip> push)
    {
        // With push checking off, unpushed commits are not shown, but upstream updates still are.
        if (skipped) push.Add(new Chip(Loc.Get("ChipPushSkipped"), ChipKind.Neutral));
        if (!s.PushChecked) return;

        if (!skipped && s.DetachedOrphanCommits > 0)
            push.Add(new Chip(Loc.F("ChipOrphan", s.DetachedOrphanCommits), ChipKind.Info, Loc.Get("TipOrphan")));

        var tracked = s.Branches.Count(b => !b.Ignored);
        if (s.Remotes.Count == 0 && tracked > 0)
        {
            if (!skipped) push.Add(new Chip(Loc.Get("ChipNoRemote"), ChipKind.Info, Loc.Get("TipNoRemote")));
            return;
        }

        var current = s.Branches.FirstOrDefault(b => b.IsCurrent);
        if (current is { Ignored: true })
            push.Add(new Chip(Loc.Get("ChipBranchIgnored"), ChipKind.Neutral, Loc.Get("TipBranchIgnored")));
        else if (current is not null)
        {
            var ahead = current.RemoteState is RemoteCheckState.LocalAhead or RemoteCheckState.Diverged
                ? current.RemoteAhead ?? current.Ahead
                : current.Ahead;
            if (!skipped)
            {
                if (current.State == BranchSyncState.Unpublished && current.Ahead > 0)
                    push.Add(new Chip(Loc.F("ChipUnpublished", current.Ahead), ChipKind.Info, Tip(current)));
                else if (current.HasUnpushed || current.RemoteSaysUnpushed)
                    push.Add(new Chip($"↑{ahead}", ChipKind.Info, Tip(current)));
            }
            if (current.Behind > 0)
                push.Add(new Chip($"↓{current.Behind}", ChipKind.Neutral, Tip(current)));
        }

        var others = skipped ? [] : s.Branches.Where(b => !b.IsCurrent && (b.HasUnpushed || b.RemoteSaysUnpushed)).ToList();
        if (others.Count > 0)
            push.Add(new Chip(Loc.F("ChipOtherBranches", others.Count), ChipKind.Info,
                string.Join("\n", others.Select(b => $"{b.Name}: ↑{b.Ahead}  → {b.Target ?? Loc.Get("AnyRemote")}"))));

        if (s.RemoteHasUpdates)
            push.Add(new Chip(Loc.Get("ChipRemoteUpdates"), ChipKind.Accent,
                string.Join("\n", s.Branches.Where(b => b.RemoteHasUpdates).Select(b => $"{b.Name} ← {b.Target}"))));
        if (s.RemoteError is not null)
            push.Add(new Chip(Loc.Get("ChipRemoteError"), ChipKind.Danger, s.RemoteError));

        if (push.Count == 0 && tracked > 0)
            push.Add(new Chip(Loc.Get("ChipPushed"), ChipKind.Success,
                s.RemoteCheckedAt is null ? Loc.Get("TipLocalOnly") : Loc.F("TipRemoteChecked", s.RemoteCheckedAt)));
    }

    private static string Tip(BranchStatus b) =>
        b.Target is null
            ? $"{b.Name} → {Loc.Get("AnyRemote")}"
            : $"{b.Name} → {b.Target} ({Loc.Get("Src" + b.TargetSource)})";
}
