using ChinoRepoManager.Core.Model;

namespace ChinoRepoManager.Core.Git;

/// <summary>Parses <c>git status --porcelain=v2 --branch -z --show-stash</c>.</summary>
public static class StatusParser
{
    public const int MaxListedChanges = 300;

    public static void Parse(string output, RepoStatus status)
    {
        var tokens = output.Split('\0');
        for (var i = 0; i < tokens.Length; i++)
        {
            var t = tokens[i];
            if (t.Length == 0) continue;
            switch (t[0])
            {
                case '#':
                    ParseHeader(t, status);
                    break;
                case '1':
                    // 1 XY sub mH mI mW hH hI path
                    Ordinary(t, fields: 8, status);
                    break;
                case '2':
                    // 2 XY sub mH mI mW hH hI Xscore path \0 origPath
                    Ordinary(t, fields: 9, status);
                    i++; // skip the original path token
                    break;
                case 'u':
                    // u XY sub m1 m2 m3 mW h1 h2 h3 path
                    status.Conflicts++;
                    Add(status, "UU", Field(t, 10));
                    break;
                case '?':
                    status.Untracked++;
                    Add(status, "??", t.Length > 2 ? t[2..] : "");
                    break;
                // '!' ignored entries are never requested.
            }
        }
    }

    private static void ParseHeader(string t, RepoStatus s)
    {
        // "# branch.oid <commit> | (initial)"
        if (t.StartsWith("# branch.oid ", StringComparison.Ordinal))
        {
            var v = t[13..];
            s.Unborn = v == "(initial)";
            s.HeadOid = s.Unborn ? null : v;
        }
        else if (t.StartsWith("# branch.head ", StringComparison.Ordinal))
        {
            var v = t[14..];
            s.Detached = v == "(detached)";
            s.Branch = s.Detached ? null : v;
        }
        else if (t.StartsWith("# stash ", StringComparison.Ordinal) &&
                 int.TryParse(t.AsSpan(8), out var n))
        {
            s.Stashes = n;
        }
    }

    private static void Ordinary(string t, int fields, RepoStatus s)
    {
        if (t.Length < 4) return;
        var x = t[2];
        var y = t[3];
        if (x != '.') s.Staged++;
        if (y != '.') s.Modified++;
        Add(s, $"{(x == '.' ? ' ' : x)}{(y == '.' ? ' ' : y)}", Field(t, fields));
    }

    /// <summary>Everything after the n-th space (paths may contain spaces).</summary>
    private static string Field(string t, int n)
    {
        var idx = -1;
        for (var k = 0; k < n; k++)
        {
            idx = t.IndexOf(' ', idx + 1);
            if (idx < 0) return "";
        }
        return t[(idx + 1)..];
    }

    private static void Add(RepoStatus s, string code, string path)
    {
        s.TotalChanges++;
        if (s.Changes.Count < MaxListedChanges) s.Changes.Add(new FileChange(code, path));
    }
}
