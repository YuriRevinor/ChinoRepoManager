using ChinoRepoManager.Core.Config;

namespace ChinoRepoManager.Core.Tests;

public class TagTests
{
    [Theory]
    [InlineData("Work", null, "Work")]
    [InlineData("Work/AI", "Work", "AI")]
    [InlineData(" Work / AI ", "Work", "AI")]
    public void Split_gives_parent_and_name(string path, string? parent, string name)
    {
        Assert.Equal((parent, name), TagPath.Split(path));
        Assert.Equal(parent ?? name, TagPath.Top(path));
    }

    [Theory]
    [InlineData(" Work / AI ", "Work/AI")]
    [InlineData("Work", "Work")]
    [InlineData("a/b/c", null)]
    [InlineData("/AI", null)]
    [InlineData("Work/", null)]
    [InlineData("  ", null)]
    public void Normalize_accepts_one_or_two_levels(string path, string? expected) =>
        Assert.Equal(expected, TagPath.Normalize(path));

    [Theory]
    [InlineData("Work", "Work", true)]
    [InlineData("work/ai", "Work", true)]
    [InlineData("Work/AI", "Work/AI", true)]
    [InlineData("Workshop", "Work", false)]
    [InlineData("Work", "Work/AI", false)]
    [InlineData("Home/AI", "Work", false)]
    public void IsAtOrUnder_matches_the_tag_and_its_children(string path, string ancestor, bool expected) =>
        Assert.Equal(expected, TagPath.IsAtOrUnder(path, ancestor));

    [Fact]
    public void Rename_follows_the_tag_and_a_renamed_parent()
    {
        var renames = new Dictionary<string, string>(TagPath.Comparer)
        {
            ["Work"] = "Job",
            ["Work/AI"] = "Job/ML",
            ["Home"] = "Work/Home",
        };
        Assert.Equal("Job", TagPath.Rename("work", renames));
        Assert.Equal("Job/ML", TagPath.Rename("Work/AI", renames));
        Assert.Equal("Job/Web", TagPath.Rename("Work/Web", renames)); // child not listed: moves with its parent
        Assert.Equal("Work/Home", TagPath.Rename("Home", renames));
        Assert.Equal("Other", TagPath.Rename("Other", renames));
    }

    [Fact]
    public void Normalize_repairs_tag_definitions_without_losing_them()
    {
        var cfg = new AppConfig
        {
            Tags =
            [
                new TagDefinition { Name = "Work" },
                new TagDefinition { Name = "AI", Parent = "work" },     // parent spelt differently
                new TagDefinition { Name = "Deep", Parent = "AI" },     // parent is itself a child
                new TagDefinition { Name = "Lost", Parent = "Nowhere" },
                new TagDefinition { Name = "a/b" },                     // separator in a name
                new TagDefinition { Name = "ai", Parent = "Work" },     // duplicate path
                new TagDefinition { Name = "AI", Parent = "Home" },     // parent listed later: still fine
                new TagDefinition { Name = "Home" },
            ],
        };
        cfg.Normalize();

        Assert.Equal(
            ["Work", "Work/AI", "Deep", "Lost", "a-b", "Home/AI", "Home"],
            cfg.Tags.Select(t => t.Path).ToArray());
    }

    [Fact]
    public void Normalize_keeps_old_flat_tags_and_trims_references()
    {
        var cfg = new AppConfig
        {
            Tags = [new TagDefinition { Name = "Work" }, new TagDefinition { Name = "Home" }],
            Roots = [new ScanRoot { Path = @"C:\src", Tags = [" Work / AI ", "Home", "home"] }],
        };
        cfg.Repos[@"C:\src\x"] = new RepoSettings { Tags = ["Work", "a/b/c"] };
        cfg.Normalize();

        Assert.All(cfg.Tags, t => Assert.True(t.IsTopLevel));
        Assert.Equal(["Work/AI"], cfg.Roots[0].Tags); // only one tag is kept
        Assert.Equal(["Work"], cfg.FindRepo(@"C:\src\x")!.Tags);
        Assert.Equal(2, cfg.ReducedTagLists);
    }

    [Fact]
    public void TagTree_lists_children_under_their_parent()
    {
        var cfg = new AppConfig
        {
            Tags =
            [
                new TagDefinition { Name = "AI", Parent = "Work" },
                new TagDefinition { Name = "Work" },
                new TagDefinition { Name = "Home" },
                new TagDefinition { Name = "Web", Parent = "Work" },
            ],
        };
        var tree = cfg.TagTree().Select(n => (n.Top.Name, string.Join(",", n.Children.Select(c => c.Name)))).ToArray();
        Assert.Equal([("Work", "AI,Web"), ("Home", "")], tree);
    }
}
