using ChinoRepoManager.Core.Git;

namespace ChinoRepoManager.Core.Model;

public enum RepoKind
{
    /// <summary>A repository found directly under a scan root.</summary>
    Repository,
    /// <summary>An independent repository inside another one (not a submodule).</summary>
    Nested,
    Submodule,
    /// <summary>A linked worktree (git worktree add).</summary>
    Worktree,
}

/// <summary>A working tree found by discovery.</summary>
public sealed class RepoEntry
{
    public string Path { get; set; } = "";
    public RepoKind Kind { get; set; }
    public string? ParentPath { get; set; }

    /// <summary>The scan root that found it (tags of the root are inherited); empty when no root did.</summary>
    public string RootPath { get; set; } = "";

    /// <summary>On the list of repositories added one by one.</summary>
    public bool Added { get; set; }

    /// <summary>Its linked worktrees, listed or not; ones removed from the list are left out.</summary>
    public int WorktreeCount { get; set; }

    public override string ToString() => $"{Kind} {Path}";
}

public enum BranchSyncState
{
    Unknown,
    /// <summary>Same commit as the push target.</summary>
    Synced,
    /// <summary>Local has commits the target lacks.</summary>
    Ahead,
    /// <summary>The target has commits the local branch lacks.</summary>
    Behind,
    Diverged,
    /// <summary>The target branch does not exist (never pushed, or not fetched).</summary>
    Unpublished,
    /// <summary>The repository has no remote at all.</summary>
    NoRemote,
}

public enum PushTargetSource
{
    None,
    /// <summary>Set for this branch in ChinoRepoManager.</summary>
    ConfiguredBranch,
    /// <summary>Remote set for the whole repository in ChinoRepoManager.</summary>
    ConfiguredRemote,
    /// <summary>git config branch.&lt;name&gt;.pushRemote</summary>
    GitPushRemote,
    /// <summary>git config remote.pushDefault</summary>
    GitPushDefault,
    /// <summary>The branch's upstream (branch.&lt;name&gt;.remote / merge).</summary>
    Upstream,
    /// <summary>origin, or the only remote, with the same branch name.</summary>
    Default,
}

public enum RemoteCheckState
{
    /// <summary>ls-remote has not been run (or the local branch moved since).</summary>
    NotChecked,
    InSync,
    /// <summary>Remote is an ancestor of local: local has unpushed commits.</summary>
    LocalAhead,
    /// <summary>Local is an ancestor of remote: the remote has new commits.</summary>
    RemoteAhead,
    Diverged,
    /// <summary>The remote has commits we have never fetched.</summary>
    RemoteHasUnknownCommits,
    /// <summary>The branch does not exist on the remote.</summary>
    MissingOnRemote,
    Error,
}

public sealed class BranchStatus
{
    public string Name { get; set; } = "";
    public string Oid { get; set; } = "";
    public bool IsCurrent { get; set; }

    public string? TargetRemote { get; set; }
    public string? TargetBranch { get; set; }
    public PushTargetSource TargetSource { get; set; }

    public BranchSyncState State { get; set; }

    /// <summary>Commits not on the target (for Unpublished: not on any branch of the target remote).</summary>
    public int Ahead { get; set; }
    public int Behind { get; set; }

    public RemoteCheckState RemoteState { get; set; }
    public string? RemoteOid { get; set; }
    public int? RemoteAhead { get; set; }
    public int? RemoteBehind { get; set; }
    public DateTime? RemoteCheckedAt { get; set; }
    public string? RemoteError { get; set; }

    /// <summary>Left out of the checks by the repository's settings: listed, but never reported.</summary>
    public bool Ignored { get; set; }

    public string? Target => TargetRemote is null ? null : $"{TargetRemote}/{TargetBranch}";

    /// <summary>Has commits that are not on the push target, judging from local data.</summary>
    public bool HasUnpushed => !Ignored && (
        State is BranchSyncState.Ahead or BranchSyncState.Diverged or BranchSyncState.NoRemote ||
        (State == BranchSyncState.Unpublished && Ahead > 0));

    /// <summary>The live remote check says something local is not on the remote.</summary>
    public bool RemoteSaysUnpushed => !Ignored && (
        RemoteState is RemoteCheckState.LocalAhead or RemoteCheckState.Diverged ||
        (RemoteState == RemoteCheckState.MissingOnRemote && Ahead > 0));

    public bool RemoteHasUpdates => !Ignored &&
        RemoteState is RemoteCheckState.RemoteAhead or RemoteCheckState.Diverged
            or RemoteCheckState.RemoteHasUnknownCommits;

    /// <summary>The push target has commits this branch lacks: known locally (behind) or from the live check.</summary>
    public bool HasUpstreamUpdates => !Ignored && (Behind > 0 || RemoteHasUpdates);
}

public sealed record FileChange(string Code, string Path);

public sealed class RepoStatus
{
    public DateTime ScannedAt { get; set; }
    public string? Error { get; set; }

    public string? Branch { get; set; }
    public bool Detached { get; set; }
    public string? HeadOid { get; set; }
    public bool Unborn { get; set; }
    public RepoOperation Operation { get; set; }

    public int Staged { get; set; }
    public int Modified { get; set; }
    public int Untracked { get; set; }
    public int Conflicts { get; set; }
    public int Stashes { get; set; }

    /// <summary>First changed files (capped) for the detail view.</summary>
    public List<FileChange> Changes { get; set; } = [];
    public int TotalChanges { get; set; }

    /// <summary>Commits reachable only from a detached HEAD (would be lost on checkout).</summary>
    public int DetachedOrphanCommits { get; set; }

    public bool PushChecked { get; set; }

    /// <summary>Branches were compared, but unpushed commits are not reported (the repository's setting).</summary>
    public bool PushIgnored { get; set; }
    public List<string> Remotes { get; set; } = [];

    /// <summary>Remote name → web page, for remotes whose (fetch) url <see cref="Git.RemoteWebPage"/> understands.</summary>
    public Dictionary<string, string> RemotePages { get; set; } = new(StringComparer.Ordinal);

    public List<BranchStatus> Branches { get; set; } = [];

    /// <summary>"remote/branch" names known locally, for the push-target picker.</summary>
    public List<string> RemoteBranches { get; set; } = [];

    public DateTime? RemoteCheckedAt { get; set; }
    public string? RemoteError { get; set; }

    public bool HasUncommitted(bool countUntracked, bool countStash) =>
        Staged + Modified + Conflicts > 0 ||
        (countUntracked && Untracked > 0) ||
        (countStash && Stashes > 0) ||
        Operation != RepoOperation.None;

    public bool HasUnpushed =>
        PushChecked && !PushIgnored &&
        (Branches.Any(b => b.HasUnpushed || b.RemoteSaysUnpushed) || DetachedOrphanCommits > 0);

    public bool RemoteHasUpdates => Branches.Any(b => b.RemoteHasUpdates);

    /// <summary>A checked branch's push target (usually its upstream) has commits to pull.</summary>
    public bool HasUpstreamUpdates => PushChecked && Branches.Any(b => b.HasUpstreamUpdates);
}
