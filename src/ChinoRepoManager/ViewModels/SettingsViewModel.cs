using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using ChinoRepoManager.Core.Config;
using ChinoRepoManager.Core.Git;
using ChinoRepoManager.Localization;
using ChinoRepoManager.Services;
using Scope = ChinoRepoManager.Core.Config.PushScope;

namespace ChinoRepoManager.ViewModels;

/// <summary>Editable copy of the configuration; <see cref="Apply"/> writes it back.</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly AppConfig _config;

    public SettingsViewModel(AppConfig config)
    {
        _config = config;
        Languages =
        [
            new("auto", Loc.Get("LangAuto")),
            new("zh-CN", "简体中文"),
            new("en-US", "English"),
        ];
        Themes =
        [
            new("system", Loc.Get("ThemeSystem")),
            new("light", Loc.Get("ThemeLight")),
            new("dark", Loc.Get("ThemeDark")),
        ];
        Scopes =
        [
            new(Scope.AllBranches, Loc.Get("ScopeAll")),
            new(Scope.CurrentBranch, Loc.Get("ScopeCurrent")),
        ];

        _language = Languages.FirstOrDefault(l => l.Value == config.Language) ?? Languages[0];
        _theme = Themes.FirstOrDefault(t => t.Value == config.Theme) ?? Themes[0];
        _gitPath = config.GitPath ?? "";
        _gitExtensionsPath = config.GitExtensionsPath ?? "";
        _maxParallelism = config.MaxParallelism;
        _refreshOnStartup = config.RefreshOnStartup;
        _groupByTag = config.Ui.GroupByTag;
        _tagAddedRepos = config.TagAddedRepos;
        _countUntracked = config.CountUntracked;
        _countStash = config.CountStash;
        _pushScope = Scopes.First(s => s.Value == config.PushScope);
        _remoteInterval = config.RemoteCheckIntervalMinutes;
        _remoteTimeout = config.RemoteTimeoutSeconds;
        _excludesText = string.Join(Environment.NewLine, config.Excludes);

        foreach (var r in config.Roots)
        {
            Roots.Add(new RootEdit
            {
                Path = r.Path,
                Enabled = r.Enabled,
                Recursive = r.Recursive,
                MaxDepth = r.MaxDepth,
                TagsText = string.Join(", ", r.Tags),
            });
        }
        foreach (var t in config.Tags)
            Tags.Add(new TagEdit { Name = t.Name, Color = t.Color, OriginalName = t.Name });
        foreach (var r in config.Repositories)
            AddedRepos.Add(new AddedRepoEdit { Path = r.Path, Submodules = r.Submodules });
        foreach (var h in config.HiddenRepos) HiddenRepos.Add(h);

        DetectedGit = GitInstall.Locate(null)?.DisplayPath ?? Loc.Get("NotFound");
        DetectedGitExtensions = ExternalTools.LocateGitExtensions(null) ?? Loc.Get("NotFound");
    }

    public IReadOnlyList<Option<string>> Languages { get; }
    public IReadOnlyList<Option<string>> Themes { get; }
    public IReadOnlyList<Option<PushScope>> Scopes { get; }
    public IReadOnlyList<string> Colors => Palette.TagColors;

    public string DetectedGit { get; }
    public string DetectedGitExtensions { get; }
    public string ConfigFolder => JsonStore.AppDirectory;

    [ObservableProperty] private Option<string> _language;
    [ObservableProperty] private Option<string> _theme;
    [ObservableProperty] private string _gitPath;
    [ObservableProperty] private string _gitExtensionsPath;
    [ObservableProperty] private double? _maxParallelism;
    [ObservableProperty] private bool _refreshOnStartup;
    [ObservableProperty] private bool _groupByTag;
    [ObservableProperty] private bool _tagAddedRepos;
    [ObservableProperty] private bool _countUntracked;
    [ObservableProperty] private bool _countStash;
    [ObservableProperty] private Option<PushScope> _pushScope;
    [ObservableProperty] private double? _remoteInterval;
    [ObservableProperty] private double? _remoteTimeout;
    [ObservableProperty] private string _excludesText;
    [ObservableProperty] private string? _error;

    public ObservableCollection<RootEdit> Roots { get; } = [];
    public ObservableCollection<TagEdit> Tags { get; } = [];
    public ObservableCollection<AddedRepoEdit> AddedRepos { get; } = [];
    public ObservableCollection<string> HiddenRepos { get; } = [];

    [RelayCommand]
    private void AddAddedRepos()
    {
        var dialog = new OpenFolderDialog { Multiselect = true, Title = Loc.Get("PickRepos") };
        if (dialog.ShowDialog() != true) return;
        var rejected = new List<string>();
        foreach (var folder in dialog.FolderNames)
        {
            if (!MainViewModel.IsRepoRoot(folder))
            {
                rejected.Add(folder);
                continue;
            }
            var path = ChinoRepoManager.Core.PathUtil.Normalize(folder);
            var hidden = HiddenRepos.FirstOrDefault(h => ChinoRepoManager.Core.PathUtil.Same(h, path));
            if (hidden is not null) HiddenRepos.Remove(hidden);
            if (!AddedRepos.Any(r => ChinoRepoManager.Core.PathUtil.Same(r.Path, path)))
                AddedRepos.Add(new AddedRepoEdit { Path = path });
        }
        Error = rejected.Count > 0 ? Loc.F("NotRepoRoot", string.Join("\n", rejected)) : null;
    }

    [RelayCommand]
    private void RemoveAddedRepo(AddedRepoEdit? repo)
    {
        if (repo is not null) AddedRepos.Remove(repo);
    }

    [RelayCommand]
    private void RestoreHidden(string? path)
    {
        if (path is not null) HiddenRepos.Remove(path);
    }

    [RelayCommand]
    private void AddRoot()
    {
        var dialog = new OpenFolderDialog { Multiselect = true, Title = Loc.Get("PickFolders") };
        if (dialog.ShowDialog() != true) return;
        foreach (var folder in dialog.FolderNames)
        {
            if (Roots.Any(r => string.Equals(r.Path.TrimEnd('\\'), folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))
                continue;
            Roots.Add(new RootEdit { Path = folder });
        }
    }

    [RelayCommand]
    private void BrowseRoot(RootEdit? root)
    {
        if (root is null) return;
        var dialog = new OpenFolderDialog { Title = Loc.Get("PickFolder") };
        if (Directory.Exists(root.Path)) dialog.InitialDirectory = root.Path;
        if (dialog.ShowDialog() == true) root.Path = dialog.FolderName;
    }

    [RelayCommand]
    private void RemoveRoot(RootEdit? root)
    {
        if (root is not null) Roots.Remove(root);
    }

    [RelayCommand]
    private void BrowseGit()
    {
        var dialog = new OpenFileDialog { Filter = "git.exe|git.exe|*.exe|*.exe", Title = "git.exe" };
        if (dialog.ShowDialog() == true) GitPath = dialog.FileName;
    }

    [RelayCommand]
    private void BrowseGitExtensions()
    {
        var dialog = new OpenFileDialog { Filter = "GitExtensions.exe|GitExtensions.exe|*.exe|*.exe", Title = "GitExtensions.exe" };
        if (dialog.ShowDialog() == true) GitExtensionsPath = dialog.FileName;
    }

    [RelayCommand]
    private void AddTag()
    {
        var n = 1;
        string name;
        do name = Loc.F("NewTagName", n++);
        while (Tags.Any(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)));
        Tags.Add(new TagEdit { Name = name, Color = Palette.TagColors[Tags.Count % Palette.TagColors.Length] });
    }

    [RelayCommand]
    private void RemoveTag(TagEdit? tag)
    {
        if (tag is not null) Tags.Remove(tag);
    }

    [RelayCommand]
    private void ResetExcludes() => ExcludesText = string.Join(Environment.NewLine, AppConfig.DefaultExcludes());

    /// <summary>Validates and copies the edits into the configuration.</summary>
    /// <returns>false when something is invalid (see <see cref="Error"/>).</returns>
    public bool Apply(out bool rescan, out bool gitChanged)
    {
        rescan = gitChanged = false;
        var tagNames = Tags.Select(t => t.Name.Trim()).ToList();
        if (tagNames.Any(string.IsNullOrEmpty))
        {
            Error = Loc.Get("ErrTagEmpty");
            return false;
        }
        if (tagNames.Distinct(StringComparer.OrdinalIgnoreCase).Count() != tagNames.Count)
        {
            Error = Loc.Get("ErrTagDuplicate");
            return false;
        }
        Error = null;

        var newRoots = Roots
            .Where(r => !string.IsNullOrWhiteSpace(r.Path))
            .Select(r => new ScanRoot
            {
                Path = r.Path.Trim().Trim('"'),
                Enabled = r.Enabled,
                Recursive = r.Recursive,
                MaxDepth = (int)Math.Max(0, r.MaxDepth ?? 0),
                Tags = SplitTags(r.TagsText),
            }).ToList();
        var newExcludes = ExcludesText
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .ToList();

        var newAdded = AddedRepos.Select(r => new AddedRepo { Path = r.Path, Submodules = r.Submodules }).ToList();
        var newHidden = HiddenRepos.ToList();

        rescan = !Same(_config.Roots, newRoots) || !_config.Excludes.SequenceEqual(newExcludes) ||
                 _config.CountUntracked != CountUntracked || _config.PushScope != PushScope.Value ||
                 !newAdded.Select(r => (r.Path, r.Submodules)).SequenceEqual(_config.Repositories.Select(r => (r.Path, r.Submodules))) ||
                 !newHidden.SequenceEqual(_config.HiddenRepos);
        gitChanged = (_config.GitPath ?? "") != GitPath.Trim();

        // Renamed tags follow into every repository and root; deleted tags disappear everywhere.
        var renames = Tags.Where(t => t.OriginalName is not null && t.OriginalName != t.Name.Trim())
            .ToDictionary(t => t.OriginalName!, t => t.Name.Trim(), StringComparer.OrdinalIgnoreCase);
        var kept = new HashSet<string>(tagNames, StringComparer.OrdinalIgnoreCase);
        List<string> Fix(List<string> list) => list
            .Select(t => renames.TryGetValue(t, out var n) ? n : t)
            .Where(kept.Contains)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        foreach (var repo in _config.Repos.Values) repo.Tags = Fix(repo.Tags);
        foreach (var root in newRoots)
        {
            root.Tags = root.Tags.Select(t => renames.TryGetValue(t, out var n) ? n : t)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            // New tags typed into a root become definitions too.
            foreach (var t in root.Tags.Where(t => !kept.Contains(t)))
            {
                kept.Add(t);
                Tags.Add(new TagEdit { Name = t, Color = Palette.TagColors[Tags.Count % Palette.TagColors.Length] });
            }
        }

        _config.Language = Language.Value;
        _config.Theme = Theme.Value;
        _config.GitPath = string.IsNullOrWhiteSpace(GitPath) ? null : GitPath.Trim();
        _config.GitExtensionsPath = string.IsNullOrWhiteSpace(GitExtensionsPath) ? null : GitExtensionsPath.Trim();
        _config.MaxParallelism = (int)Math.Max(0, MaxParallelism ?? 0);
        _config.RefreshOnStartup = RefreshOnStartup;
        _config.Ui.GroupByTag = GroupByTag;
        _config.TagAddedRepos = TagAddedRepos;
        _config.CountUntracked = CountUntracked;
        _config.CountStash = CountStash;
        _config.PushScope = PushScope.Value;
        _config.RemoteCheckIntervalMinutes = (int)Math.Max(0, RemoteInterval ?? 0);
        _config.RemoteTimeoutSeconds = (int)Math.Clamp(RemoteTimeout ?? 20, 3, 600);
        _config.Roots = newRoots;
        _config.Excludes = newExcludes;
        _config.Repositories = newAdded;
        _config.HiddenRepos = newHidden;
        _config.Tags = Tags.Select(t => new TagDefinition { Name = t.Name.Trim(), Color = t.Color }).ToList();
        return true;
    }

    private static List<string> SplitTags(string? text) =>
        (text ?? "").Split([',', '，', ';', '；'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList();

    private static bool Same(List<ScanRoot> a, List<ScanRoot> b) =>
        a.Count == b.Count && a.Zip(b).All(p =>
            p.First.Path == p.Second.Path && p.First.Enabled == p.Second.Enabled &&
            p.First.Recursive == p.Second.Recursive && p.First.MaxDepth == p.Second.MaxDepth);
}

public sealed partial class RootEdit : ObservableObject
{
    [ObservableProperty] private string _path = "";
    [ObservableProperty] private bool _enabled = true;
    [ObservableProperty] private bool _recursive = true;
    [ObservableProperty] private double? _maxDepth = 6;
    [ObservableProperty] private string _tagsText = "";
}

public sealed partial class AddedRepoEdit : ObservableObject
{
    [ObservableProperty] private string _path = "";
    [ObservableProperty] private bool _submodules;
}

public sealed partial class TagEdit : ObservableObject
{
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _color = "#3B82F6";

    /// <summary>Name when the window opened; null for a tag added in this session.</summary>
    public string? OriginalName { get; init; }
}
