using ChinoRepoManager.Core.Config;
using ChinoRepoManager.Core.Git;
using ChinoRepoManager.Core.Model;
using ChinoRepoManager.Core.Scanning;

namespace ChinoRepoManager.Core.Tests;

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
        config.GetOrAddRepo(app).ShowWorktrees = true;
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

        // per-branch target configured in ChinoRepoManager wins over git config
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
        Assert.True(skipped.PushIgnored);
        Assert.Single(skipped.Branches); // still compared, for upstream updates
    }

    [Fact]
    public async Task Remote_pages_come_from_remote_urls_without_credentials()
    {
        var repo = await NewRepo(Path.Combine(_tmp, "remotes"));
        await Git(repo, "remote", "add", "origin", "https://me:ghp_secret@github.com/me/remotes.git");
        await Git(repo, "remote", "add", "upstream", "git@github.com:them/remotes.git");
        await Git(repo, "remote", "add", "mirror", "https://oauth2:glpat_secret@gitlab.com/me/remotes.git");
        await Git(repo, "remote", "add", "backup", "git@gitlab.com:me/remotes.git");
        await Git(repo, "remote", "set-url", "--push", "upstream", "git@github.com:other/pushonly.git");

        var s = await new RepoInspector(_git).InspectAsync(new RepoEntry { Path = repo }, new InspectOptions(), null, CancellationToken.None);

        Assert.Equal(4, s.Remotes.Count);
        Assert.Equal(3, s.RemotePages.Count); // not "backup": only http(s) urls off GitHub
        Assert.Equal("https://gitlab.com/me/remotes", s.RemotePages["mirror"]);
        Assert.Equal("https://github.com/me/remotes", s.RemotePages["origin"]);
        Assert.Equal("https://github.com/them/remotes", s.RemotePages["upstream"]); // the fetch url, not pushurl
        var json = System.Text.Json.JsonSerializer.Serialize(s, JsonStore.Options);
        Assert.DoesNotContain("ghp_secret", json);
        Assert.DoesNotContain("glpat_secret", json);
    }

    [Fact]
    public async Task Ignored_branches_are_listed_but_not_reported()
    {
        var repo = await NewRepo(Path.Combine(_tmp, "branches"));
        await Git(repo, "branch", "exp");
        var entry = new RepoEntry { Path = repo };
        var inspector = new RepoInspector(_git);

        var settings = new RepoSettings { IgnoredBranches = ["exp"] };
        var s = await inspector.InspectAsync(entry, new InspectOptions { Settings = settings }, null, CancellationToken.None);
        Assert.Equal(2, s.Branches.Count);
        var exp = s.Branches.Single(b => b.Name == "exp");
        Assert.True(exp.Ignored);
        Assert.Null(exp.Target);
        Assert.False(exp.HasUnpushed);
        Assert.True(s.HasUnpushed); // main has no remote either

        settings.IgnoredBranches.Add("main");
        var none = await inspector.InspectAsync(entry, new InspectOptions { Settings = settings }, null, CancellationToken.None);
        Assert.All(none.Branches, b => Assert.True(b.Ignored));
        Assert.False(none.HasUnpushed);
        Assert.False(none.HasUpstreamUpdates);
    }

    [Fact]
    public async Task Upstream_updates_show_even_when_push_is_ignored()
    {
        var remote = Path.Combine(_tmp, "up.git");
        Directory.CreateDirectory(remote);
        await Git(remote, "init", "--bare", "-b", "main");
        var author = await NewRepo(Path.Combine(_tmp, "author"));
        await Git(author, "remote", "add", "origin", remote);
        await Git(author, "push", "-u", "origin", "main");

        var mirror = Path.Combine(_tmp, "mirror");
        await Git(_tmp, "clone", remote, mirror);
        await Commit(author, "new.txt", "upstream work");
        await Git(author, "push", "origin", "main");

        var entry = new RepoEntry { Path = mirror };
        var inspector = new RepoInspector(_git);
        var options = new InspectOptions { Settings = new RepoSettings { SkipPushCheck = true } };

        // before fetch only the live check knows
        var s = await inspector.InspectAsync(entry, options, null, CancellationToken.None);
        Assert.False(s.HasUpstreamUpdates);
        await inspector.CheckRemoteAsync(entry, s, TimeSpan.FromSeconds(20), CancellationToken.None);
        Assert.True(s.HasUpstreamUpdates);
        Assert.False(s.HasUnpushed);

        // after fetch the local remote-tracking branch is ahead
        await Git(mirror, "fetch", "origin");
        s = await inspector.InspectAsync(entry, options, null, CancellationToken.None);
        Assert.Equal(1, Assert.Single(s.Branches).Behind);
        Assert.True(s.HasUpstreamUpdates);
        Assert.False(s.HasUnpushed);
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
        var cfg = new AppConfig
        {
            Language = "en-US",
            Roots = [new ScanRoot { Path = @"E:\code", Tags = ["work"] }],
            Repositories = [new AddedRepo { Path = @"d:\misc\tool\", Submodules = true }, new AddedRepo { Path = @"D:\misc\tool" }],
            HiddenRepos = [@"E:\code\old\", @"e:\code\old"],
        };
        cfg.GetOrAddRepo(@"e:\code\app\").Tags.Add("work");
        cfg.GetOrAddRepo(@"E:\code\empty");
        cfg.GetOrAddRepo(@"E:\code\blank").DisplayName = "   "; // only whitespace: treated as unset
        cfg.GetOrAddRepo(@"E:\code\named").DisplayName = " My tool ";
        cfg.Normalize();
        ConfigStore.SaveConfig(cfg);

        var file = Path.Combine(_tmp, "config.yaml");
        Assert.True(File.Exists(file));
        Assert.False(File.Exists(file + ".tmp"));
        var text = File.ReadAllText(file);
        Assert.StartsWith("# ChinoRepoManager", text);
        Assert.DoesNotContain("effectiveParallelism", text);
        Assert.DoesNotContain("isEmpty", text);
        var (loaded, error) = ConfigStore.LoadConfig();
        Assert.Null(error);
        Assert.Equal("en-US", loaded.Language);
        Assert.Equal(2, loaded.Repos.Count); // the empty and blank entries were dropped
        Assert.Equal("My tool", loaded.FindRepo(@"e:\code\NAMED")!.DisplayName);
        Assert.NotNull(loaded.FindRepo(@"E:\CODE\app"));
        var added = Assert.Single(loaded.Repositories); // normalised and de-duplicated
        Assert.Equal(@"D:\misc\tool", added.Path);
        Assert.True(added.Submodules);
        Assert.Equal(new[] { @"E:\code\old" }, loaded.HiddenRepos);
        Assert.True(loaded.IsHidden(@"e:\CODE\old\"));
        Assert.True(double.IsNaN(loaded.Ui.Left)); // window position not saved yet
        Assert.Equal(PushScope.AllBranches, loaded.PushScope);
        Assert.Equal(RepoOpenAction.Folder, loaded.DoubleClickAction); // default: open the folder

        loaded.DoubleClickAction = RepoOpenAction.GitExtensions;
        ConfigStore.SaveConfig(loaded);
        Assert.Contains("doubleClickAction: GitExtensions", File.ReadAllText(file));
        Assert.Equal(RepoOpenAction.GitExtensions, ConfigStore.LoadConfig().Config.DoubleClickAction);

        Assert.True(loaded.RememberTagFilter); // default: on
        Assert.Null(loaded.Ui.SelectedTag);
        loaded.Ui.SelectedTag = "tag:work/AI";
        ConfigStore.SaveConfig(loaded);
        var again = ConfigStore.LoadConfig().Config;
        Assert.Equal("tag:work/AI", again.Ui.SelectedTag);
        again.Ui.SelectedTag = "  ";
        again.Normalize();
        Assert.Null(again.Ui.SelectedTag);
    }

    [Fact]
    public void Several_tags_become_one_and_the_old_file_is_kept()
    {
        JsonStore.AppDirectory = _tmp;
        var file = Path.Combine(_tmp, "config.yaml");
        var backup = file + ".multitag.bak";
        const string old = """
            version: 1
            repos:
              C:\x:
                tags: [Work, Work/AI]
              C:\y:
                tags: [Home]
            """;
        File.WriteAllText(file, old);

        var (config, error) = ConfigStore.LoadConfig();
        Assert.Null(error);
        Assert.Equal(1, config.ReducedTagLists);
        Assert.Equal("Work/AI", config.FindRepo(@"C:\x")!.Tag);
        Assert.False(File.Exists(backup)); // loading alone writes nothing

        Assert.Equal("config.yaml.multitag.bak", ConfigStore.SaveConfig(config));
        Assert.Equal(old, File.ReadAllText(backup));
        Assert.Null(ConfigStore.SaveConfig(config)); // once only

        var again = ConfigStore.LoadConfig().Config;
        Assert.Equal(0, again.ReducedTagLists);
        Assert.False(again.NeedsBackup);
        Assert.Equal(AppConfig.CurrentVersion, again.Version);

        // Several tags typed in by hand later: a second backup, the first one stays.
        File.WriteAllText(file, old.Replace("version: 1", "version: 2"));
        Assert.Equal("config.yaml.multitag-2.bak", ConfigStore.SaveConfig(ConfigStore.LoadConfig().Config));
        Assert.Equal(old, File.ReadAllText(backup));
    }

    [Fact]
    public void Nothing_is_written_when_the_backup_fails()
    {
        JsonStore.AppDirectory = _tmp;
        var file = Path.Combine(_tmp, "config.yaml");
        File.WriteAllText(file, "version: 1\nrepos:\n  C:\\x:\n    tags: [A, B]\n");
        var config = ConfigStore.LoadConfig().Config;
        var before = File.ReadAllText(file);
        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.ThrowsAny<IOException>(() => ConfigStore.SaveConfig(config));
        Assert.Equal(before, File.ReadAllText(file));
        Assert.True(config.NeedsBackup); // tried again with the next save
    }

    [Fact]
    public void Old_json_config_is_migrated_to_yaml()
    {
        JsonStore.AppDirectory = _tmp;
        var json = Path.Combine(_tmp, "config.json");
        File.WriteAllText(json, """
            {
              "language": "en-US",
              "pushScope": "CurrentBranch",
              "roots": [ { "path": "D:\\Sample", "tags": [ "work" ] } ],
              "repos": { "D:\\Sample\\app": { "tags": [ "work" ], "skipPushCheck": true } },
              "ui": { "left": 100, "cardView": true },
              "effectiveParallelism": 16
            }
            """);

        var (cfg, error) = ConfigStore.LoadConfig();
        Assert.True(error is null, error);

        Assert.Null(error);
        Assert.Equal("en-US", cfg.Language);
        Assert.Equal(PushScope.CurrentBranch, cfg.PushScope);
        Assert.True(cfg.FindRepo(@"d:\sample\APP")!.SkipPushCheck);
        Assert.True(cfg.Ui.CardView);
        Assert.False(File.Exists(json));
        Assert.True(File.Exists(json + ".bak"));
        Assert.True(File.Exists(Path.Combine(_tmp, "config.yaml")));

        // The migrated file reads back the same.
        var (again, error2) = ConfigStore.LoadConfig();
        Assert.Null(error2);
        Assert.Equal(PushScope.CurrentBranch, again.PushScope);
        Assert.Equal(100, again.Ui.Left);
        Assert.Equal(@"D:\Sample", Assert.Single(again.Roots).Path);
        Assert.Equal("work", Assert.Single(again.FindRepo(@"D:\Sample\app")!.Tags));
    }

    [Fact]
    public async Task Added_and_hidden_repositories()
    {
        var work = Path.Combine(_tmp, "work");
        var a = await NewRepo(Path.Combine(work, "a"));
        var aInner = await NewRepo(Path.Combine(a, "inner"));          // nested, found by the recursive root
        var b = await NewRepo(Path.Combine(work, "b"));
        var excluded = await NewRepo(Path.Combine(work, "node_modules", "pkg"));

        var lone = await NewRepo(Path.Combine(_tmp, "elsewhere", "lone"));
        var loneNested = await NewRepo(Path.Combine(lone, "nested"));  // never shown: added repos are not walked
        var subSrc = await NewRepo(Path.Combine(_tmp, "subsrc"));
        await Git(lone, "-c", "protocol.file.allow=always", "submodule", "add", subSrc, "mods/sub");
        await Git(lone, "commit", "--no-verify", "-m", "add submodule");
        var loneSub = Path.Combine(lone, "mods", "sub");
        var loneWt = Path.Combine(_tmp, "elsewhere", "lone-wt");
        await Git(lone, "worktree", "add", loneWt, "-b", "wt");

        var config = new AppConfig
        {
            Roots = [new ScanRoot { Path = work, Recursive = true }],
            Repositories = [new AddedRepo { Path = lone }, new AddedRepo { Path = excluded }],
        };
        config.GetOrAddRepo(lone).ShowWorktrees = true;
        config.Normalize();
        var discovery = new RepoDiscovery(_git);

        // ---------------- added repositories: outside any root, not walked, not excluded
        var first = await discovery.DiscoverAsync(config, CancellationToken.None);
        var byPath = first.Repos.ToDictionary(r => r.Path, StringComparer.OrdinalIgnoreCase);
        Assert.Empty(first.Problems);
        Assert.Equal(
            new[] { a, aInner, b, excluded, lone, loneWt }.Order(StringComparer.OrdinalIgnoreCase),
            first.Repos.Select(r => r.Path).Order(StringComparer.OrdinalIgnoreCase));
        Assert.True(byPath[lone].Added);
        Assert.Equal("", byPath[lone].RootPath);
        Assert.False(byPath[a].Added);
        Assert.Equal(lone, byPath[loneWt].ParentPath);
        Assert.DoesNotContain(loneNested, byPath.Keys);
        Assert.DoesNotContain(loneSub, byPath.Keys);

        // ---------------- submodules on request
        config.Repositories[0].Submodules = true;
        var withSubs = await discovery.RebuildAsync(config, first.Repos, CancellationToken.None);
        var sub = Assert.Single(withSubs.Repos, r => PathUtil.Same(r.Path, loneSub));
        Assert.Equal(RepoKind.Submodule, sub.Kind);
        Assert.Equal(lone, sub.ParentPath);

        // ---------------- hiding: the subtree goes, an added repository below it stays
        config.Repositories.Add(new AddedRepo { Path = aInner });
        config.HiddenRepos = [a, loneWt];
        config.Normalize();
        var hidden = await discovery.RebuildAsync(config, withSubs.Repos, CancellationToken.None);
        var hiddenPaths = hidden.Repos.Select(r => r.Path).ToList();
        Assert.DoesNotContain(a, hiddenPaths);
        Assert.DoesNotContain(loneWt, hiddenPaths);
        var inner = Assert.Single(hidden.Repos, r => PathUtil.Same(r.Path, aInner));
        Assert.Null(inner.ParentPath);
        Assert.Equal(RepoKind.Repository, inner.Kind);
        Assert.Contains(b, hiddenPaths);

        // a full scan agrees with the rebuild
        var rescan = await discovery.DiscoverAsync(config, CancellationToken.None);
        Assert.Equal(
            hiddenPaths.Order(StringComparer.OrdinalIgnoreCase),
            rescan.Repos.Select(r => r.Path).Order(StringComparer.OrdinalIgnoreCase));

        // ---------------- a missing added repository is reported
        config.Repositories.Add(new AddedRepo { Path = Path.Combine(_tmp, "gone") });
        var missing = await discovery.RebuildAsync(config, rescan.Repos, CancellationToken.None);
        Assert.Contains(missing.Problems, p => p.StartsWith("Repository not found: ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Worktrees_are_listed_only_where_turned_on()
    {
        var work = Path.Combine(_tmp, "work");
        var a = await NewRepo(Path.Combine(work, "a"));
        var b = await NewRepo(Path.Combine(work, "b"));
        var aWt = Path.Combine(work, "a-wt");                          // the walker finds this one as well
        var aInside = Path.Combine(a, ".worktrees", "inside");
        var bWt = Path.Combine(_tmp, "elsewhere", "b-wt");
        await Git(a, "worktree", "add", aWt, "-b", "wt1");
        await Git(a, "worktree", "add", aInside, "-b", "wt2");
        await Git(b, "worktree", "add", bWt, "-b", "wt");

        var config = new AppConfig { Roots = [new ScanRoot { Path = work, Recursive = true }] };
        var discovery = new RepoDiscovery(_git);
        void AssertPaths(DiscoveryResult result, params string[] expected) => Assert.Equal(
            expected.Order(StringComparer.OrdinalIgnoreCase),
            result.Repos.Select(r => r.Path).Order(StringComparer.OrdinalIgnoreCase));

        // ---------------- off by default, whatever the root's setting; the count is still known
        var off = await discovery.DiscoverAsync(config, CancellationToken.None);
        AssertPaths(off, a, b);
        Assert.Equal(2, off.Repos.Single(r => r.Path == a).WorktreeCount);
        config.Roots[0].Recursive = false;
        AssertPaths(await discovery.DiscoverAsync(config, CancellationToken.None), a, b);
        config.Roots[0].Recursive = true;

        // ---------------- on for one repository: the rebuild agrees with a full scan
        config.GetOrAddRepo(a).ShowWorktrees = true;
        var on = await discovery.RebuildAsync(config, off.Repos, CancellationToken.None);
        AssertPaths(on, a, aWt, aInside, b);
        Assert.Equal(a, on.Repos.Single(r => r.Path == aWt).ParentPath);
        AssertPaths(await discovery.DiscoverAsync(config, CancellationToken.None), a, aWt, aInside, b);

        // ---------------- one removed from the list stays away and is not counted
        config.HiddenRepos = [aWt];
        var one = await discovery.RebuildAsync(config, on.Repos, CancellationToken.None);
        AssertPaths(one, a, aInside, b);
        Assert.Equal(1, one.Repos.Single(r => r.Path == a).WorktreeCount);
        config.HiddenRepos = [];

        // ---------------- off again; a worktree added by itself is still shown
        config.GetOrAddRepo(a).ShowWorktrees = false;
        config.Repositories = [new AddedRepo { Path = bWt }];
        AssertPaths(await discovery.RebuildAsync(config, on.Repos, CancellationToken.None), a, b, bWt);
        config.Repositories = [];

        // ---------------- main repository removed: its worktrees do not turn up on their own
        config.HiddenRepos = [a];
        AssertPaths(await discovery.DiscoverAsync(config, CancellationToken.None), b);

        // ---------------- main repository merely outside the roots: shown on its own
        config.HiddenRepos = [];
        config.Roots = [new ScanRoot { Path = Path.Combine(_tmp, "elsewhere"), Recursive = true }];
        AssertPaths(await discovery.DiscoverAsync(config, CancellationToken.None), bWt);
    }

    [Fact]
    public void Show_worktrees_is_saved_per_repository()
    {
        var config = new AppConfig();
        Assert.True(config.GetOrAddRepo(@"D:\Sample\app").IsEmpty);
        config.GetOrAddRepo(@"D:\Sample\app").ShowWorktrees = true;
        Assert.False(config.FindRepo(@"D:\Sample\app")!.IsEmpty);
        var read = ConfigStore.Deserialize(ConfigStore.Serialize(config))!;
        Assert.True(read.Repos[@"D:\Sample\app"].ShowWorktrees);
    }
}
