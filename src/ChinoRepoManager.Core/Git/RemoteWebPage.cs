using System.Text.RegularExpressions;

namespace ChinoRepoManager.Core.Git;

/// <summary>Turns a remote url into the web page of the repository it points at.</summary>
public static partial class RemoteWebPage
{
    [GeneratedRegex(@"^[A-Za-z0-9._-]+$")]
    private static partial Regex Segment();

    // scp-like syntax: [user@]host:path
    [GeneratedRegex(@"^(?:[^@/\s]+@)?(?<host>[^:/\s]+):(?<path>[^\s]+)$")]
    private static partial Regex ScpLike();

    /// <summary>
    /// The repository's web page, or null when the url is not understood. GitHub urls of any form
    /// (http(s), ssh, git, scp-like) become https://github.com/owner/repo; http(s) urls on any other host
    /// become the same url without credentials, query, fragment, trailing '/' and ".git".
    /// </summary>
    public static string? FromUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        url = url.Trim();

        Uri? uri = null;
        string host, path;
        if (url.Contains("://", StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri) ||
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

        if (host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
            host.Equals("www.github.com", StringComparison.OrdinalIgnoreCase))
            return GitHubPage(path);

        return uri is { Scheme: "https" or "http" } ? HttpPage(uri) : null;
    }

    /// <summary>https://github.com/owner/repo when the path is exactly owner/repo[.git].</summary>
    private static string? GitHubPage(string path)
    {
        var parts = path.Trim('/').Split('/');
        if (parts.Length != 2) return null;
        var owner = parts[0];
        var repo = TrimGitSuffix(parts[1]);
        if (owner.Length == 0 || repo.Length == 0 || !Segment().IsMatch(owner) || !Segment().IsMatch(repo))
            return null;
        return $"https://github.com/{owner}/{repo}";
    }

    /// <summary>
    /// The generic rule for other hosts: most hosting sites serve the repository page at the clone url
    /// without ".git". Scheme, host, a non-default port and the (escaped) path are kept; nothing else.
    /// </summary>
    private static string? HttpPage(Uri uri)
    {
        if (uri.Host.Length == 0) return null;
        var path = uri.AbsolutePath.TrimEnd('/');
        var cut = path.LastIndexOf('/');
        path = path[..(cut + 1)] + TrimGitSuffix(path[(cut + 1)..]);
        path = path.TrimEnd('/');
        if (path.Trim('/').Length == 0) return null;

        var port = uri.IsDefaultPort ? "" : $":{uri.Port}";
        return $"{uri.Scheme}://{uri.Host.ToLowerInvariant()}{port}{path}";
    }

    private static string TrimGitSuffix(string segment) =>
        segment.EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? segment[..^4] : segment;
}
