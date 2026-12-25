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
        OpenActions =
        [
            new(RepoOpenAction.Folder, Loc.Get("OpenActionFolder")),
            new(RepoOpenAction.GitExtensions, Loc.Get("OpenActionGitExt")),
        ];

        _language = Languages.FirstOrDefault(l => l.Value == config.Language) ?? Languages[0];
        _theme = Themes.FirstOrDefault(t => t.Value == config.Theme) ?? Themes[0];
        _gitPath = config.GitPath ?? "";
        _gitExtensionsPath = config.GitExtensionsPath ?? "";
        _doubleClickAction = OpenActions.FirstOrDefault(a => a.Value == config.DoubleClickAction) ?? OpenActions[0];
        _maxParallelism = config.MaxParallelism;
        _refreshOnStartup = config.RefreshOnStartup;
        _groupByTag = config.Ui.GroupByTag;
        _rememberTagFilter = config.RememberTagFilter;
        _tagAddedRepos = config.TagAddedRepos;
        _customTagOrder = config.CustomTagOrder;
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
        foreach (var (top, children) in config.TagTree())
        {
            var topEdit = AddTagEdit(new TagEdit { Name = top.Name, Color = top.Color, OriginalPath = top.Path, Index = config.Tags.IndexOf(top), Order = top.Order });
            foreach (var child in children)
                AddTagEdit(new TagEdit { Name = child.Name, Color = child.Color, OriginalPath = child.Path, Parent = topEdit,
                    Index = config.Tags.IndexOf(child), Order = child.Order, OrderedUnder = topEdit });
        }
        foreach (var r in config.Repositories)
            AddedRepos.Add(new AddedRepoEdit { Path = r.Path, Submodules = r.Submodules });
        foreach (var h in config.HiddenRepos) HiddenRepos.Add(h);

        DetectedGit = GitInstall.Locate(null)?.DisplayPath ?? Loc.Get("NotFound");
        DetectedGitExtensions = ExternalTools.LocateGitExtensions(null) ?? Loc.Get("NotFound");
    }

    public IReadOnlyList<Option<string>> Languages { get; }
    public IReadOnlyList<Option<string>> Themes { get; }
    public IReadOnlyList<Option<PushScope>> Scopes { get; }
    public IReadOnlyList<Option<RepoOpenAction>> OpenActions { get; }
    public IReadOnlyList<string> Colors => Palette.TagColors;

    public string DetectedGit { get; }
    public string DetectedGitExtensions { get; }
    public string ConfigFolder => JsonStore.AppDirectory;

    [ObservableProperty] private Option<string> _language;
    [ObservableProperty] private Option<string> _theme;
    [ObservableProperty] private string _gitPath;
    [ObservableProperty] private string _gitExtensionsPath;
    [ObservableProperty] private Option<RepoOpenAction> _doubleClickAction;
    [ObservableProperty] private double? _maxParallelism;
    [ObservableProperty] private bool _refreshOnStartup;
    [ObservableProperty] private bool _groupByTag;
    [ObservableProperty] private bool _rememberTagFilter;
    [ObservableProperty] private bool _tagAddedRepos;
    [ObservableProperty] private bool _customTagOrder;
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

    // ------------------------------------------------------------ tags (two levels)

    /// <summary>Tags merged into another one in this session; their references follow the survivor on save.</summary>
    private readonly List<TagEdit> _merged = [];

    private TagEdit AddTagEdit(TagEdit tag)
    {
        tag.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TagEdit.IsChecked)) OnCheckedChanged();
        };
        Tags.Add(tag);
        return tag;
    }

    public bool HasCheckedTags => Tags.Any(t => t.IsChecked);

    /// <summary>The "select all" box: on, off, or mixed (null).</summary>
    public bool? AllTagsChecked
    {
        get => Tags.Count > 0 && Tags.All(t => t.IsChecked) ? true : Tags.Any(t => t.IsChecked) ? null : false;
        set
        {
            foreach (var t in Tags) t.IsChecked = value == true;
        }
    }

    private void OnCheckedChanged()
    {
        OnPropertyChanged(nameof(HasCheckedTags));
        OnPropertyChanged(nameof(AllTagsChecked));
    }

    /// <summary>Top-level tags, for the "Move under" menu.</summary>
    public IEnumerable<TagEdit> TopTags => Tags.Where(t => !t.IsChild);

    [RelayCommand]
    private void AddTag() => AddTagUnder(null);

    /// <summary>Adds a second-level tag below a top-level one, in its colour.</summary>
    [RelayCommand]
    private void AddChildTag(TagEdit? parent)
    {
        if (parent is { IsChild: false }) AddTagUnder(parent);
    }

    private void AddTagUnder(TagEdit? parent)
    {
        var n = 1;
        string name;
        do name = Loc.F("NewTagName", n++);
        while (Tags.Any(t => t.Parent == parent && TagPath.Comparer.Equals(t.Name.Trim(), name)));
        AddTagEdit(new TagEdit
        {
            Name = name,
            Parent = parent,
            Color = parent?.Color ?? Palette.TagColors[Tags.Count % Palette.TagColors.Length],
        });
        ReorderTags();
    }

    /// <summary>The ticked second-level tags become top-level tags.</summary>
    [RelayCommand]
    private async Task MakeCheckedTopLevel()
    {
        var moves = Tags.Where(t => t.IsChecked && t.IsChild).Select(t => (t, (TagEdit?)null)).ToList();
        await MoveAsync(moves);
    }

    /// <summary>
    /// The ticked tags go under <paramref name="parent"/>; a ticked top-level tag takes its second-level tags
    /// along, all side by side under the new parent.
    /// </summary>
    [RelayCommand]
    private async Task MoveCheckedUnder(TagEdit? parent)
    {
        if (parent is null || parent.IsChild) return;
        var moving = new List<TagEdit>();
        foreach (var t in Tags.Where(t => t.IsChecked && t != parent && t.Parent != parent).ToList())
        {
            // Second-level tags first, so a top-level tag has none left when it moves.
            moving.AddRange(Tags.Where(c => c.Parent == t && c != parent && !moving.Contains(c)));
            if (!moving.Contains(t)) moving.Add(t);
        }
        await MoveAsync(moving.Select(t => (t, (TagEdit?)parent)).ToList());
    }

    /// <summary>
    /// Gives tags a new parent (null: top-level). A tag whose new path is already taken merges into the tag
    /// there, after asking; the merged tag goes away and its repositories get the other one.
    /// </summary>
    private async Task MoveAsync(List<(TagEdit Tag, TagEdit? Parent)> moves)
    {
        if (moves.Count == 0) return;
        TagEdit? Existing(TagEdit tag, TagEdit? parent) => Tags.FirstOrDefault(o =>
            o != tag && o.Parent == parent && !moves.Any(m => m.Tag == o) && TagPath.Comparer.Equals(o.Name.Trim(), tag.Name.Trim()));

        var merges = moves.Select(m => (m.Tag, Into: Existing(m.Tag, m.Parent))).Where(m => m.Into is not null).ToList();
        if (merges.Count > 0)
        {
            var lines = string.Join("\n", merges.Select(m => $"{TagText.Label(m.Tag.NewPath)} → {TagText.Label(m.Into!.NewPath)}"));
            if (!await ConfirmAsync(Loc.Get("TagMergeTitle"), Loc.F("TagMergeMessage", lines), Loc.Get("TagMerge"))) return;
        }
        foreach (var (tag, parent) in moves)
        {
            if (Existing(tag, parent) is { } into)
            {
                tag.MergedInto = into;
                _merged.Add(tag);
                Tags.Remove(tag);
            }
            else
            {
                tag.Parent = parent;
            }
        }
        ReorderTags();
        OnCheckedChanged();
    }

    /// <summary>Deletes the ticked tags; a top-level tag takes its second-level tags along. Asks first.</summary>
    [RelayCommand]
    private async Task RemoveCheckedTags()
    {
        var doomed = Tags.Where(t => t.IsChecked).ToList();
        doomed.AddRange(Tags.Where(c => c.Parent is { } p && doomed.Contains(p) && !doomed.Contains(c)).ToList());
        if (doomed.Count == 0) return;
        if (!await ConfirmAsync(Loc.Get("TagDeleteTitle"), Loc.F("TagDeleteMany", doomed.Count), Loc.Get("Remove"))) return;
        foreach (var t in doomed) Tags.Remove(t);
        OnCheckedChanged();
    }

    private static async Task<bool> ConfirmAsync(string title, string message, string action)
    {
        var box = new Wpf.Ui.Controls.MessageBox
        {
            Owner = System.Windows.Application.Current.Windows.OfType<System.Windows.Window>().FirstOrDefault(w => w.IsActive),
            WindowStartupLocation = System.Windows.WindowStartupLocation.CenterOwner,
            Title = title,
            Content = message,
            PrimaryButtonText = action,
            CloseButtonText = Loc.Get("Cancel"),
        };
        return await box.ShowDialogAsync() == Wpf.Ui.Controls.MessageBoxResult.Primary;
    }

    /// <summary>Puts the tags in tree order: top-level tags in their order, each followed by its second-level tags.</summary>
    private void ReorderTags()
    {
        var order = Tags.Where(t => !t.IsChild).SelectMany(top => Tags.Where(c => c.Parent == top).Prepend(top)).ToList();
        order.AddRange(Tags.Where(t => !order.Contains(t)));
        for (var i = 0; i < order.Count; i++)
        {
            var at = Tags.IndexOf(order[i]);
            if (at != i) Tags.Move(at, i);
        }
    }

    /// <summary>The first problem with the tags, or null.</summary>
    private string? ValidateTags()
    {
        foreach (var t in Tags)
        {
            var name = t.Name.Trim();
            if (name.Length == 0) return Loc.Get("ErrTagEmpty");
            if (!TagPath.IsValidName(name)) return Loc.Get("ErrTagSlash");
        }
        var paths = Tags.Select(t => t.NewPath).ToList();
        return paths.Distinct(TagPath.Comparer).Count() != paths.Count ? Loc.Get("ErrTagDuplicate") : null;
    }

    [RelayCommand]
    private void ResetExcludes() => ExcludesText = string.Join(Environment.NewLine, AppConfig.DefaultExcludes());

    /// <summary>Validates and copies the edits into the configuration.</summary>
    /// <returns>false when something is invalid (see <see cref="Error"/>).</returns>
    public bool Apply(out bool rescan, out bool gitChanged)
    {
        rescan = gitChanged = false;
        if (ValidateTags() is { } tagError)
        {
            Error = tagError;
            return false;
        }
        if (Roots.FirstOrDefault(r => SplitTags(r.TagsText).Count > 1) is { } several)
        {
            Error = Loc.F("ErrOneDefaultTag", several.Path);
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

        // Renamed tags (a new name or a new parent) follow into every repository and root, a top-level tag's
        // second-level tags along with it; deleted tags disappear from repositories. Tags typed into a root
        // that do not exist yet are defined when the main window applies the settings.
        var renames = Tags.Where(t => t.OriginalPath is not null && t.OriginalPath != t.NewPath)
            .ToDictionary(t => t.OriginalPath!, t => t.NewPath, TagPath.Comparer);
        // A merged tag's references go to the tag it ended up in, unless that one was deleted afterwards.
        foreach (var m in _merged.Where(m => m.OriginalPath is not null))
        {
            var into = m.MergedInto;
            while (into?.MergedInto is not null) into = into.MergedInto;
            if (into is not null && Tags.Contains(into)) renames[m.OriginalPath!] = into.NewPath;
        }
        var kept = new HashSet<string>(Tags.Select(t => t.NewPath), TagPath.Comparer);
        _config.Roots = newRoots;
        _config.RenameTagRefs(renames);
        foreach (var repo in _config.Repos.Values) repo.Tags.RemoveAll(t => !kept.Contains(t));

        _config.Language = Language.Value;
        _config.Theme = Theme.Value;
        _config.GitPath = string.IsNullOrWhiteSpace(GitPath) ? null : GitPath.Trim();
        _config.GitExtensionsPath = string.IsNullOrWhiteSpace(GitExtensionsPath) ? null : GitExtensionsPath.Trim();
        _config.DoubleClickAction = DoubleClickAction.Value;
        _config.MaxParallelism = (int)Math.Max(0, MaxParallelism ?? 0);
        _config.RefreshOnStartup = RefreshOnStartup;
        _config.Ui.GroupByTag = GroupByTag;
        _config.RememberTagFilter = RememberTagFilter;
        _config.TagAddedRepos = TagAddedRepos;
        _config.CustomTagOrder = CustomTagOrder;
        _config.CountUntracked = CountUntracked;
        _config.CountStash = CountStash;
        _config.PushScope = PushScope.Value;
        _config.RemoteCheckIntervalMinutes = (int)Math.Max(0, RemoteInterval ?? 0);
        _config.RemoteTimeoutSeconds = (int)Math.Clamp(RemoteTimeout ?? 20, 3, 600);
        _config.Excludes = newExcludes;
        _config.Repositories = newAdded;
        _config.HiddenRepos = newHidden;
        // The window lists them as the side bar does; the definitions keep the default order.
        _config.Tags = Tags.OrderBy(t => t.Index).Select(t => new TagDefinition
        {
            Name = t.Name.Trim(), Parent = t.Parent?.Name.Trim(), Color = t.Color,
            Order = t.Parent == t.OrderedUnder ? t.Order : null,
        }).ToList();
        return true;
    }

    private static List<string> SplitTags(string? text) =>
        (text ?? "").Split([',', '，', ';', '；'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
        .Select(t => TagPath.Normalize(t) ?? t)
        .Distinct(TagPath.Comparer)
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

/// <summary>One tag in the settings window; <see cref="Parent"/> is its top-level tag, or null.</summary>
public sealed partial class TagEdit : ObservableObject
{
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _color = "#3B82F6";
    [ObservableProperty] private bool _isChecked;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChild))]
    private TagEdit? _parent;

    /// <summary>Path when the window opened; null for a tag added in this session.</summary>
    public string? OriginalPath { get; init; }

    /// <summary>Place among the definitions; new tags come last.</summary>
    public int Index { get; init; } = int.MaxValue;

    /// <summary>Custom place among the tags under <see cref="OrderedUnder"/> (null: the top-level ones).</summary>
    public int? Order { get; init; }
    public TagEdit? OrderedUnder { get; init; }

    /// <summary>Set when this tag was merged into another one.</summary>
    public TagEdit? MergedInto { get; set; }

    public bool IsChild => Parent is not null;

    public string NewPath => TagPath.Combine(Parent?.Name.Trim(), Name.Trim());
}
