using ChinoRepoManager.Core.Config;
using ChinoRepoManager.Core.Git;
using ChinoRepoManager.Core.Model;

namespace ChinoRepoManager.Core.Scanning;

public sealed class InspectOptions
{
    public bool CountUntracked { get; init; } = true;
    public PushScope PushScope { get; init; } = PushScope.AllBranches;
    public RepoSettings? Settings { get; init; }

    public static InspectOptions For(AppConfig config, RepoEntry entry) => new()
    {
        CountUntracked = config.CountUntracked,
        PushScope = config.PushScope,
        Settings = config.FindRepo(entry.Path),
    };
}

/// <summary>
/// Reads the state of one working tree. Local inspection never touches the network;
/// <see cref="CheckRemoteAsync"/> runs read-only <c>git ls-remote</c>;
/// <see cref="FetchAsync"/> is the only call that changes anything (remote-tracking refs).
/// </summary>
public sealed class RepoInspector(GitRunner git)
{
    public GitRunner Git => git;

    // ------------------------------------------------------------------ local

    public async Task<RepoStatus> InspectAsync(
        RepoEntry entry, InspectOptions options, RepoStatus? previous, CancellationToken ct)
    {
        var s = new RepoStatus { ScannedAt = DateTime.Now };
        try
        {
            if (!Directory.Exists(entry.Path))
            {
                s.Error = "Folder not found";
                return s;
            }
            var info = GitDirInfo.Resolve(entry.Path);
            if (info is null)
            {
                s.Error = "Not a git working tree";
                return s;
            }
            s.Operation = info.ReadOperation();

            List<string> args =
            [
                "status", "--porcelain=v2", "--branch", "-z",
                // Changed content inside a submodule is reported by the submodule itself;
                // a moved submodule commit still shows here.
                "--ignore-submodules=dirty",
                options.CountUntracked ? "--untracked-files=normal" : "--untracked-files=no",
            ];
            // Linked worktrees share the stash with their main worktree: count it once.
            if (entry.Kind != RepoKind.Worktree) args.Add("--show-stash");

            var status = await git.RunAsync(entry.Path, args, null, ct).ConfigureAwait(false);
            if (!status.Ok)
            {
                s.Error = status.ErrorText;
                return s;
            }
            StatusParser.Parse(status.StdOut, s);

            // Branches are compared even when unpushed commits are not reported: upstream updates still matter.
            await AnalyzePushAsync(entry, s, options, ct).ConfigureAwait(false);
            CarryOverRemote(previous, s);
            s.PushIgnored = options.Settings?.SkipPushCheck == true;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            s.Error = ex.Message;
        }
        return s;
    }

    private sealed record LocalBranch(string Name, string Oid, string? Upstream);

    private async Task AnalyzePushAsync(RepoEntry entry, RepoStatus s, InspectOptions o, CancellationToken ct)
    {
        var refsTask = git.RunAsync(entry.Path,
            ["for-each-ref", "--format=%(refname)%09%(objectname)%09%(upstream)", "refs/heads", "refs/remotes"],
            null, ct);
        var configTask = git.RunAsync(entry.Path,
            ["config", "-z", "--get-regexp", @"^(remote\..+\.url|remote\.pushdefault|branch\..+\.pushremote)$"],
            null, ct);
        var refs = await refsTask.ConfigureAwait(false);
        var config = await configTask.ConfigureAwait(false);
        if (!refs.Ok)
        {
            s.Error = refs.ErrorText;
            return;
        }

        // ---- remotes and push configuration (exit code 1 = nothing matched)
        var remotes = new List<string>();
        string? pushDefault = null;
        var branchPushRemote = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in ParseConfigZ(config.StdOut))
        {
            if (key.StartsWith("remote.", StringComparison.Ordinal) && key.EndsWith(".url", StringComparison.Ordinal))
            {
                var name = key[7..^4];
                if (!remotes.Contains(name))
                {
                    remotes.Add(name);
                    // Only the derived page is kept: the url itself may carry credentials.
                    if (GitHubRemote.ToWebUrl(value) is { } page) s.GitHubPages[name] = page;
                }
            }
            else if (key == "remote.pushdefault")
            {
                pushDefault = value;
            }
            else if (key.StartsWith("branch.", StringComparison.Ordinal) && key.EndsWith(".pushremote", StringComparison.Ordinal))
            {
                branchPushRemote[key[7..^11]] = value;
            }
        }

