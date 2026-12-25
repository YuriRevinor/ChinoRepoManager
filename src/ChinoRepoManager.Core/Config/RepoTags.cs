using ChinoRepoManager.Core.Model;

namespace ChinoRepoManager.Core.Config;

/// <summary>The one tag a repository has; <paramref name="Own"/> is false when it comes from its parent or scan root.</summary>
public readonly record struct ResolvedTag(string? Tag, bool Own);

/// <summary>
/// Every repository has at most one tag: its own, else the one of the repository around it, else the default
/// of its scan root. Only tags that differ from the parent's are stored, so children follow their parent.
/// </summary>
public static class RepoTags
{
    /// <param name="rootTag">Default tag of a scan root, by the root's path.</param>
    public static Dictionary<string, ResolvedTag> Resolve(
        AppConfig config, IEnumerable<RepoEntry> entries, Func<string, string?> rootTag)
    {
        var byPath = ByPath(entries);
        var resolved = new Dictionary<string, ResolvedTag>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in byPath.Values) Visit(entry, []);
        return resolved;

        ResolvedTag Visit(RepoEntry entry, HashSet<RepoEntry> open)
        {
            if (resolved.TryGetValue(entry.Path, out var known)) return known;
            ResolvedTag result;
            if (config.FindRepo(entry.Path)?.Tag is { } own)
            {
                result = new ResolvedTag(own, true);
            }
            else
            {
                // "open" guards against a parent loop in a damaged cache.
                var inherited = open.Add(entry) && entry.ParentPath is { } p && byPath.TryGetValue(p, out var parent)
                    ? Visit(parent, open).Tag
                    : null;
                result = new ResolvedTag(inherited ?? rootTag(entry.RootPath), false);
            }
            return resolved[entry.Path] = result;
        }
    }

    /// <summary>
    /// Drops own tags that only repeat the parent's; the tags shown stay the same, but such a repository
    /// follows its parent from now on. Updates <paramref name="resolved"/>; true when the configuration changed.
    /// </summary>
    public static bool RemoveRepeated(
        AppConfig config, IEnumerable<RepoEntry> entries, Dictionary<string, ResolvedTag> resolved)
    {
        var changed = false;
        foreach (var entry in entries)
        {
            if (entry.ParentPath is not { } p || PathUtil.Same(p, entry.Path)) continue;
            if (!resolved.TryGetValue(entry.Path, out var tag) || !tag.Own) continue;
            if (!resolved.TryGetValue(p, out var parent) || !TagPath.Comparer.Equals(tag.Tag, parent.Tag)) continue;
            config.FindRepo(entry.Path)!.Tag = null;
            resolved[entry.Path] = parent with { Own = false };
            changed = true;
        }
        return changed;
    }

    /// <summary>
    /// Repositories that inherited their parent's tag and whose parent is no longer listed get that tag as
    /// their own. True when the configuration changed.
    /// </summary>
    public static bool KeepWithoutParent(
        AppConfig config, IEnumerable<RepoEntry> before, IReadOnlyDictionary<string, ResolvedTag> tagsBefore,
        IEnumerable<RepoEntry> after, Func<string, string?> rootTag)
    {
        var old = ByPath(before);
        var now = ByPath(after);
        var changed = false;
        foreach (var entry in now.Values)
        {
            if (!old.TryGetValue(entry.Path, out var was) || was.ParentPath is not { } p || now.ContainsKey(p)) continue;
            if (!tagsBefore.TryGetValue(entry.Path, out var tag) || tag.Own || tag.Tag is null) continue;
            if (TagPath.Comparer.Equals(rootTag(entry.RootPath), tag.Tag)) continue; // has it anyway
            if (!tagsBefore.TryGetValue(p, out var parent) || !TagPath.Comparer.Equals(parent.Tag, tag.Tag)) continue;
            config.GetOrAddRepo(entry.Path).Tag = tag.Tag;
            changed = true;
        }
        return changed;
    }

    private static Dictionary<string, RepoEntry> ByPath(IEnumerable<RepoEntry> entries)
    {
        var byPath = new Dictionary<string, RepoEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in entries) byPath.TryAdd(e.Path, e);
        return byPath;
    }
}
