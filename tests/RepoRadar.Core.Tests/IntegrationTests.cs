using RepoRadar.Core.Config;
using RepoRadar.Core.Git;
using RepoRadar.Core.Model;
using RepoRadar.Core.Scanning;

namespace RepoRadar.Core.Tests;

/// <summary>Builds real repositories with the installed git and checks discovery and status end to end.</summary>
public sealed class IntegrationTests : IDisposable
{
    private readonly string _tmp;
    private readonly GitRunner _git;

    public IntegrationTests()
    {
        _tmp = Path.Combine(Path.GetTempPath(), "repoRadarTest-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_tmp);
        // Isolate from the developer's own git config (signing, hooks, default branch ...).
        var emptyGlobal = Path.Combine(_tmp, "empty.gitconfig");
        File.WriteAllText(emptyGlobal, "");
        Environment.SetEnvironmentVariable("GIT_CONFIG_GLOBAL", emptyGlobal);
        Environment.SetEnvironmentVariable("GIT_CONFIG_NOSYSTEM", "1");
        _git = new GitRunner(GitInstall.Locate(null) ?? throw new InvalidOperationException("git not found"));
    }

    public void Dispose()
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(_tmp, "*", SearchOption.AllDirectories))
                File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(_tmp, true);
        }
        catch (IOException) { /* temp folder, best effort */ }
    }

    private async Task Git(string dir, params string[] args)
    {
        string[] identity = ["-c", "user.name=Test", "-c", "user.email=test@example.invalid", "-c", "commit.gpgsign=false",
                             "-c", "protocol.file.allow=always", "-c", "init.defaultBranch=main"];
        var r = await _git.RunAsync(dir, [.. identity, .. args], null, CancellationToken.None);
        Assert.True(r.Ok, $"git {string.Join(' ', args)} in {dir}: {r.StdErr}");
    }

    private async Task Commit(string dir, string file, string text)
    {
        await File.WriteAllTextAsync(Path.Combine(dir, file), text);
        await Git(dir, "add", "--", file);
        await Git(dir, "commit", "--no-verify", "-m", "change " + file);
    }

    private async Task<string> NewRepo(string path)
    {
        Directory.CreateDirectory(path);
        await Git(path, "init", "-b", "main");
        await Commit(path, "readme.md", "hello");
        return path;
    }

    [Fact]
    public async Task Discovers_tree_and_reports_local_and_remote_state()
    {
        var remote = Path.Combine(_tmp, "remote.git");
        Directory.CreateDirectory(remote);
        await Git(remote, "init", "--bare", "-b", "main");

        var work = Path.Combine(_tmp, "work");
        var app = await NewRepo(Path.Combine(work, "app"));
        await Git(app, "remote", "add", "origin", remote);

        // submodule from a repository outside the scan root
        var subSrc = await NewRepo(Path.Combine(_tmp, "subsrc"));
        await Git(app, "submodule", "add", subSrc, "mods/sub");
        await Git(app, "commit", "--no-verify", "-m", "add submodule");
        await Git(app, "push", "-u", "origin", "main");
        await Git(app, "branch", "old");
        await Git(app, "push", "origin", "old");

        await Commit(app, "a.txt", "unpushed");                 // main: 1 ahead of origin/main
        await Git(app, "checkout", "-b", "feature");
        await Commit(app, "f.txt", "feature work");             // feature: never pushed
        await Git(app, "config", "branch.feature.pushRemote", "origin");
        await Git(app, "checkout", "main");

        await Git(app, "worktree", "add", Path.Combine(work, "app-wt"), "-b", "wt-branch");
        var nested = await NewRepo(Path.Combine(app, "libs", "nested"));
        await NewRepo(Path.Combine(work, "node_modules", "pkg")); // excluded

        await File.WriteAllTextAsync(Path.Combine(app, "untracked.txt"), "x");
        await File.WriteAllTextAsync(Path.Combine(app, "readme.md"), "modified");

        // ---------------- discovery, recursive
        var config = new AppConfig { Roots = [new ScanRoot { Path = work, Recursive = true, MaxDepth = 6 }] };
        config.Normalize();
        var discovery = await new RepoDiscovery(_git).DiscoverAsync(config, CancellationToken.None);
        var byPath = discovery.Repos.ToDictionary(r => r.Path, StringComparer.OrdinalIgnoreCase);

        Assert.Equal(4, discovery.Repos.Count);
        Assert.Equal(RepoKind.Repository, byPath[app].Kind);
        Assert.Equal(RepoKind.Submodule, byPath[Path.Combine(app, "mods", "sub")].Kind);
        Assert.Equal(app, byPath[Path.Combine(app, "mods", "sub")].ParentPath);
        Assert.Equal(RepoKind.Nested, byPath[nested].Kind);
        Assert.Equal(RepoKind.Worktree, byPath[Path.Combine(work, "app-wt")].Kind);
        Assert.Equal(app, byPath[Path.Combine(work, "app-wt")].ParentPath);
        Assert.DoesNotContain(discovery.Repos, r => r.Path.Contains("node_modules"));

        // ---------------- discovery, not recursive: no submodule / nested, worktree still shown
        config.Roots = [new ScanRoot { Path = work, Recursive = false }];
        var shallow = await new RepoDiscovery(_git).DiscoverAsync(config, CancellationToken.None);
        Assert.Equal(
            new[] { app, Path.Combine(work, "app-wt") }.Order(StringComparer.OrdinalIgnoreCase),
            shallow.Repos.Select(r => r.Path).Order(StringComparer.OrdinalIgnoreCase));

        // ---------------- local status
        var inspector = new RepoInspector(_git);
        var s = await inspector.InspectAsync(byPath[app], InspectOptions.For(config, byPath[app]), null, CancellationToken.None);
        Assert.Null(s.Error);
        Assert.Equal("main", s.Branch);
        Assert.Equal(1, s.Modified);
        Assert.Equal(2, s.Untracked); // untracked.txt and libs/
        Assert.True(s.HasUncommitted(true, true));
        Assert.True(s.HasUnpushed);

        var main = s.Branches.Single(b => b.Name == "main");
        Assert.Equal(BranchSyncState.Ahead, main.State);
        Assert.Equal(1, main.Ahead);
        Assert.Equal(PushTargetSource.Upstream, main.TargetSource);

        var feature = s.Branches.Single(b => b.Name == "feature");
        Assert.Equal(BranchSyncState.Unpublished, feature.State);
        Assert.Equal(2, feature.Ahead); // its own commit + the unpushed one it branched from
        Assert.Equal(PushTargetSource.GitPushRemote, feature.TargetSource);

        Assert.Equal(BranchSyncState.Synced, s.Branches.Single(b => b.Name == "old").State);
        Assert.Contains(s.Branches, b => b.Name == "wt-branch");

        // worktree reports only its own branch
        var wt = await inspector.InspectAsync(byPath[Path.Combine(work, "app-wt")],
            InspectOptions.For(config, byPath[Path.Combine(work, "app-wt")]), null, CancellationToken.None);
        Assert.Equal("wt-branch", Assert.Single(wt.Branches).Name);

        // untracked can be switched off
        var noUntracked = await inspector.InspectAsync(byPath[app],
            new InspectOptions { CountUntracked = false }, null, CancellationToken.None);
        Assert.Equal(0, noUntracked.Untracked);

        // per-branch target configured in RepoRadar wins over git config
        var settings = new RepoSettings { BranchTargets = { ["feature"] = "origin/main" } };
        var configured = await inspector.InspectAsync(byPath[app], new InspectOptions { Settings = settings }, null, CancellationToken.None);
        var f2 = configured.Branches.Single(b => b.Name == "feature");
        Assert.Equal(PushTargetSource.ConfiguredBranch, f2.TargetSource);
        Assert.Equal("origin/main", f2.Target);
        Assert.Equal(BranchSyncState.Ahead, f2.State);
        Assert.Equal(2, f2.Ahead);

        // ---------------- someone else pushes to "old"
        var other = Path.Combine(_tmp, "other");
        await Git(_tmp, "clone", remote, other);
        await Git(other, "checkout", "old");
        await Commit(other, "o.txt", "from elsewhere");
        await Git(other, "push", "origin", "old");

        // ---------------- remote check (ls-remote, read-only)
        await inspector.CheckRemoteAsync(byPath[app], s, TimeSpan.FromSeconds(30), CancellationToken.None);
        Assert.Null(s.RemoteError);
        Assert.Equal(RemoteCheckState.LocalAhead, main.RemoteState);
        Assert.Equal(RemoteCheckState.MissingOnRemote, feature.RemoteState);
        Assert.Equal(RemoteCheckState.RemoteHasUnknownCommits, s.Branches.Single(b => b.Name == "old").RemoteState);
        Assert.True(s.RemoteHasUpdates);

        // remote result survives a local refresh when the branch did not move
        var again = await inspector.InspectAsync(byPath[app], InspectOptions.For(config, byPath[app]), s, CancellationToken.None);
        Assert.Equal(RemoteCheckState.LocalAhead, again.Branches.Single(b => b.Name == "main").RemoteState);

        // ---------------- fetch, then the local view knows "old" is behind
        Assert.True((await inspector.FetchAsync(byPath[app], CancellationToken.None)).Ok);
        var fetched = await inspector.InspectAsync(byPath[app], InspectOptions.For(config, byPath[app]), null, CancellationToken.None);
        var old = fetched.Branches.Single(b => b.Name == "old");
        Assert.Equal(BranchSyncState.Behind, old.State);
        Assert.Equal(1, old.Behind);
    }

    [Fact]
    public async Task Repository_without_remote_and_skip_setting()
    {
        var repo = await NewRepo(Path.Combine(_tmp, "local-only"));
        var entry = new RepoEntry { Path = repo };
        var inspector = new RepoInspector(_git);

        var s = await inspector.InspectAsync(entry, new InspectOptions(), null, CancellationToken.None);
        Assert.Equal(BranchSyncState.NoRemote, Assert.Single(s.Branches).State);
        Assert.True(s.HasUnpushed);
        Assert.False(s.HasUncommitted(true, true));

        var skipped = await inspector.InspectAsync(entry, new InspectOptions { Settings = new RepoSettings { SkipPushCheck = true } },
            null, CancellationToken.None);
        Assert.False(skipped.HasUnpushed);
        Assert.Empty(skipped.Branches);
    }

    [Fact]
    public async Task Detached_head_with_orphan_commit_and_stash()
    {
        var repo = await NewRepo(Path.Combine(_tmp, "detached"));
        await Git(repo, "checkout", "--detach");
        await Commit(repo, "x.txt", "orphan");
        await File.WriteAllTextAsync(Path.Combine(repo, "readme.md"), "stash me");
        await Git(repo, "stash");

        var s = await new RepoInspector(_git).InspectAsync(new RepoEntry { Path = repo }, new InspectOptions(), null, CancellationToken.None);
        Assert.True(s.Detached);
        Assert.Equal(1, s.Stashes);
        Assert.Equal(1, s.DetachedOrphanCommits);
        Assert.True(s.HasUncommitted(true, countStash: true));
        Assert.False(s.HasUncommitted(true, countStash: false));
    }

    [Fact]
    public void Config_roundtrip_is_portable_and_atomic()
    {
        JsonStore.AppDirectory = _tmp;
        var cfg = new AppConfig { Language = "en-US", Roots = [new ScanRoot { Path = @"E:\code", Tags = ["work"] }] };
        cfg.GetOrAddRepo(@"e:\code\app\").Tags.Add("work");
        cfg.GetOrAddRepo(@"E:\code\empty");
        JsonStore.SaveConfig(cfg);

        Assert.True(File.Exists(Path.Combine(_tmp, "config.json")));
        Assert.False(File.Exists(Path.Combine(_tmp, "config.json.tmp")));
        var (loaded, error) = JsonStore.LoadConfig();
        Assert.Null(error);
        Assert.Equal("en-US", loaded.Language);
        Assert.Single(loaded.Repos); // the empty entry was dropped
        Assert.NotNull(loaded.FindRepo(@"E:\CODE\app"));
    }
}
