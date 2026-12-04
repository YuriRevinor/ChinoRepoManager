using System.Text;
using System.Text.RegularExpressions;

namespace ChinoRepoManager.Core.Scanning;

/// <summary>
/// Exclude rules. A pattern without a slash matches a folder name anywhere
/// (<c>node_modules</c>, <c>*.cache</c>); a pattern with a slash matches the full path
/// (<c>D:/Sample/old</c>, <c>**/build/out</c>, <c>E:/Backup/**</c>). Case-insensitive;
/// <c>*</c> stays within one folder, <c>**</c> crosses folders. Lines starting with # are comments.
/// </summary>
public sealed class GlobSet
{
    private readonly List<Regex> _names = [];
    private readonly List<Regex> _paths = [];

    public GlobSet(IEnumerable<string> patterns)
    {
        foreach (var raw in patterns)
        {
            var p = raw.Trim().Replace('\\', '/');
            if (p.Length == 0 || p.StartsWith('#')) continue;
            p = p.TrimEnd('/');
            if (p.EndsWith("/**", StringComparison.Ordinal)) p = p[..^3]; // folder itself excludes its subtree
            if (p.Length == 0) continue;

            if (p.Contains('/'))
            {
                p = p.TrimStart('/');
                var anchored = p.StartsWith("**/", StringComparison.Ordinal) || (p.Length >= 2 && p[1] == ':');
                _paths.Add(ToRegex(anchored ? p : "**/" + p));
            }
            else
            {
                _names.Add(ToRegex(p));
            }
        }
    }

    public bool IsEmpty => _names.Count == 0 && _paths.Count == 0;

    public bool IsExcluded(string fullPath)
    {
        if (IsEmpty) return false;
        var name = Path.GetFileName(fullPath);
        foreach (var r in _names)
            if (r.IsMatch(name)) return true;
        if (_paths.Count == 0) return false;
        var norm = fullPath.Replace('\\', '/');
        foreach (var r in _paths)
            if (r.IsMatch(norm)) return true;
        return false;
    }

    private static Regex ToRegex(string glob)
    {
        var sb = new StringBuilder("^");
        for (var i = 0; i < glob.Length; i++)
        {
            var c = glob[i];
            if (c == '*')
            {
                if (i + 1 < glob.Length && glob[i + 1] == '*')
                {
                    i++;
                    if (i + 1 < glob.Length && glob[i + 1] == '/')
                    {
                        i++;
                        sb.Append("(?:.*/)?");
                    }
                    else
                    {
                        sb.Append(".*");
                    }
                }
                else
                {
                    sb.Append("[^/]*");
                }
            }
            else if (c == '?')
            {
                sb.Append("[^/]");
            }
            else
            {
                sb.Append(Regex.Escape(c.ToString()));
            }
        }
        sb.Append('$');
        return new Regex(sb.ToString(), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    }
}
