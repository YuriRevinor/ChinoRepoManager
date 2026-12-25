using ChinoRepoManager.Core.Config;
using ChinoRepoManager.Core.Model;
using ChinoRepoManager.Core.Scanning;

namespace ChinoRepoManager.Core.Tests;

public class NestedPlacementTests
{
    [Theory]
    [InlineData("work", "WORK", true)]
    [InlineData("work", "home", false)]
    [InlineData("work", null, false)]
    [InlineData("work/AI", "work", false)]            // a second-level tag is not its top-level tag
    public void Nested_repository_with_its_own_tag_follows_only_the_same_tag(string tag, string? parentTag, bool expected) =>
        Assert.Equal(expected, NestedPlacement.FollowsParent(RepoKind.Nested, new ResolvedTag(tag, true), parentTag));

    [Fact]
    public void Nested_repository_without_its_own_tag_follows_its_parent() =>
        Assert.True(NestedPlacement.FollowsParent(RepoKind.Nested, new ResolvedTag("work", false), "home"));

    [Theory]
    [InlineData(RepoKind.Submodule)]
    [InlineData(RepoKind.Worktree)]
    public void Submodules_and_worktrees_always_follow(RepoKind kind) =>
        Assert.True(NestedPlacement.FollowsParent(kind, new ResolvedTag("work", true), "home"));
}
