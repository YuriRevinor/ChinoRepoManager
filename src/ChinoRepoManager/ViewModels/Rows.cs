using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ChinoRepoManager.ViewModels;

/// <summary>An entry of the main list: a group header or a repository.</summary>
public abstract class ListRow;

/// <summary>A repository line. The same <see cref="RepoItem"/> may appear in several groups.</summary>
public sealed class RepoRow(RepoItem item) : ListRow
{
    public RepoItem Item { get; } = item;
}

public sealed class GroupHeaderRow(TagGroup group, int count, int issues) : ListRow
{
    public TagGroup Group { get; } = group;
    public int Count { get; } = count;
    public int Issues { get; } = issues;
    public bool HasIssues => Issues > 0;
}

/// <summary>A tag group of the main list (or the "untagged" group when <see cref="TagName"/> is null).</summary>
public sealed partial class TagGroup(string key, string? tagName, string title, Brush brush) : ObservableObject
{
    public string Key { get; } = key;
    public string? TagName { get; } = tagName;
    public string Title { get; } = title;
    public Brush Brush { get; } = brush;

    [ObservableProperty]
    private bool _isExpanded = true;
}

/// <summary>Side bar entries. The status filters and the tag filters are two lists, combined with AND.</summary>
public enum NavKind
{
    // status
    All,
    Issues,
    UpstreamUpdates,

    // tags
    AllTags,
    Tag,
    Untagged,
}

/// <summary>An entry of the left side bar.</summary>
public sealed partial class NavEntry(NavKind kind, string? tagName = null) : ObservableObject
{
    public NavKind Kind { get; } = kind;
    public string? TagName { get; } = tagName;
    public string Key => Kind == NavKind.Tag ? "tag:" + TagName : Kind.ToString();
    public bool IsTag => Kind == NavKind.Tag;
    public bool IsTagFilter => Kind is NavKind.AllTags or NavKind.Tag or NavKind.Untagged;

    [ObservableProperty]
    private string _title = "";

    [ObservableProperty]
    private Brush? _brush;

    [ObservableProperty]
    private int _count;

    [ObservableProperty]
    private int _issues;

    public bool HasIssues => Issues > 0;

    partial void OnIssuesChanged(int value) => OnPropertyChanged(nameof(HasIssues));
}
