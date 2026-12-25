using ChinoRepoManager.Core.Config;
using ChinoRepoManager.Core.Model;

namespace ChinoRepoManager.Core.Scanning;

/// <summary>Decides whether a repository found inside another one is listed under it or on its own.</summary>
public static class NestedPlacement
{
    /// <summary>
    /// Submodules and worktrees always follow their parent. A nested repository does so while it has no tags
    /// of its own, or when its tags (own and inherited) are exactly the parent's.
    /// </summary>
    /// <param name="hasOwnTags">The repository itself was given tags, besides those of its scan root.</param>
    /// <param name="tags">Own and inherited tags of the repository.</param>
    /// <param name="parentTags">Own and inherited tags of the repository around it.</param>
    public static bool FollowsParent(
        RepoKind kind, bool hasOwnTags, IEnumerable<string> tags, IEnumerable<string> parentTags) =>
        kind != RepoKind.Nested || !hasOwnTags ||
        new HashSet<string>(tags, TagPath.Comparer).SetEquals(parentTags);
}