        // ---- refs
        var locals = new List<LocalBranch>();
        var remoteRefs = new Dictionary<string, string>(StringComparer.Ordinal); // "remote/branch" → oid
        foreach (var line in refs.StdOut.Split('\n'))
        {
            var parts = line.TrimEnd('\r').Split('\t');
            if (parts.Length < 2) continue;
            var refName = parts[0];
            if (refName.StartsWith("refs/heads/", StringComparison.Ordinal))
            {
                locals.Add(new LocalBranch(refName[11..], parts[1], parts.Length > 2 && parts[2].Length > 0 ? parts[2] : null));
            }
            else if (refName.StartsWith("refs/remotes/", StringComparison.Ordinal) &&
                     !refName.EndsWith("/HEAD", StringComparison.Ordinal))
            {
                remoteRefs[refName[13..]] = parts[1];
            }
        }

        s.Remotes = remotes;
        s.RemoteBranches = [.. remoteRefs.Keys.Order(StringComparer.OrdinalIgnoreCase)];
        s.PushChecked = true;

        // ---- which branches
        var scope = entry.Kind == RepoKind.Worktree
            ? PushScope.CurrentBranch // the main worktree already reports the shared branches
            : o.Settings?.PushScope ?? o.PushScope;
        var toCheck = scope == PushScope.AllBranches
            ? locals
            : locals.Where(b => b.Name == s.Branch).ToList();

        foreach (var lb in toCheck)
        {
            ct.ThrowIfCancellationRequested();
            var b = new BranchStatus { Name = lb.Name, Oid = lb.Oid, IsCurrent = lb.Name == s.Branch };
            if (o.Settings?.IgnoredBranches.Contains(lb.Name) == true)
            {
                // Listed so it can be tracked again, but neither resolved nor compared.
                b.Ignored = true;
                s.Branches.Add(b);
                continue;
            }
            ResolveTarget(b, lb, o.Settings, remotes, pushDefault, branchPushRemote);
            await CompareAsync(entry.Path, b, remotes, remoteRefs, ct).ConfigureAwait(false);
            s.Branches.Add(b);
        }
        s.Branches.Sort((a, b) =>
            a.IsCurrent != b.IsCurrent ? (a.IsCurrent ? -1 : 1) : string.CompareOrdinal(a.Name, b.Name));

