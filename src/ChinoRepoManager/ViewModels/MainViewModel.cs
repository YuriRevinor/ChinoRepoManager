using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ChinoRepoManager.Core;
using ChinoRepoManager.Core.Config;
using ChinoRepoManager.Core.Git;
using ChinoRepoManager.Core.Model;
using ChinoRepoManager.Core.Scanning;
using ChinoRepoManager.Localization;
using ChinoRepoManager.Services;
using Wpf.Ui.Controls;

namespace ChinoRepoManager.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly Dispatcher _ui = Application.Current.Dispatcher;
    private readonly DispatcherTimer _remoteTimer = new();
    private Dictionary<string, RepoItem> _items = new(StringComparer.OrdinalIgnoreCase);
    private List<RepoItem> _top = [];
    private Dictionary<string, Brush> _tagBrushes = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _rootTags = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, ResolvedTag> _repoTags = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, TagGroup> _groups = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _cts;
    private GitRunner? _git;
    private DateTime? _lastRefresh;
    private TimeSpan? _lastElapsed;
    private bool _loading = true;
    private bool _rebuilding;

    public MainViewModel()
    {
        var (config, error) = ConfigStore.LoadConfig();
        Config = config;
        if (error is not null) ShowBanner(InfoBarSeverity.Error, Loc.F("ConfigBroken", error));
        EnsureTagDefinitions();
        _cardView = Config.Ui.CardView;
        Loc.Instance.LanguageChanged += (_, _) => OnLanguageChanged();
        _remoteTimer.Tick += async (_, _) =>
        {
            if (!IsBusy) await CheckRemoteAsync();
        };
    }

    public AppConfig Config { get; }
    public string? GitExtensionsExe { get; private set; }

    /// <summary>The user's last choice for the detail panel's repository settings section (this run only).</summary>
    public bool? RepoSettingsExpanded { get; set; }
    public string? GitDisplayPath => _git?.Install.DisplayPath;

    public ObservableCollection<NavEntry> StatusNav { get; } = [];
    public ObservableCollection<NavEntry> TagNav { get; } = [];

    [ObservableProperty] private ObservableCollection<ListRow> _rows = [];
    [ObservableProperty] private NavEntry? _selectedStatus;
    [ObservableProperty] private NavEntry? _selectedTag;
    [ObservableProperty] private ListRow? _selectedRow;
    [ObservableProperty] private RepoItem? _selectedItem;
    [ObservableProperty] private RepoDetailViewModel? _detail;
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private bool _cardView;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _progressIndeterminate;
    [ObservableProperty] private double _progress;
    [ObservableProperty] private string _progressText = "";
    [ObservableProperty] private string _summaryText = "";
    [ObservableProperty] private bool _bannerOpen;
    [ObservableProperty] private string _bannerTitle = "";
    [ObservableProperty] private string _bannerMessage = "";
    [ObservableProperty] private InfoBarSeverity _bannerSeverity;
    [ObservableProperty] private bool _isEmpty = true;
    [ObservableProperty] private bool _hasNoSources;

    public bool IsIdle => !IsBusy;

    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(IsIdle));
    partial void OnSelectedStatusChanged(NavEntry? value) => OnFilterChanged();
    partial void OnSelectedTagChanged(NavEntry? value) => OnFilterChanged();

    private void OnFilterChanged()
    {
        if (_loading) return;
        UpdateNavCounts();
        RebuildRows();
    }
    partial void OnSearchTextChanged(string value) => RebuildRows();

    partial void OnCardViewChanged(bool value) => Config.Ui.CardView = value;

    partial void OnSelectedRowChanged(ListRow? value)
    {
        if (_rebuilding) return;
        if (value is RepoRow r) SelectedItem = r.Item;
    }

    partial void OnSelectedItemChanged(RepoItem? value) => RefreshDetail();

    // ================================================================ start-up

    /// <summary>Shows the cached result at once, then refreshes if the user wants that.</summary>
    public void Start()
    {
        SaveReducedTags();
        CreateGit();
        GitExtensionsExe = ExternalTools.LocateGitExtensions(Config.GitExtensionsPath);
        LoadCache();
        BuildNav(Config.RememberTagFilter ? Config.Ui.SelectedTag : null);
        _loading = false;
        RebuildRows();
        UpdateRemoteTimer();
        if (Config.RefreshOnStartup && (Config.Roots.Count > 0 || Config.Repositories.Count > 0) && _git is not null)
            _ = RefreshAsync();
    }

    /// <summary>Only one tag per repository is allowed: saves the reduced settings (keeping a copy) and says so.</summary>
    private void SaveReducedTags()
    {
        if (!Config.NeedsBackup && Config.ReducedTagLists == 0) return;
        string? backup;
        try
        {
            backup = ConfigStore.SaveConfig(Config);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowBanner(InfoBarSeverity.Error, Loc.F("ConfigSaveFailed", ex.Message));
            return;
        }
        if (Config.ReducedTagLists > 0)
            ShowBanner(InfoBarSeverity.Informational, Loc.F("TagsReduced", Config.ReducedTagLists, backup ?? "config.json.bak"));
    }

    private void CreateGit()
    {
        var install = GitInstall.Locate(Config.GitPath);
        _git = install is null ? null : new GitRunner(install);
        if (_git is null) ShowBanner(InfoBarSeverity.Error, Loc.Get("GitNotFound"));
    }

    private void LoadCache()
    {
        try
        {
            var cache = JsonStore.Load<ScanCache>(JsonStore.CachePath);
            if (cache is null) return;
            // The cache may be older than the worktree setting.
            Reconcile(cache.Repos.Where(e => RepoDiscovery.IsShown(Config, e)).ToList());
            var statuses = new Dictionary<string, RepoStatus>(cache.Statuses, StringComparer.OrdinalIgnoreCase);
            foreach (var item in _items.Values)
                item.SetStatus(statuses.GetValueOrDefault(item.Path));
            _lastRefresh = cache.SavedAt;
            RecomputeAll();
        }
        catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException)
        {
            // A stale or broken cache only costs one refresh.
        }
    }

    private void SaveCache()
    {
        try
        {
            JsonStore.Save(JsonStore.CachePath, new ScanCache
            {
                SavedAt = _lastRefresh ?? DateTime.Now,
                Repos = _items.Values.Select(i => i.Entry).ToList(),
                Statuses = _items.Values.Where(i => i.Status is not null)
                    .ToDictionary(i => i.Path, i => i.Status!, StringComparer.OrdinalIgnoreCase),
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowBanner(InfoBarSeverity.Warning, Loc.F("CacheSaveFailed", ex.Message));
        }
    }

    public void SaveConfig()
    {
        try
        {
            ConfigStore.SaveConfig(Config);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowBanner(InfoBarSeverity.Error, Loc.F("ConfigSaveFailed", ex.Message));
        }
    }

    // ================================================================ tags

    public Brush TagBrush(string path) =>
        _tagBrushes.TryGetValue(path, out var b) ? b : Palette.Neutral;

    /// <summary>The tag a repository is shown with, worked out by <see cref="BuildTree"/>.</summary>
    public ResolvedTag TagOf(string path) => _repoTags.GetValueOrDefault(path);

    /// <summary>
    /// Every tag used anywhere gets a definition (colour), a second-level one together with its top-level
    /// tag; then the lookup tables are rebuilt.
    /// </summary>
    public void EnsureTagDefinitions()
    {
        var used = Config.Repos.Values.SelectMany(r => r.Tags).Concat(Config.Roots.SelectMany(r => r.Tags)).ToList();
        foreach (var raw in used)
        {
            if (TagPath.Normalize(raw) is not { } path) continue;
            var (parent, name) = TagPath.Split(path);
            if (parent is not null) DefineTag(null, parent);
            DefineTag(parent, name);
        }
        _tagBrushes = Config.Tags
            .DistinctBy(t => t.Path, TagPath.Comparer)
            .ToDictionary(t => t.Path, t => Palette.Make(t.Color), TagPath.Comparer);
        _rootTags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in Config.Roots)
        {
            if (root.Tag is not { } tag) continue;
            string key;
            try { key = PathUtil.Normalize(Environment.ExpandEnvironmentVariables(root.Path)); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { continue; }
            _rootTags.TryAdd(key, tag);
        }
    }

    /// <summary>Adds a tag definition unless it exists; a new second-level tag takes its parent's colour.</summary>
    private TagDefinition DefineTag(string? parent, string name)
    {
        if (Config.FindTag(TagPath.Combine(parent, name)) is { } existing) return existing;
        var top = parent is null ? null : Config.FindTag(parent);
        var def = new TagDefinition { Name = name, Parent = top?.Name ?? parent, Color = top?.Color ?? NextTagColor() };
        Config.Tags.Add(def);
        return def;
    }

    /// <summary>A typed tag path in the spelling of the tags that already exist; null when it is not a valid path.</summary>
    public string? CanonicalTagPath(string? typed)
    {
        if (TagPath.Normalize(typed) is not { } path) return null;
        if (Config.FindTag(path) is { } def) return def.Path;
        var (parent, name) = TagPath.Split(path);
        return parent is null ? name : TagPath.Combine(Config.FindTag(parent)?.Name ?? parent, name);
    }

    public string NextTagColor() => Palette.TagColors[Config.Tags.Count % Palette.TagColors.Length];

    /// <summary>Every tag path, top-level tags each followed by their second-level tags.</summary>
    public IEnumerable<string> AllTagPaths =>
        Config.TagTree().SelectMany(n => n.Children.Select(c => c.Path).Prepend(n.Top.Path));

    /// <summary>Names of the top-level tags, for choosing a parent.</summary>
    public IEnumerable<string> TopTagNames => Config.Tags.Where(t => t.IsTopLevel).Select(t => t.Name);

    /// <summary>Tags or push settings of one repository changed in the detail panel.</summary>
    public async Task OnRepoSettingsChangedAsync(RepoItem item, bool reinspect)
    {
        EnsureTagDefinitions();
        SaveConfig();
        if (reinspect)
        {
            await RefreshOneAsync(item);
        }
        else
        {
            BuildTree();
            BuildNav();
            RebuildRows();
            RefreshDetail(); // shows the tags, and a name that depends on the tree
        }
    }

    // ================================================================ discovery and inspection

    private CancellationTokenSource Begin()
    {
        _cts = new CancellationTokenSource();
        IsBusy = true;
        Progress = 0;
        return _cts;
    }

    private void End()
    {
        IsBusy = false;
        ProgressIndeterminate = false;
        _cts?.Dispose();
        _cts = null;
        UpdateSummary();
    }

    [RelayCommand]
    private Task Refresh() => RefreshAsync();

    public async Task RefreshAsync()
    {
        if (IsBusy) return;
        if (_git is null) CreateGit();
        if (_git is null) return;

        var cts = Begin();
        var sw = Stopwatch.StartNew();
        try
        {
            ProgressIndeterminate = true;
            ProgressText = Loc.Get("Discovering");
            var result = await new RepoDiscovery(_git).DiscoverAsync(Config, cts.Token);
            Reconcile(result.Repos);
            if (result.Problems.Count > 0)
                ShowBanner(InfoBarSeverity.Warning, string.Join("\n", result.Problems.Select(LocalizeProblem)));
            else if (BannerSeverity == InfoBarSeverity.Warning)
                BannerOpen = false;
            BuildNav();
            RebuildRows();

            ProgressIndeterminate = false;
            await InspectAsync(_items.Values.ToList(), cts.Token);
            _lastRefresh = DateTime.Now;
            _lastElapsed = sw.Elapsed;
            SaveCache();
        }
        catch (OperationCanceledException)
        {
            ProgressText = Loc.Get("Cancelled");
        }
        finally
        {
            End();
        }
    }

    private static string LocalizeProblem(string problem) =>
        problem.StartsWith("Folder not found: ", StringComparison.Ordinal) ? Loc.F("RootMissing", problem[18..])
        : problem.StartsWith("Repository not found: ", StringComparison.Ordinal) ? Loc.F("RepoMissing", problem[22..])
        : problem;

    private async Task InspectAsync(List<RepoItem> items, CancellationToken ct)
    {
        var inspector = new RepoInspector(_git!);
        // Options are read on the UI thread; the workers never touch Config.
        var jobs = items.Select(i => (Item: i, Options: InspectOptions.For(Config, i.Entry), Previous: i.Status)).ToList();
        var total = jobs.Count;
        var done = 0;
        ProgressText = Loc.F("Inspecting", 0, total);

        await Parallel.ForEachAsync(jobs,
            new ParallelOptions { MaxDegreeOfParallelism = Config.EffectiveParallelism, CancellationToken = ct },
            async (job, token) =>
            {
                var status = await inspector.InspectAsync(job.Item.Entry, job.Options, job.Previous, token).ConfigureAwait(false);
                var n = Interlocked.Increment(ref done);
                _ = _ui.InvokeAsync(() =>
                {
                    job.Item.SetStatus(status);
                    Progress = n * 100.0 / Math.Max(1, total);
                    ProgressText = Loc.F("Inspecting", n, total);
                });
            });
        AfterStatusChange();
    }

    [RelayCommand]
    private Task CheckRemote() => CheckRemoteAsync();

    /// <summary>Read-only git ls-remote for every repository that has push targets.</summary>
    public async Task CheckRemoteAsync()
    {
        if (IsBusy || _git is null) return;
        var targets = _items.Values
            .Where(i => i.Status is { PushChecked: true, Error: null } s && s.Branches.Any(b => b.TargetRemote is not null))
            .ToList();
        if (targets.Count == 0) return;

        var cts = Begin();
        try
        {
            var inspector = new RepoInspector(_git);
            var timeout = TimeSpan.FromSeconds(Config.RemoteTimeoutSeconds);
            var jobs = targets.Select(i => (Item: i, Status: Clone(i.Status!))).ToList();
            var done = 0;
            ProgressText = Loc.F("CheckingRemote", 0, jobs.Count);
            await Parallel.ForEachAsync(jobs,
                new ParallelOptions { MaxDegreeOfParallelism = Config.EffectiveParallelism, CancellationToken = cts.Token },
                async (job, token) =>
                {
                    await inspector.CheckRemoteAsync(job.Item.Entry, job.Status, timeout, token).ConfigureAwait(false);
                    var n = Interlocked.Increment(ref done);
                    _ = _ui.InvokeAsync(() =>
                    {
                        job.Item.SetStatus(job.Status);
                        Progress = n * 100.0 / jobs.Count;
                        ProgressText = Loc.F("CheckingRemote", n, jobs.Count);
                    });
                });
            AfterStatusChange();
            SaveCache();
        }
        catch (OperationCanceledException)
        {
            ProgressText = Loc.Get("Cancelled");
        }
        finally
        {
            End();
        }
    }

    private static RepoStatus Clone(RepoStatus s) =>
        JsonSerializer.Deserialize<RepoStatus>(JsonSerializer.SerializeToUtf8Bytes(s, JsonStore.Options), JsonStore.Options)!;

    [RelayCommand]
    private void Stop() => _cts?.Cancel();

    public void UpdateRemoteTimer()
    {
        _remoteTimer.Stop();
        if (Config.RemoteCheckIntervalMinutes <= 0) return;
        _remoteTimer.Interval = TimeSpan.FromMinutes(Config.RemoteCheckIntervalMinutes);
        _remoteTimer.Start();
    }

    // ---------------------------------------------------------------- one repository

    private async Task RunOnItemAsync(RepoItem? item, Func<RepoInspector, Task> work)
    {
        if (item is null || item.IsBusy || _git is null) return;
        item.IsBusy = true;
        try
        {
            await work(new RepoInspector(_git));
            AfterStatusChange();
            SaveCache();
        }
        catch (OperationCanceledException)
        {
            // nothing to show
        }
        finally
        {
            item.IsBusy = false;
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task RefreshOne(RepoItem? item) => RefreshOneAsync(item);

    public Task RefreshOneAsync(RepoItem? item) => RunOnItemAsync(item, async inspector =>
    {
        var options = InspectOptions.For(Config, item!.Entry);
        item.SetStatus(await inspector.InspectAsync(item.Entry, options, item.Status, CancellationToken.None));
    });

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task CheckRemoteOne(RepoItem? item) => RunOnItemAsync(item, async inspector =>
    {
        if (item!.Status is null) return;
        var status = Clone(item.Status);
        await inspector.CheckRemoteAsync(item.Entry, status, TimeSpan.FromSeconds(Config.RemoteTimeoutSeconds), CancellationToken.None);
        item.SetStatus(status);
    });

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task Fetch(RepoItem? item) => RunOnItemAsync(item, async inspector =>
    {
        var r = await inspector.FetchAsync(item!.Entry, CancellationToken.None);
        if (!r.Ok) ShowBanner(InfoBarSeverity.Error, Loc.F("FetchFailed", item.Name, r.ErrorText));
        // Fresh remote-tracking refs make the old ls-remote result obsolete.
        var options = InspectOptions.For(Config, item.Entry);
        item.SetStatus(await inspector.InspectAsync(item.Entry, options, null, CancellationToken.None));
    });

    // ---------------------------------------------------------------- added and removed repositories

    /// <summary>True when the folder itself is a git working tree (not just inside one).</summary>
    public static bool IsRepoRoot(string folder)
    {
        try { return GitDirInfo.Resolve(PathUtil.Normalize(folder)) is not null; }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { return false; }
    }

    [RelayCommand]
    private async Task AddRepos()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Multiselect = true, Title = Loc.Get("PickRepos") };
        if (dialog.ShowDialog(Application.Current.MainWindow) != true) return;
        await AddReposAsync(dialog.FolderNames);
    }

    /// <summary>Puts repository folders on the added list and shows them at once, without scanning.</summary>
    /// <param name="target">
    /// The tag or "untagged" entry the folders were dropped on, which decides their tag; null when they were
    /// added in another way.
    /// </param>
    public async Task AddReposAsync(IEnumerable<string> folders, NavEntry? target = null)
    {
        if (IsBusy)
        {
            ShowBanner(InfoBarSeverity.Warning, Loc.Get("BusyTryLater"));
            return;
        }
        var rejected = new List<string>();
        string? last = null;
        // Otherwise the tag the side bar shows, so the new repository stays in view.
        var tag = Config.TagAddedRepos && SelectedTag is { Kind: NavKind.Tag, TagName: { } selected } ? selected : null;
        foreach (var folder in folders)
        {
            if (!IsRepoRoot(folder))
            {
                rejected.Add(folder);
                continue;
            }
            var path = PathUtil.Normalize(folder);
            Config.HiddenRepos.RemoveAll(h => PathUtil.Same(h, path));
            if (Config.FindAdded(path) is null) Config.Repositories.Add(new AddedRepo { Path = path });
            if (target is not null)
                Config.GetOrAddRepo(path).Tag = target.TagName; // null on "untagged"
            else if (tag is not null && !(_items.ContainsKey(path) && Config.FindRepo(path)?.Tag is not null))
                Config.GetOrAddRepo(path).Tag = tag; // one already listed keeps the tag it was given
            last = path;
        }
        if (rejected.Count > 0) ShowBanner(InfoBarSeverity.Warning, Loc.F("NotRepoRoot", string.Join("\n", rejected)));
        if (last is null) return;

        SaveConfig();
        await RebuildListAsync();
        if (_items.TryGetValue(last, out var item)) SelectedItem = item;
        RebuildRows();
    }

    [RelayCommand]
    private async Task RemoveRepo(RepoItem? item)
    {
        if (item is null) return;
        if (IsBusy)
        {
            ShowBanner(InfoBarSeverity.Warning, Loc.Get("BusyTryLater"));
            return;
        }
        var path = item.Path;
        var wasAdded = Config.Repositories.RemoveAll(r => PathUtil.Same(r.Path, path)) > 0;
        // Something only the added list produced simply goes; anything a scan would find again is hidden.
        var hide = !wasAdded || item.Entry.RootPath.Length > 0;
        if (hide && !Config.IsHidden(path)) Config.HiddenRepos.Add(path);
        SaveConfig();
        await RebuildListAsync();
        if (hide) ShowBanner(InfoBarSeverity.Informational, Loc.F("RepoHidden", PathUtil.Name(path)));
    }

    /// <summary>Lists or leaves out the linked worktrees of one repository.</summary>
    public async Task SetShowWorktreesAsync(RepoItem item, bool show)
    {
        if (IsBusy)
        {
            ShowBanner(InfoBarSeverity.Warning, Loc.Get("BusyTryLater"));
            RefreshDetail(); // puts the switch back
            return;
        }
        Config.GetOrAddRepo(item.Path).ShowWorktrees = show;
        SaveConfig();
        await RebuildListAsync();
    }

    /// <summary>Applies the added, hidden and worktree settings to the current list without walking the disk.</summary>
    private async Task RebuildListAsync()
    {
        if (_git is null) CreateGit();
        if (_git is null) return;
        var cts = Begin();
        try
        {
            ProgressIndeterminate = true;
            ProgressText = Loc.Get("Discovering");
            var current = _items.Values.Select(i => i.Entry).ToList();
            var result = await new RepoDiscovery(_git).RebuildAsync(Config, current, cts.Token);
            Reconcile(result.Repos);
            if (result.Problems.Count > 0)
                ShowBanner(InfoBarSeverity.Warning, string.Join("\n", result.Problems.Select(LocalizeProblem)));
            BuildNav();
            RebuildRows();

            ProgressIndeterminate = false;
            var fresh = _items.Values.Where(i => i.Status is null).ToList();
            if (fresh.Count > 0) await InspectAsync(fresh, cts.Token);
            else AfterStatusChange();
            SaveCache();
        }
        catch (OperationCanceledException)
        {
            ProgressText = Loc.Get("Cancelled");
        }
        finally
        {
            End();
        }
    }

    // ---------------------------------------------------------------- external tools

    private void Report(string? error)
    {
        if (error is not null) ShowBanner(InfoBarSeverity.Error, error);
    }

    [RelayCommand]
    private void Open(RepoItem? item)
    {
        item ??= SelectedItem;
        if (item is not null) Report(ExternalTools.StartGitExtensions(GitExtensionsExe, GitExtCommand.Browse, item.Path));
    }

    /// <summary>Double-click / Enter on a repository: the action chosen in the settings.</summary>
    [RelayCommand]
    private void Activate(RepoItem? item)
    {
        item ??= SelectedItem;
        if (item is null) return;
        if (Config.DoubleClickAction == RepoOpenAction.GitExtensions) Open(item);
        else OpenFolder(item);
    }

    [RelayCommand]
    private void GitExtCommit(RepoItem? item)
    {
        if (item is not null) Report(ExternalTools.StartGitExtensions(GitExtensionsExe, GitExtCommand.Commit, item.Path));
    }

    [RelayCommand]
    private void GitExtPush(RepoItem? item)
    {
        if (item is not null) Report(ExternalTools.StartGitExtensions(GitExtensionsExe, GitExtCommand.Push, item.Path));
    }

    [RelayCommand]
    private void GitExtPull(RepoItem? item)
    {
        if (item is not null) Report(ExternalTools.StartGitExtensions(GitExtensionsExe, GitExtCommand.Pull, item.Path));
    }

    [RelayCommand]
    private void OpenFolder(RepoItem? item)
    {
        if (item is not null) Report(ExternalTools.OpenFolder(item.Path));
    }

    [RelayCommand]
    private void OpenTerminal(RepoItem? item)
    {
        if (item is not null) Report(ExternalTools.OpenTerminal(item.Path));
    }

    [RelayCommand]
    private void OpenUrl(string? url)
    {
        if (!string.IsNullOrEmpty(url)) Report(ExternalTools.OpenUrl(url));
    }

    [RelayCommand]
    private void CopyPath(RepoItem? item)
    {
        if (item is null) return;
        try { Clipboard.SetText(item.Path); }
        catch (System.Runtime.InteropServices.COMException) { /* clipboard busy */ }
    }

    // ================================================================ tree and list

    private void Reconcile(List<RepoEntry> entries)
    {
        var next = new Dictionary<string, RepoItem>(StringComparer.OrdinalIgnoreCase);
        var fresh = new Dictionary<string, RepoEntry>(StringComparer.OrdinalIgnoreCase);
        var collapsed = new HashSet<string>(Config.Ui.Collapsed, StringComparer.OrdinalIgnoreCase);
        var wasLoading = _loading;
        _loading = true;
        foreach (var e in entries)
        {
            if (next.ContainsKey(e.Path)) continue;
            var item = _items.TryGetValue(e.Path, out var existing) ? existing : new RepoItem(this, e);
            item.IsExpanded = !collapsed.Contains(e.Path);
            next[e.Path] = item;
            fresh[e.Path] = e;
        }
        var kept = RepoTags.KeepWithoutParent(
            Config, _items.Values.Select(i => i.Entry).ToList(), _repoTags, fresh.Values,
            root => _rootTags.GetValueOrDefault(root));
        foreach (var (path, item) in next) item.UpdateEntry(fresh[path]);
        _items = next;
        _loading = wasLoading;
        if (kept) SaveConfig();

        if (SelectedItem is not null && !_items.ContainsKey(SelectedItem.Path)) SelectedItem = null;
        BuildTree();
    }

    /// <summary>
    /// Works out the tags, puts every item under its parent, except nested repositories whose tag sets them
    /// apart, and recomputes all items. Needed whenever the list or any tags change.
    /// </summary>
    private void BuildTree()
    {
        var entries = _items.Values.Select(i => i.Entry).ToList();
        _repoTags = RepoTags.Resolve(Config, entries, root => _rootTags.GetValueOrDefault(root));
        if (RepoTags.RemoveRepeated(Config, entries, _repoTags)) SaveConfig();
        foreach (var item in _items.Values)
        {
            item.Parent = null;
            item.Children.Clear();
        }
        foreach (var item in _items.Values)
        {
            if (item.Entry.ParentPath is { } p && _items.TryGetValue(p, out var parent) && parent != item &&
                NestedPlacement.FollowsParent(item.Entry.Kind, TagOf(item.Path), TagOf(parent.Path).Tag))
            {
                item.Parent = parent;
                parent.Children.Add(item);
            }
        }
        foreach (var item in _items.Values)
        {
            item.Children.Sort((a, b) =>
            {
                var k = (a.Entry.Kind == RepoKind.Worktree).CompareTo(b.Entry.Kind == RepoKind.Worktree);
                return k != 0 ? k : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
        }
        _top = _items.Values.Where(i => i.Parent is null)
            .OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(i => i.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();
        foreach (var t in _top) SetLevel(t, 0);
        RecomputeAll(); // names and child issues depend on the tree

        static void SetLevel(RepoItem item, int level)
        {
            item.Level = level;
            foreach (var c in item.Children) SetLevel(c, level + 1);
        }
    }

    private void RecomputeAll()
    {
        foreach (var item in _items.Values) item.Recompute();
    }

    private void AfterStatusChange()
    {
        RecomputeAll(); // parents show their children's issues
        UpdateNavCounts();
        RebuildRows();
        RefreshDetail();
        UpdateSummary();
    }

    public void OnItemExpandedChanged(RepoItem item)
    {
        if (_loading) return;
        Config.Ui.Collapsed.RemoveAll(p => PathUtil.Same(p, item.Path));
        if (!item.IsExpanded) Config.Ui.Collapsed.Add(item.Path);
        RebuildRows();
    }

    [RelayCommand]
    private void ToggleExpand(RepoItem? item)
    {
        if (item is not null) item.IsExpanded = !item.IsExpanded;
    }

    [RelayCommand]
    private void ToggleGroup(TagGroup? group)
    {
        if (group is null) return;
        group.IsExpanded = !group.IsExpanded;
        Config.Ui.CollapsedGroups.RemoveAll(k => k == group.Key);
        if (!group.IsExpanded) Config.Ui.CollapsedGroups.Add(group.Key);
        RebuildRows();
    }

    /// <summary>One side bar filter applied to a whole tree (a tree shows or hides as one).</summary>
    private static bool NavMatches(RepoItem tree, NavEntry? nav) => nav?.Kind switch
    {
        NavKind.Issues => tree.SubtreeHasIssue,
        NavKind.UpstreamUpdates => tree.SubtreeHasUpstreamUpdates,
        NavKind.Untagged => !tree.SubtreeTagNames.Any(),
        NavKind.Tag => tree.SubtreeTagHits.Contains(nav.TagName!, TagPath.Comparer),
        _ => true,
    };

    /// <summary>Visible nodes of one tree, in display order.</summary>
    private void AddVisible(RepoItem node, List<ListRow> rows, string search)
    {
        if (!SubtreeVisible(node, search)) return;
        rows.Add(new RepoRow(node));
        if (!node.IsExpanded) return;
        foreach (var c in node.Children) AddVisible(c, rows, search);
    }

    private bool SubtreeVisible(RepoItem node, string search) =>
        node.Matches(search) || node.Children.Any(c => SubtreeVisible(c, search));

    private TagGroup Group(string key, string? tagName, string title, Brush brush, bool isSub = false)
    {
        if (!_groups.TryGetValue(key, out var g) || g.Title != title || !ReferenceEquals(g.Brush, brush) || g.IsSub != isSub)
        {
            g = new TagGroup(key, tagName, title, brush, isSub) { IsExpanded = !Config.Ui.CollapsedGroups.Contains(key) };
            _groups[key] = g;
        }
        return g;
    }

    public void RebuildRows()
    {
        if (_loading) return;
        var search = SearchText.Trim();
        var tag = SelectedTag;
        var trees = _top.Where(t => NavMatches(t, SelectedStatus) && NavMatches(t, tag) && SubtreeVisible(t, search)).ToList();
        var rows = new List<ListRow>();

        if (Config.Ui.GroupByTag)
        {
            // A chosen tag narrows the groups to its own: a top-level tag's group, or one sub group.
            string? onlyTop = null, onlyChild = null;
            if (tag is { Kind: NavKind.Tag, TagName: { } chosen })
            {
                var (parent, name) = TagPath.Split(chosen);
                onlyTop = parent ?? name;
                onlyChild = parent is null ? null : chosen;
            }

            void AddGroup(TagGroup group, List<RepoItem> members)
            {
                rows.Add(new GroupHeaderRow(group, members.Count, members.Count(m => m.SubtreeHasIssue)));
                if (group.IsExpanded)
                    foreach (var t in members) AddVisible(t, rows, search);
            }

            if (tag?.Kind != NavKind.Untagged)
            {
                foreach (var (top, children) in Config.TagTree())
                {
                    if (onlyTop is not null && !TagPath.Comparer.Equals(top.Name, onlyTop)) continue;
                    var members = trees.Where(t => t.SubtreeTagHits.Contains(top.Path, TagPath.Comparer)).ToList();
                    if (members.Count == 0) continue;
                    var group = Group("tag:" + top.Path, top.Path, top.Name, TagBrush(top.Path));
                    rows.Add(new GroupHeaderRow(group, members.Count, members.Count(m => m.SubtreeHasIssue)));
                    if (!group.IsExpanded) continue;

                    // Repositories with the top-level tag itself and none of its second-level tags come first.
                    var childPaths = new HashSet<string>(children.Select(c => c.Path), TagPath.Comparer);
                    if (onlyChild is null)
                        foreach (var t in members.Where(m => !m.SubtreeTagNames.Any(childPaths.Contains)))
                            AddVisible(t, rows, search);
                    foreach (var child in children)
                    {
                        if (onlyChild is not null && !TagPath.Comparer.Equals(child.Path, onlyChild)) continue;
                        var sub = members.Where(m => m.SubtreeTagNames.Contains(child.Path, TagPath.Comparer)).ToList();
                        if (sub.Count > 0)
                            AddGroup(Group("tag:" + child.Path, child.Path, child.Name, TagBrush(child.Path), isSub: true), sub);
                    }
                }
            }
            if (tag?.Kind != NavKind.Tag)
            {
                var untagged = trees.Where(t => !t.SubtreeTagNames.Any()).ToList();
                if (untagged.Count > 0) AddGroup(Group("untagged", null, Loc.Get("NavUntagged"), Palette.Neutral), untagged);
            }
        }
        else
        {
            foreach (var t in trees) AddVisible(t, rows, search);
        }

        _rebuilding = true;
        try
        {
            Rows = new ObservableCollection<ListRow>(rows);
            SelectedRow = SelectedItem is null
                ? null
                : rows.OfType<RepoRow>().FirstOrDefault(r => r.Item == SelectedItem);
        }
        finally
        {
            _rebuilding = false;
        }
        IsEmpty = _items.Count == 0;
        HasNoSources = Config.Roots.Count == 0 && Config.Repositories.Count == 0;
        UpdateSummary();
    }

    // ================================================================ side bar

    /// <summary>Stores the side bar's tag selection for the next start, or clears it when that is turned off.</summary>
    public void RememberNavSelection() =>
        Config.Ui.SelectedTag = Config.RememberTagFilter ? SelectedTag?.Key : null;

    /// <param name="preferredTagKey">Tag entry to select instead of the current one (used at start-up).</param>
    public void BuildNav(string? preferredTagKey = null)
    {
        var statusKey = SelectedStatus?.Key ?? nameof(NavKind.All);
        var tagKey = preferredTagKey ?? SelectedTag?.Key ?? nameof(NavKind.AllTags);
        var wasLoading = _loading;
        _loading = true;
        if (StatusNav.Count == 0)
        {
            StatusNav.Add(new NavEntry(NavKind.All));
            StatusNav.Add(new NavEntry(NavKind.Issues));
            StatusNav.Add(new NavEntry(NavKind.UpstreamUpdates));
        }
        TagNav.Clear();
        TagNav.Add(new NavEntry(NavKind.AllTags));
        foreach (var (top, children) in Config.TagTree())
        {
            var folded = children.Count > 0 && Config.Ui.CollapsedTags.Contains(top.Path, TagPath.Comparer);
            TagNav.Add(new NavEntry(NavKind.Tag, top.Path)
            {
                Brush = TagBrush(top.Path), HasChildren = children.Count > 0, IsExpanded = !folded,
            });
            if (folded) continue;
            foreach (var child in children)
                TagNav.Add(new NavEntry(NavKind.Tag, child.Path) { Brush = TagBrush(child.Path), Level = 1 });
        }
        TagNav.Add(new NavEntry(NavKind.Untagged) { Brush = Palette.Neutral });
        SelectedStatus = StatusNav.FirstOrDefault(n => n.Key == statusKey) ?? StatusNav[0];
        // A second-level tag folded out of sight hands the selection to its top-level tag.
        SelectedTag = TagNav.FirstOrDefault(n => n.Key == tagKey)
                      ?? (tagKey.StartsWith("tag:", StringComparison.Ordinal)
                          ? TagNav.FirstOrDefault(n => n.IsTag && TagPath.Comparer.Equals(n.TagName, tagKey[4..]))
                          : null)
                      ?? (tagKey.StartsWith("tag:", StringComparison.Ordinal)
                          ? TagNav.FirstOrDefault(n => n.IsTag && TagPath.Comparer.Equals(n.TagName, TagPath.Top(tagKey[4..])))
                          : null)
                      ?? TagNav[0];
        UpdateNavCounts();
        _loading = wasLoading;
    }

    /// <summary>Status counts follow the chosen tag, tag counts follow the chosen status.</summary>
    private void UpdateNavCounts()
    {
        foreach (var n in StatusNav.Concat(TagNav))
        {
            n.Title = n.Kind switch
            {
                NavKind.All => Loc.Get("NavAll"),
                NavKind.Issues => Loc.Get("NavIssues"),
                NavKind.UpstreamUpdates => Loc.Get("NavUpstream"),
                NavKind.AllTags => Loc.Get("NavAllTags"),
                NavKind.Untagged => Loc.Get("NavUntagged"),
                _ => n.TagName is { } path ? TagPath.Split(path).Name : "",
            };
            var other = n.IsTagFilter ? SelectedStatus : SelectedTag;
            var trees = _top.Where(t => NavMatches(t, n) && NavMatches(t, other)).ToList();
            n.Count = trees.Count;
            // "All" sits right above "Needs attention", whose own count already says how many need attention.
            n.Issues = n.Kind is NavKind.Issues or NavKind.All || other?.Kind == NavKind.Issues
                ? 0
                : trees.Count(t => t.SubtreeHasIssue);
        }
    }

    [RelayCommand]
    private void NewTag() => NewTagUnder(null);

    /// <summary>Side bar: a new second-level tag below the clicked tag's top-level tag.</summary>
    [RelayCommand]
    private void NewChildTag(NavEntry? entry)
    {
        if (entry is { Kind: NavKind.Tag, TagName: { } path }) NewTagUnder(TagPath.Top(path));
    }

    private void NewTagUnder(string? parent)
    {
        if (AskNewTag(parent) is null) return;
        if (parent is not null) SetTagFolded(parent, false);
        EnsureTagDefinitions();
        SaveConfig();
        _groups.Clear();
        BuildNav();
        RebuildRows();
    }

    /// <summary>Folds a top-level tag's second-level tags in the side bar, or shows them.</summary>
    [RelayCommand]
    private void ToggleTagFold(NavEntry? entry)
    {
        if (entry is not { HasChildren: true, TagName: { } path }) return;
        SetTagFolded(path, entry.IsExpanded);
        BuildNav();
        RebuildRows(); // a folded-away second-level tag hands the selection to its top-level tag
    }

    private void SetTagFolded(string top, bool folded)
    {
        Config.Ui.CollapsedTags.RemoveAll(t => TagPath.Comparer.Equals(t, top));
        if (folded) Config.Ui.CollapsedTags.Add(top);
    }

    /// <summary>
    /// Shows the new-tag dialog (with <paramref name="parent"/> chosen as the parent) and adds the definition;
    /// returns the new tag's path, or null when cancelled.
    /// </summary>
    private string? AskNewTag(string? parent = null)
    {
        var dialog = new Views.NewTagWindow(this, parent) { Owner = Application.Current.MainWindow };
        if (dialog.ShowDialog() != true) return null;
        var def = new TagDefinition { Name = dialog.TagName, Parent = dialog.TagParent, Color = dialog.TagColor };
        Config.Tags.Add(def);
        return def.Path;
    }

    /// <summary>Gives a repository a name shown in Chino Repo Manager only; empty or the original name clears it.</summary>
    [RelayCommand]
    private void RenameRepo(RepoItem? item)
    {
        if (item is null) return;
        var dialog = new Views.RenameWindow(item) { Owner = Application.Current.MainWindow };
        if (dialog.ShowDialog() != true) return;
        var name = dialog.NewName;
        Config.GetOrAddRepo(item.Path).DisplayName =
            name.Length == 0 || name == item.DefaultName ? null : name;
        _ = OnRepoSettingsChangedAsync(item, reinspect: false);
    }

    /// <summary>Context menu: creates a tag and puts it on the given repositories at once.</summary>
    public void NewTagFor(IReadOnlyList<RepoItem> items)
    {
        if (items.Count == 0 || AskNewTag() is not { } name) return;
        _groups.Clear();
        SetRepoTag(items, name);
    }

    /// <summary>
    /// Gives the repositories this tag instead of the one they have; null takes their own tag away. Everything
    /// below them without a different tag follows (see <see cref="RepoTags"/>).
    /// </summary>
    public void SetRepoTag(IReadOnlyList<RepoItem> items, string? tag)
    {
        var changed = false;
        foreach (var item in items)
        {
            if (!_items.ContainsKey(item.Path) || Config.FindRepo(item.Path)?.Tag == tag) continue;
            Config.GetOrAddRepo(item.Path).Tag = tag;
            changed = true;
        }
        if (changed) _ = OnRepoSettingsChangedAsync(items[0], reinspect: false);
    }

    // ================================================================ moving tags

    /// <summary>
    /// Side bar: puts a tag under a top-level tag, or makes it top-level (null), in front of the sibling
    /// <paramref name="before"/> or behind all of them (null). Under the parent it has, only the order changes.
    /// Asks first when second-level tags move along or tags would merge. True when something changed.
    /// </summary>
    public async Task<bool> MoveTagAsync(string path, string? newParent, string? before)
    {
        var steps = TagMove.Plan(Config, path, newParent);
        if (steps.Count == 0 &&
            (Config.FindTag(path) is not { } tag || !TagPath.Comparer.Equals(tag.Parent, newParent))) return false;
        var merges = steps.Where(s => s.Merges).ToList();
        if (merges.Count > 0 || steps.Count > 1)
        {
            static string Line(TagMoveStep s) => $"{TagText.Label(s.From)} → {TagText.Label(s.To)}";
            var text = new List<string>();
            if (steps.Count > 1) text.Add(Loc.F("TagMoveMessage", string.Join("\n", steps.Select(Line))));
            if (merges.Count > 0) text.Add(Loc.F("TagMergeMessage", string.Join("\n", merges.Select(Line))));
            var box = new Wpf.Ui.Controls.MessageBox
            {
                Owner = Application.Current.MainWindow,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Title = Loc.Get(merges.Count > 0 ? "TagMergeTitle" : "TagMoveTitle"),
                Content = string.Join("\n\n", text),
                PrimaryButtonText = Loc.Get(merges.Count > 0 ? "TagMerge" : "TagMoveAction"),
                CloseButtonText = Loc.Get("Cancel"),
            };
            if (await box.ShowDialogAsync() != Wpf.Ui.Controls.MessageBoxResult.Primary) return false;
        }

        var renames = steps.ToDictionary(s => s.From, s => s.To, TagPath.Comparer);
        var selected = SelectedTag is { Kind: NavKind.Tag, TagName: { } name } ? "tag:" + TagPath.Rename(name, renames) : null;
        TagMove.Apply(Config, steps);
        // A tag that merged into another stays where that one is.
        var placed = TagMove.Place(
            Config, steps.Count == 0 ? [path] : steps.Where(s => !s.Merges).Select(s => s.To), before);
        if (steps.Count == 0 && !placed) return false;
        if (newParent is not null) SetTagFolded(newParent, false); // the moved tag stays in view
        EnsureTagDefinitions();
        SaveConfig();
        _groups.Clear();
        BuildTree();
        BuildNav(selected);
        RebuildRows();
        RefreshDetail();
        return true;
    }

    /// <summary>Shows a folded top-level tag's second-level tags, so something can be dropped on them.</summary>
    public void UnfoldTag(string top)
    {
        SetTagFolded(top, false);
        BuildNav();
    }

    // ================================================================ detail, summary, banner

    public void RefreshDetail() =>
        Detail = SelectedItem is null ? null : new RepoDetailViewModel(this, SelectedItem);

    private void UpdateSummary()
    {
        var all = _items.Values.ToList();
        var text = Loc.F("Summary", all.Count,
            all.Count(i => i.HasUncommitted), all.Count(i => i.HasUnpushed), all.Count(i => i.HasRemoteUpdates));
        if (_lastRefresh is { } t)
            text += "  ·  " + (_lastElapsed is { } e
                ? Loc.F("LastRefreshElapsed", t, e.TotalSeconds)
                : Loc.F("LastRefresh", t));
        SummaryText = text;
    }

    public void ShowBanner(InfoBarSeverity severity, string message)
    {
        BannerSeverity = severity;
        BannerTitle = Loc.Get(severity switch
        {
            InfoBarSeverity.Error => "BannerError",
            InfoBarSeverity.Warning => "BannerWarning",
            _ => "BannerInfo",
        });
        BannerMessage = message;
        BannerOpen = true;
    }

    private void OnLanguageChanged()
    {
        RecomputeAll();
        _groups.Clear();
        UpdateNavCounts();
        RebuildRows();
        RefreshDetail();
        UpdateSummary();
    }

    // ================================================================ settings

    /// <summary>Called after the settings window saved; rescans when the scan rules changed.</summary>
    public void ApplySettings(bool rescan, bool gitChanged)
    {
        Loc.Instance.SetLanguage(Config.Language);
        ThemeService.Apply(Config.Theme);
        EnsureTagDefinitions();
        if (gitChanged)
        {
            BannerOpen = false;
            CreateGit();
        }
        GitExtensionsExe = ExternalTools.LocateGitExtensions(Config.GitExtensionsPath);
        UpdateRemoteTimer();
        _groups.Clear();
        BuildTree();
        BuildNav();
        RebuildRows();
        RefreshDetail();
        SaveConfig();
        if (rescan && _git is not null) _ = RefreshAsync();
    }
}
