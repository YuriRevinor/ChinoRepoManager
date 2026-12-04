using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ChinoRepoManager.Core.Config;
using ChinoRepoManager.Core.Model;
using ChinoRepoManager.Localization;

namespace ChinoRepoManager.ViewModels;

/// <summary>Right-hand panel for the selected repository. Rebuilt whenever its status changes.</summary>
public sealed partial class RepoDetailViewModel : ObservableObject
{
    private readonly bool _ready;

    public RepoDetailViewModel(MainViewModel owner, RepoItem item)
    {
        Owner = owner;
        Item = item;
        var s = item.Status;
        var settings = owner.Config.FindRepo(item.Path);

        Branches = s?.Branches.Select(b => new BranchRowViewModel(this, b, s, settings)).ToList() ?? [];

        var remotes = s?.Remotes ?? [];
        var remoteOptions = new List<Option<string?>> { new(null, Loc.Get("Auto")) };
        remoteOptions.AddRange(remotes.Select(r => new Option<string?>(r, r)));
        if (settings?.PushRemote is { Length: > 0 } pr && !remotes.Contains(pr))
            remoteOptions.Add(new Option<string?>(pr, Loc.F("MissingRemote", pr)));
        PushRemoteOptions = remoteOptions;
        _selectedPushRemote = remoteOptions.First(o => o.Value == (string.IsNullOrEmpty(settings?.PushRemote) ? null : settings.PushRemote));

        var globalScope = Loc.Get(owner.Config.PushScope == PushScope.AllBranches ? "ScopeAll" : "ScopeCurrent");
        ScopeOptions =
        [
            new(null, Loc.F("ScopeFollowGlobal", globalScope)),
            new(PushScope.AllBranches, Loc.Get("ScopeAll")),
            new(PushScope.CurrentBranch, Loc.Get("ScopeCurrent")),
        ];
        _selectedScope = ScopeOptions.First(o => o.Value == settings?.PushScope);
        _skipPushCheck = settings?.SkipPushCheck == true;
        // Open when this repository has its own values, unless the user already chose.
        _isRepoSettingsExpanded = owner.RepoSettingsExpanded ??
            (settings is not null && (!string.IsNullOrWhiteSpace(settings.PushRemote) || settings.PushScope is not null || settings.SkipPushCheck));

        OwnTags = item.Tags.Where(t => !t.Inherited).ToList();
        InheritedTags = item.Tags.Where(t => t.Inherited).ToList();
        TagSuggestions = owner.AllTagNames
            .Where(n => !item.TagNames.Contains(n))
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
        // Origin gets its own button; so does a lone remote when there is no origin. The rest go in a drop-down.
        var (origin, others) = RemotePage.Split(s?.GitHubPages);
        MainPage = origin ?? (others.Count == 1 ? others[0] : null);
        MorePages = MainPage is null || origin is not null ? others : [];
        MorePagesLabel = Loc.Get(MainPage is null ? "BtnRemotePages" : "BtnOtherRemotes");
        _ready = true;
    }

    public MainViewModel Owner { get; }
    public RepoItem Item { get; }
    public RepoStatus? Status => Item.Status;

    public string Name => Item.Name;
    public string Path => Item.Path;
    public string? KindLabel => Item.KindLabel;
    public bool HasKind => KindLabel is not null;
    public bool IsWorktree => Item.Entry.Kind == RepoKind.Worktree;

    public string? Error => Status?.Error;
    public bool HasError => Error is not null;
    public bool HasGitExtensions => Owner.GitExtensionsExe is not null;

    /// <summary>The remote whose page has a button of its own (origin, or the only remote).</summary>
    public RemotePage? MainPage { get; }
    public bool HasMainPage => MainPage is not null;
    /// <summary>The remotes listed in the drop-down button.</summary>
    public IReadOnlyList<RemotePage> MorePages { get; }
    public bool HasMorePages => MorePages.Count > 0;
    public string MorePagesLabel { get; }

    public string ScannedText => Status is null ? Loc.Get("NotScanned") : Loc.F("ScannedAt", Status.ScannedAt);

    // ------------------------------------------------------------ working tree

    public IReadOnlyList<Chip> ChangeChips => Item.ChangeChips;

    public string CountsText => Status is null
        ? ""
        : Loc.F("Counts", Status.Staged, Status.Modified, Status.Untracked, Status.Conflicts, Status.Stashes);

    public IReadOnlyList<FileChange> Changes => Status?.Changes ?? [];
    public bool HasChanges => Changes.Count > 0;

