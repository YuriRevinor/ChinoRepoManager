namespace ChinoRepoManager.Core.Config;

/// <summary>
/// Tags have two levels. A top-level tag is named by itself ("Work"), a second-level tag by its parent and
/// its own name ("Work/AI"); repositories and scan roots refer to tags by these paths. Comparisons ignore case.
/// </summary>
public static class TagPath
{
    public const char Separator = '/';

    public static readonly StringComparer Comparer = StringComparer.OrdinalIgnoreCase;

    public static string Combine(string? parent, string name) =>
        string.IsNullOrEmpty(parent) ? name : parent + Separator + name;

    /// <summary>Parent (null for a top-level tag) and own name of a path; blanks around the separator are dropped.</summary>
    public static (string? Parent, string Name) Split(string path)
    {
        var i = path.IndexOf(Separator);
        return i < 0 ? (null, path.Trim()) : (path[..i].Trim(), path[(i + 1)..].Trim());
    }

    /// <summary>The top-level tag of a path: its parent, or the tag itself.</summary>
    public static string Top(string path) => Split(path) is var (parent, name) ? parent ?? name : path;

    /// <summary>Trims the parts of a path; null when it is empty or has more than two levels.</summary>
    public static string? Normalize(string? path)
    {
        if (path is null) return null;
        var (parent, name) = Split(path);
        if (name.Length == 0 || name.Contains(Separator) || parent is { Length: 0 }) return null;
        return Combine(parent, name);
    }

    /// <summary>A name a tag may have on its own: not empty and without the separator.</summary>
    public static bool IsValidName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && !name.Contains(Separator);

    /// <summary>The path itself, or a second-level tag below it.</summary>
    public static bool IsAtOrUnder(string path, string ancestor) =>
        Comparer.Equals(path, ancestor) ||
        (path.Length > ancestor.Length + 1 && path[ancestor.Length] == Separator &&
         path.StartsWith(ancestor, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The tag to keep of several: the first one, or when that is a top-level tag, the first of its own
    /// second-level tags in the list. Null for an empty list.
    /// </summary>
    public static string? PickOne(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return null;
        var first = paths[0];
        return paths.FirstOrDefault(p => !Comparer.Equals(p, first) && IsAtOrUnder(p, first)) ?? first;
    }

    /// <summary>
    /// Follows renamed tags (old path → new path). A path renamed itself takes its new path; otherwise a
    /// second-level path whose parent was renamed moves along with it.
    /// </summary>
    public static string Rename(string path, IReadOnlyDictionary<string, string> renames)
    {
        if (renames.TryGetValue(path, out var renamed)) return renamed;
        var (parent, name) = Split(path);
        return parent is not null && renames.TryGetValue(parent, out var newParent) ? Combine(newParent, name) : path;
    }
}
