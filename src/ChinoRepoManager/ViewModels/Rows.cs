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

/// <summary>
/// A tag group of the main list (or the "untagged" group when <see cref="TagName"/> is null). A second-level
/// tag is a sub group inside its top-level tag's group.
/// </summary>
public sealed partial class TagGroup(string key, string? tagName, string title, Brush brush, bool isSub) : ObservableObject
{
    public string Key { get; } = key;
    public string? TagName { get; } = tagName;
    public string Title { get; } = title;
    public Brush Brush { get; } = brush;
    public bool IsSub { get; } = isSub;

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

    /// <summary>0 for a top-level tag (and every other entry), 1 for a second-level tag.</summary>
    public int Level { get; init; }

    /// <summary>A top-level tag with second-level tags below it, which it can fold away.</summary>
    public bool HasChildren { get; init; }

    public bool IsExpanded { get; init; } = true;

    [ObservableProperty]
    private string _title = "";

    [ObservableProperty]
    private Brush? _brush;

    [ObservableProperty]
    private int _count;

    [ObservableProperty]
    private int _issues;

    /// <summary>Something dragged would be dropped here.</summary>
    [ObservableProperty]
    private bool _isDropTarget;

    /// <summary>This tag is being dragged, alone or with its top-level tag.</summary>
    [ObservableProperty]
    private bool _isDragged;

    public bool HasIssues => Issues > 0;

    partial void OnIssuesChanged(int value) => OnPropertyChanged(nameof(HasIssues));
}