    public string? MoreChangesText =>
        Status is { } s && s.TotalChanges > s.Changes.Count ? Loc.F("MoreChanges", s.TotalChanges - s.Changes.Count) : null;

    public string? OperationText => Item.OperationText;

    // ------------------------------------------------------------ branches and push

    public IReadOnlyList<BranchRowViewModel> Branches { get; }
    public bool HasBranches => Branches.Count > 0;

    public string PushInfoText =>
        SkipPushCheck ? Loc.Get("PushSkippedInfo")
        : Status is not { PushChecked: true } ? ""
        : Status.RemoteCheckedAt is { } t ? Loc.F("RemoteCheckedAt", t)
        : Loc.Get("RemoteNotChecked");

    public string? RemoteErrorText => Status?.RemoteError;
    public bool HasRemoteError => RemoteErrorText is not null;

    public string? NoticeText =>
        Status is null ? null
        : Status.DetachedOrphanCommits > 0 ? Loc.F("OrphanInfo", Status.DetachedOrphanCommits)
        : Status.PushChecked && Status.Remotes.Count == 0 ? Loc.Get("TipNoRemote")
        : IsWorktree ? Loc.Get("WorktreeScopeInfo")
        : null;

    public bool HasNotice => NoticeText is not null;

    public IReadOnlyList<Option<string?>> PushRemoteOptions { get; }
    public IReadOnlyList<Option<PushScope?>> ScopeOptions { get; }

    [ObservableProperty] private Option<string?> _selectedPushRemote;
    [ObservableProperty] private Option<PushScope?> _selectedScope;
    [ObservableProperty] private bool _skipPushCheck;
    [ObservableProperty] private bool _isRepoSettingsExpanded;

    partial void OnIsRepoSettingsExpandedChanged(bool value)
    {
        if (_ready) Owner.RepoSettingsExpanded = value;
    }

    partial void OnSelectedPushRemoteChanged(Option<string?> value)
    {
        if (!_ready) return;
        Owner.Config.GetOrAddRepo(Path).PushRemote = value.Value;
        _ = Owner.OnRepoSettingsChangedAsync(Item, reinspect: true);
    }

    partial void OnSelectedScopeChanged(Option<PushScope?> value)
    {
        if (!_ready) return;
        Owner.Config.GetOrAddRepo(Path).PushScope = value.Value;
        _ = Owner.OnRepoSettingsChangedAsync(Item, reinspect: true);
    }

    partial void OnSkipPushCheckChanged(bool value)
    {
        if (!_ready) return;
        Owner.Config.GetOrAddRepo(Path).SkipPushCheck = value;
        _ = Owner.OnRepoSettingsChangedAsync(Item, reinspect: true);
    }

    internal void SetBranchTracked(string branch, bool tracked)
    {
        var ignored = Owner.Config.GetOrAddRepo(Path).IgnoredBranches;
        ignored.Remove(branch);
        if (!tracked) ignored.Add(branch);
        _ = Owner.OnRepoSettingsChangedAsync(Item, reinspect: true);
    }

    internal void SetBranchTarget(string branch, string? target)
    {
        var targets = Owner.Config.GetOrAddRepo(Path).BranchTargets;
        if (string.IsNullOrEmpty(target)) targets.Remove(branch);
        else targets[branch] = target;
        _ = Owner.OnRepoSettingsChangedAsync(Item, reinspect: true);
    }

    // ------------------------------------------------------------ tags

    public IReadOnlyList<TagChip> OwnTags { get; }
    public IReadOnlyList<TagChip> InheritedTags { get; }
    public bool HasInheritedTags => InheritedTags.Count > 0;
    public IReadOnlyList<string> TagSuggestions { get; }

    [ObservableProperty] private string _newTag = "";

    [RelayCommand]
    private void AddTag()
    {
        var name = NewTag.Trim();
        if (name.Length == 0) return;
        var tags = Owner.Config.GetOrAddRepo(Path).Tags;
        if (!tags.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            // Reuse the spelling of an existing tag.
            var existing = Owner.Config.Tags.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
            if (existing is null)
                Owner.Config.Tags.Add(new TagDefinition { Name = name, Color = Owner.NextTagColor() });
            tags.Add(existing?.Name ?? name);
        }
        NewTag = "";
        _ = Owner.OnRepoSettingsChangedAsync(Item, reinspect: false);
    }

    [RelayCommand]
    private void RemoveTag(string? name)
    {
        if (name is null) return;
        Owner.Config.GetOrAddRepo(Path).Tags.RemoveAll(t => string.Equals(t, name, StringComparison.OrdinalIgnoreCase));
        _ = Owner.OnRepoSettingsChangedAsync(Item, reinspect: false);
    }
}

