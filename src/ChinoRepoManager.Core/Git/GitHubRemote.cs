using System.Text.RegularExpressions;

namespace ChinoRepoManager.Core.Git;

/// <summary>Turns a GitHub remote url into the repository's web page.</summary>
public static partial class GitHubRemote
{
    [GeneratedRegex(@"^[A-Za-z0-9._-]+$")]
    private static partial Regex Segment();

    // scp-like syntax: [user@]github.com:owner/repo[.git]
    [GeneratedRegex(@"^(?:[^@/\s]+@)?(?<host>[^:/\s]+):(?<path>[^\s]+)$")]
    private static partial Regex ScpLike();

    /// <summary>
    /// https://github.com/owner/repo for http(s), ssh, git and scp-like GitHub urls; null for anything else.
    /// Credentials in the url are dropped.
    /// </summary>
    public static string? ToWebUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        url = url.Trim();

        string host, path;
        if (url.Contains("://", StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                uri.Scheme is not ("https" or "http" or "ssh" or "git" or "git+ssh" or "ssh+git"))
                return null;
            host = uri.Host;
            path = uri.AbsolutePath;
        }
        else if (ScpLike().Match(url) is { Success: true } m)
        {
            host = m.Groups["host"].Value;
            path = m.Groups["path"].Value;
        }
        else
        {
            return null;
        }

        if (!host.Equals("github.com", StringComparison.OrdinalIgnoreCase) &&
            !host.Equals("www.github.com", StringComparison.OrdinalIgnoreCase))
            return null;

        var parts = path.Trim('/').Split('/');
        if (parts.Length != 2) return null;
        var owner = parts[0];
        var repo = parts[1].EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? parts[1][..^4] : parts[1];
        if (owner.Length == 0 || repo.Length == 0 || !Segment().IsMatch(owner) || !Segment().IsMatch(repo))
            return null;
        return $"https://github.com/{owner}/{repo}";
    }
}
