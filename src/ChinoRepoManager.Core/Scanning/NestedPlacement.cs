using ChinoRepoManager.Core.Config;
using ChinoRepoManager.Core.Model;

namespace ChinoRepoManager.Core.Scanning;

/// <summary>Decides whether a repository found inside another one is listed under it or on its own.</summary>
public static class NestedPlacement
{
    /// <summary>
    /// Submodules and worktrees always follow their parent; a nested repository does so unless it has a tag
    /// of its own that differs from the parent's.
    /// </summary>
    public static bool FollowsParent(RepoKind kind, ResolvedTag tag, string? parentTag) =>
        kind != RepoKind.Nested || !tag.Own || TagPath.Comparer.Equals(tag.Tag, parentTag);
}