/// <summary>One checked branch in the detail panel, with an editable push target.</summary>
public sealed partial class BranchRowViewModel : ObservableObject
{
    private readonly RepoDetailViewModel _parent;
    private readonly bool _ready;

    public BranchRowViewModel(RepoDetailViewModel parent, BranchStatus b, RepoStatus s, RepoSettings? settings)
    {
        _parent = parent;
        Branch = b;

        var options = new List<Option<string?>> { new(null, Loc.Get("Auto")) };
        options.AddRange(s.RemoteBranches.Select(r => new Option<string?>(r, r)));
        string? configured = null;
        if (settings?.BranchTargets.TryGetValue(b.Name, out var c) == true && !string.IsNullOrEmpty(c))
        {
            configured = c;
            if (!s.RemoteBranches.Contains(c)) options.Add(new Option<string?>(c, c));
        }
        TargetOptions = options;
        _selectedTarget = options.First(o => o.Value == configured);
        _isTracked = !b.Ignored;
        _ready = true;
    }

    public BranchStatus Branch { get; }
    public string Name => Branch.Name;
    public bool IsCurrent => Branch.IsCurrent;
    public string TargetText => Branch.Target ?? Loc.Get("AnyRemote");
    public string SourceText => Loc.Get("Src" + Branch.TargetSource);

    /// <summary>Off: the branch is left out of the push checks (repository setting).</summary>
    [ObservableProperty] private bool _isTracked;

    partial void OnIsTrackedChanged(bool value)
    {
        if (_ready) _parent.SetBranchTracked(Name, value);
    }

    public bool IsIgnored => Branch.Ignored;

    public Chip StateChip => Branch.Ignored
        ? new Chip(Loc.Get("ChipBranchIgnored"), ChipKind.Neutral, Loc.Get("TipBranchIgnored"))
        : Branch.State switch
    {
        BranchSyncState.Synced => new Chip(Loc.Get("StateSynced"), ChipKind.Success),
        BranchSyncState.Ahead => new Chip($"↑{Branch.Ahead}", ChipKind.Info, Loc.Get("TipAhead")),
        BranchSyncState.Behind => new Chip($"↓{Branch.Behind}", ChipKind.Neutral, Loc.Get("TipBehind")),
        BranchSyncState.Diverged => new Chip($"↑{Branch.Ahead} ↓{Branch.Behind}", ChipKind.Info, Loc.Get("TipDiverged")),
        BranchSyncState.Unpublished when Branch.Ahead > 0 =>
            new Chip(Loc.F("ChipUnpublished", Branch.Ahead), ChipKind.Info, Loc.Get("TipUnpublished")),
        BranchSyncState.Unpublished => new Chip(Loc.Get("StateUnpublishedEmpty"), ChipKind.Neutral, Loc.Get("TipUnpublishedEmpty")),
        BranchSyncState.NoRemote => new Chip(Loc.Get("ChipNoRemote"), ChipKind.Info),
        _ => new Chip("?", ChipKind.Neutral),
    };

    public Chip? RemoteChip => Branch.RemoteState switch
    {
        RemoteCheckState.InSync => new Chip(Loc.Get("RemoteInSync"), ChipKind.Success),
        RemoteCheckState.LocalAhead => new Chip(Loc.F("RemoteLocalAhead", Branch.RemoteAhead), ChipKind.Info),
        RemoteCheckState.RemoteAhead => new Chip(Loc.F("RemoteAheadN", Branch.RemoteBehind), ChipKind.Accent),
        RemoteCheckState.Diverged => new Chip(Loc.F("RemoteDiverged", Branch.RemoteAhead, Branch.RemoteBehind), ChipKind.Accent),
        RemoteCheckState.RemoteHasUnknownCommits => new Chip(Loc.Get("RemoteUnknownCommits"), ChipKind.Accent, Loc.Get("TipUnknownCommits")),
        RemoteCheckState.MissingOnRemote => new Chip(Loc.Get("RemoteMissing"), Branch.Ahead > 0 ? ChipKind.Info : ChipKind.Neutral),
        RemoteCheckState.Error => new Chip(Loc.Get("ChipRemoteError"), ChipKind.Danger, Branch.RemoteError),
        _ => null,
    };

    public bool HasRemoteChip => RemoteChip is not null;

    public IReadOnlyList<Option<string?>> TargetOptions { get; }

    [ObservableProperty] private Option<string?> _selectedTarget;

    partial void OnSelectedTargetChanged(Option<string?> value)
    {
        if (_ready) _parent.SetBranchTarget(Name, value.Value);
    }
}