        // ---- commits only a detached HEAD can reach would be lost on the next checkout
        if (s.Detached && s.HeadOid is not null && (remotes.Count > 0 || locals.Count > 0))
        {
            var r = await git.RunAsync(entry.Path,
                ["rev-list", "--count", "HEAD", "--not", "--branches", "--remotes"], null, ct).ConfigureAwait(false);
            if (r.Ok && int.TryParse(r.StdOut.Trim(), out var n)) s.DetachedOrphanCommits = n;
        }
    }

    /// <summary>
    /// Push target, first match wins: ChinoRepoManager branch setting → ChinoRepoManager repository remote →
    /// branch.&lt;b&gt;.pushRemote → remote.pushDefault → upstream → origin (or the only remote).
    /// </summary>
    private static void ResolveTarget(
        BranchStatus b, LocalBranch lb, RepoSettings? settings, List<string> remotes,
        string? pushDefault, Dictionary<string, string> branchPushRemote)
    {
        if (settings?.BranchTargets.TryGetValue(lb.Name, out var configured) == true &&
            SplitRemoteBranch(configured, remotes) is { } t)
        {
            Set(t.Remote, t.Branch, PushTargetSource.ConfiguredBranch);
        }
        else if (!string.IsNullOrWhiteSpace(settings?.PushRemote))
        {
            Set(settings.PushRemote.Trim(), lb.Name, PushTargetSource.ConfiguredRemote);
        }
        else if (branchPushRemote.TryGetValue(lb.Name, out var pr) && pr.Length > 0 && pr != ".")
        {
            Set(pr, lb.Name, PushTargetSource.GitPushRemote);
        }
        else if (!string.IsNullOrEmpty(pushDefault) && pushDefault != ".")
        {
            Set(pushDefault, lb.Name, PushTargetSource.GitPushDefault);
        }
        else if (lb.Upstream?.StartsWith("refs/remotes/", StringComparison.Ordinal) == true &&
                 SplitRemoteBranch(lb.Upstream[13..], remotes) is { } up)
        {
            Set(up.Remote, up.Branch, PushTargetSource.Upstream);
        }
        else if (remotes.Contains("origin"))
        {
            Set("origin", lb.Name, PushTargetSource.Default);
        }
        else if (remotes.Count == 1)
        {
            Set(remotes[0], lb.Name, PushTargetSource.Default);
        }

        void Set(string remote, string branch, PushTargetSource source)
        {
            b.TargetRemote = remote;
            b.TargetBranch = branch;
            b.TargetSource = source;
        }
    }

    /// <summary>Splits "remote/branch", preferring the longest known remote name (remotes may contain '/').</summary>
    public static (string Remote, string Branch)? SplitRemoteBranch(string value, IReadOnlyCollection<string> remotes)
    {
        value = value.Trim();
        if (value.StartsWith("refs/remotes/", StringComparison.Ordinal)) value = value[13..];
        foreach (var r in remotes.OrderByDescending(r => r.Length))
        {
            if (value.Length > r.Length + 1 && value.StartsWith(r + "/", StringComparison.Ordinal))
                return (r, value[(r.Length + 1)..]);
        }
        var slash = value.IndexOf('/');
        return slash > 0 && slash < value.Length - 1 ? (value[..slash], value[(slash + 1)..]) : null;
    }

    private async Task CompareAsync(
        string path, BranchStatus b, List<string> remotes, Dictionary<string, string> remoteRefs, CancellationToken ct)
    {
        if (remotes.Count == 0)
        {
            b.State = BranchSyncState.NoRemote;
            return;
        }

        var local = "refs/heads/" + b.Name;
        if (b.TargetRemote is null)
        {
            // Several remotes and nothing says which one: compare with all of them.
            b.Ahead = await CountAsync(path, ["rev-list", "--count", local, "--not", "--remotes"], ct).ConfigureAwait(false);
            b.State = b.Ahead > 0 ? BranchSyncState.Unpublished : BranchSyncState.Synced;
            return;
        }

        if (remoteRefs.TryGetValue($"{b.TargetRemote}/{b.TargetBranch}", out var targetOid))
        {
            if (targetOid == b.Oid)
            {
                b.State = BranchSyncState.Synced;
                return;
            }
            var r = await git.RunAsync(path,
                ["rev-list", "--left-right", "--count", $"{local}...refs/remotes/{b.TargetRemote}/{b.TargetBranch}"],
                null, ct).ConfigureAwait(false);
            if (r.Ok && ParsePair(r.StdOut) is { } ab)
            {
                b.Ahead = ab.Left;
                b.Behind = ab.Right;
                b.State = (ab.Left, ab.Right) switch
                {
                    (> 0, > 0) => BranchSyncState.Diverged,
                    (> 0, _) => BranchSyncState.Ahead,
                    (_, > 0) => BranchSyncState.Behind,
                    _ => BranchSyncState.Synced,
                };
            }
            return;
        }

        // Target branch not known locally: count the commits no branch of that remote has.
        b.Ahead = await CountAsync(path, ["rev-list", "--count", local, "--not", "--remotes=" + b.TargetRemote], ct)
            .ConfigureAwait(false);
        b.State = BranchSyncState.Unpublished;
    }

    private async Task<int> CountAsync(string path, string[] args, CancellationToken ct)
    {
        var r = await git.RunAsync(path, args, null, ct).ConfigureAwait(false);
        return r.Ok && int.TryParse(r.StdOut.Trim(), out var n) ? n : 0;
    }

    private static (int Left, int Right)? ParsePair(string text)
    {
        var parts = text.Trim().Split((char[])['\t', ' '], StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 2 && int.TryParse(parts[0], out var l) && int.TryParse(parts[1], out var r) ? (l, r) : null;
    }

    public static IEnumerable<(string Key, string Value)> ParseConfigZ(string output)
    {
        foreach (var item in output.Split('\0'))
        {
            if (item.Length == 0) continue;
            var nl = item.IndexOf('\n');
            yield return nl < 0 ? (item, "") : (item[..nl], item[(nl + 1)..]);
        }
    }

    /// <summary>Keeps the result of the last remote check for branches that have not moved.</summary>
    private static void CarryOverRemote(RepoStatus? previous, RepoStatus s)
    {
        if (previous?.RemoteCheckedAt is null) return;
        s.RemoteCheckedAt = previous.RemoteCheckedAt;
        s.RemoteError = previous.RemoteError;
        foreach (var b in s.Branches)
        {
            var p = previous.Branches.FirstOrDefault(x => x.Name == b.Name);
            if (p?.RemoteCheckedAt is null || p.Oid != b.Oid || p.Target != b.Target) continue;
            b.RemoteState = p.RemoteState;
            b.RemoteOid = p.RemoteOid;
            b.RemoteAhead = p.RemoteAhead;
            b.RemoteBehind = p.RemoteBehind;
            b.RemoteCheckedAt = p.RemoteCheckedAt;
            b.RemoteError = p.RemoteError;
        }
    }

    // ------------------------------------------------------------------ remote (read-only)

    /// <summary>
    /// Asks each push-target remote for its branch tips (git ls-remote) and compares them with
    /// the local branches. Nothing is downloaded and no ref is changed.
    /// </summary>
    public async Task CheckRemoteAsync(RepoEntry entry, RepoStatus s, TimeSpan timeout, CancellationToken ct)
    {
        if (!s.PushChecked || s.Error is not null) return;
        var targets = s.Branches.Where(b => !b.Ignored && b.TargetRemote is not null).ToList();
        var remoteNames = targets.Select(b => b.TargetRemote!).Distinct(StringComparer.Ordinal).ToList();

        var heads = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        var results = await Task.WhenAll(remoteNames.Select(async r =>
            (Remote: r, Result: await git.RunAsync(entry.Path, ["ls-remote", "--heads", r], timeout, ct).ConfigureAwait(false))))
            .ConfigureAwait(false);
        foreach (var (remote, result) in results)
        {
            if (result.Ok) heads[remote] = ParseLsRemote(result.StdOut);
            else errors[remote] = result.ErrorText;
        }

        var now = DateTime.Now;
        foreach (var b in targets)
        {
            ct.ThrowIfCancellationRequested();
            b.RemoteCheckedAt = now;
            b.RemoteAhead = b.RemoteBehind = null;
            b.RemoteError = null;
            if (errors.TryGetValue(b.TargetRemote!, out var err))
            {
                b.RemoteState = RemoteCheckState.Error;
                b.RemoteError = err;
                continue;
            }
            if (!heads[b.TargetRemote!].TryGetValue(b.TargetBranch!, out var remoteOid))
            {
                b.RemoteOid = null;
                b.RemoteState = RemoteCheckState.MissingOnRemote;
                continue;
            }
            b.RemoteOid = remoteOid;
            if (remoteOid == b.Oid)
            {
                b.RemoteState = RemoteCheckState.InSync;
                continue;
            }
            // Works only when we already have the remote commit; otherwise the remote is ahead of our knowledge.
            var r = await git.RunAsync(entry.Path,
                ["rev-list", "--left-right", "--count", $"refs/heads/{b.Name}...{remoteOid}"], null, ct).ConfigureAwait(false);
            if (r.Ok && ParsePair(r.StdOut) is { } ab)
            {
                b.RemoteAhead = ab.Left;
                b.RemoteBehind = ab.Right;
                b.RemoteState = (ab.Left, ab.Right) switch
                {
                    (> 0, > 0) => RemoteCheckState.Diverged,
                    (> 0, _) => RemoteCheckState.LocalAhead,
                    (_, > 0) => RemoteCheckState.RemoteAhead,
                    _ => RemoteCheckState.InSync,
                };
            }
            else
            {
                b.RemoteState = RemoteCheckState.RemoteHasUnknownCommits;
            }
        }
        s.RemoteCheckedAt = now;
        s.RemoteError = errors.Count == 0 ? null : string.Join("\n", errors.Select(e => $"{e.Key}: {FirstLine(e.Value)}"));
    }

    public static Dictionary<string, string> ParseLsRemote(string output)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var tab = line.IndexOf('\t');
            if (tab <= 0) continue;
            var name = line[(tab + 1)..];
            if (name.StartsWith("refs/heads/", StringComparison.Ordinal)) map[name[11..]] = line[..tab];
        }
        return map;
    }

    private static string FirstLine(string text)
    {
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return lines.LastOrDefault(l => l.StartsWith("fatal:", StringComparison.Ordinal)) ?? lines.FirstOrDefault() ?? text;
    }

    // ------------------------------------------------------------------ fetch (user-triggered only)

    public Task<GitResult> FetchAsync(RepoEntry entry, CancellationToken ct) =>
        git.RunAsync(entry.Path, ["fetch", "--all"], TimeSpan.FromMinutes(5), ct);
}
