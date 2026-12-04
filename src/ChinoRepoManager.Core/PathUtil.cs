namespace ChinoRepoManager.Core;

public static class PathUtil
{
    /// <summary>Full path with backslashes and no trailing separator (except a drive root).</summary>
    public static string Normalize(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        var full = Path.GetFullPath(path.Trim().Trim('"'));
        var root = Path.GetPathRoot(full) ?? "";
        if (full.Length > root.Length) full = full.TrimEnd('\\', '/');
        if (full.Length >= 2 && full[1] == ':') full = char.ToUpperInvariant(full[0]) + full[1..];
        return full;
    }

    public static bool Same(string a, string b) =>
        string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>True when <paramref name="child"/> is <paramref name="parent"/> or below it.</summary>
    public static bool IsUnder(string child, string parent)
    {
        if (child.Length < parent.Length) return false;
        if (!child.StartsWith(parent, StringComparison.OrdinalIgnoreCase)) return false;
        return child.Length == parent.Length || child[parent.Length] == '\\' || parent.EndsWith('\\');
    }

    /// <summary>Relative path with forward slashes, as git writes it in .gitmodules.</summary>
    public static string RelativeGit(string from, string to) =>
        Path.GetRelativePath(from, to).Replace('\\', '/');

    public static string Name(string path)
    {
        var name = Path.GetFileName(path);
        return string.IsNullOrEmpty(name) ? path : name;
    }
}
