using ChinoRepoManager.Core.Model;
using ChinoRepoManager.Core.Scanning;

namespace ChinoRepoManager.Core.Tests;

public class NestedPlacementTests
{
    [Theory]
    [InlineData("work", "work", true)]
    [InlineData("work,AI", "ai,WORK", true)]          // order and case do not matter
    [InlineData("work", "home", false)]
    [InlineData("work", "", false)]                   // the parent has no tags
    [InlineData("work,home", "work", false)]          // a shared tag is not enough
    [InlineData("work", "work,home", false)]
    [InlineData("work/AI", "work", false)]            // a second-level tag is not its top-level tag
    public void Nested_repository_with_own_tags_follows_only_equal_tags(string tags, string parentTags, bool expected) =>
        Assert.Equal(expected, NestedPlacement.FollowsParent(RepoKind.Nested, true, Split(tags), Split(parentTags)));

    [Theory]
    [InlineData("", "work")]
    [InlineData("root", "root,work")]                 // inherited from the scan root only
    public void Nested_repository_without_own_tags_follows_its_parent(string tags, string parentTags) =>
        Assert.True(NestedPlacement.FollowsParent(RepoKind.Nested, false, Split(tags), Split(parentTags)));

    [Theory]
    [InlineData(RepoKind.Submodule)]
    [InlineData(RepoKind.Worktree)]
    public void Submodules_and_worktrees_always_follow(RepoKind kind) =>
        Assert.True(NestedPlacement.FollowsParent(kind, true, ["work"], ["home"]));

    private static string[] Split(string tags) => tags.Split(',', StringSplitOptions.RemoveEmptyEntries);
}
