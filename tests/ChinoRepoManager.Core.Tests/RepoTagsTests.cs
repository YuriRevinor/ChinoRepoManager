using ChinoRepoManager.Core.Config;
using ChinoRepoManager.Core.Model;

namespace ChinoRepoManager.Core.Tests;

public class RepoTagsTests
{
    private const string App = @"C:\src\app";
    private const string Lib = @"C:\src\app\lib";
    private const string Deep = @"C:\src\app\lib\deep";
    private const string Wt = @"C:\src\app-wt";

    private static readonly RepoEntry[] Tree =
    [
        new() { Path = Deep, Kind = RepoKind.Nested, ParentPath = Lib, RootPath = @"C:\src" },
        new() { Path = Lib, Kind = RepoKind.Nested, ParentPath = App, RootPath = @"C:\src" },
        new() { Path = App, RootPath = @"C:\src" },
        new() { Path = Wt, Kind = RepoKind.Worktree, ParentPath = App, RootPath = @"C:\src" },
    ];

    private static AppConfig Config(params (string Path, string Tag)[] tags)
    {
        var config = new AppConfig();
        foreach (var (path, tag) in tags) config.GetOrAddRepo(path).Tag = tag;
        return config;
    }

    /// <summary>Resolves and cleans up like the main window; the tags of app, lib, deep and the worktree.</summary>
    private static string Shown(AppConfig config, string? rootTag = null)
    {
        var tags = RepoTags.Resolve(config, Tree, _ => rootTag);
        RepoTags.RemoveRepeated(config, Tree, tags);
        return string.Join(" ", new[] { App, Lib, Deep, Wt }.Select(p => (tags[p].Tag ?? "-") + (tags[p].Own ? "*" : "")));
    }

    [Fact]
    public void Own_tag_wins_then_the_parents_then_the_root_default()
    {
        Assert.Equal("- - - -", Shown(Config()));
        Assert.Equal("root root root root", Shown(Config(), "root"));
        Assert.Equal("A* A A A", Shown(Config((App, "A")), "root"));
        Assert.Equal("root B* B root", Shown(Config((Lib, "B")), "root"));
    }

    [Fact]
    public void Children_follow_a_changed_parent_unless_their_tag_differs()
    {
        var config = Config((App, "A"), (Lib, "a"), (Deep, "C"));
        Assert.Equal("A* A C* A", Shown(config));

        config.GetOrAddRepo(App).Tag = "B";
        Assert.Equal("B* B C* B", Shown(config));

        config.GetOrAddRepo(App).Tag = null;
        Assert.Equal("- - C* -", Shown(config));
    }

    [Fact]
    public void A_different_child_shields_what_is_below_it()
    {
        var config = Config((App, "A"), (Lib, "C"), (Deep, "A"));
        Assert.Equal("A* C* A* A", Shown(config)); // compared with lib, not with app
        config.GetOrAddRepo(App).Tag = "B";
        Assert.Equal("B* C* A* B", Shown(config));
    }

    [Fact]
    public void Repeated_tags_are_removed_and_other_settings_stay()
    {
        var config = Config((App, "A"), (Lib, "A"), (Deep, "A"));
        config.GetOrAddRepo(Lib).SkipPushCheck = true;
        Assert.Equal("A* A A A", Shown(config));
        Assert.Null(config.FindRepo(Lib)!.Tag);
        Assert.True(config.FindRepo(Lib)!.SkipPushCheck);
        Assert.True(config.FindRepo(Deep)!.IsEmpty);

        // The same as the root's default is not a repetition: there is no parent.
        var top = Config((App, "root"));
        Assert.Equal("root* root root root", Shown(top, "root"));
    }

    [Fact]
    public void Inherited_tag_survives_the_parent_leaving_the_list()
    {
        var config = Config((App, "A"));
        var before = RepoTags.Resolve(config, Tree, _ => null);
        RepoEntry[] after = [new() { Path = Lib }, new() { Path = Deep, Kind = RepoKind.Nested, ParentPath = Lib }];

        Assert.True(RepoTags.KeepWithoutParent(config, Tree, before, after, _ => null));
        Assert.Equal("A", config.FindRepo(Lib)!.Tag);
        Assert.Null(config.FindRepo(Deep)?.Tag); // still has its parent
        Assert.False(RepoTags.KeepWithoutParent(config, Tree, before, Tree, _ => null));

        // Nothing to store when the scan root gives the same tag.
        Assert.False(RepoTags.KeepWithoutParent(Config((App, "A")), Tree, before, after, _ => "a"));
    }

    [Fact]
    public void A_parent_loop_ends()
    {
        RepoEntry[] loop = [new() { Path = App, ParentPath = Lib }, new() { Path = Lib, ParentPath = App }];
        Assert.Equal(2, RepoTags.Resolve(Config(), loop, _ => null).Count);
    }

    // ------------------------------------------------------------ moving tags

    private static AppConfig Tagged()
    {
        var config = Config((App, "Work"), (Lib, "Work/AI"), (Deep, "Home/Web"));
        config.Tags =
        [
            new TagDefinition { Name = "Work" }, new TagDefinition { Name = "AI", Parent = "Work" },
            new TagDefinition { Name = "Home" }, new TagDefinition { Name = "Web", Parent = "Home" },
            new TagDefinition { Name = "AI", Parent = "Home", Color = "#111111" }, new TagDefinition { Name = "Solo" },
        ];
        config.Roots = [new ScanRoot { Path = @"C:\src", Tag = "Work/AI" }];
        config.Ui.CollapsedTags = ["Work"];
        config.Ui.CollapsedGroups = ["tag:Work/AI", "untagged"];
        return config;
    }

    [Theory]
    [InlineData("Work/AI", null, true)]
    [InlineData("Work/AI", "Home", true)]
    [InlineData("Work/AI", "work", false)]            // already there
    [InlineData("Work", null, false)]                 // already top-level
    [InlineData("Work", "Work", false)]
    [InlineData("Work", "Home/Web", false)]           // no third level
    [InlineData("Solo", "Home", true)]
    [InlineData("Nope", "Home", false)]
    public void CanMove_allows_two_levels_only(string path, string? parent, bool expected)
    {
        Assert.Equal(expected, TagMove.CanMove(Tagged(), path, parent));
        Assert.Equal(expected, TagMove.Plan(Tagged(), path, parent).Count > 0);
    }

    [Fact]
    public void Moving_a_second_level_tag_up_updates_every_reference()
    {
        var config = Tagged();
        TagMove.Apply(config, TagMove.Plan(config, "Work/AI", null));

        Assert.Equal(["Work", "AI", "Home", "Home/Web", "Home/AI", "Solo"], config.Tags.Select(t => t.Path));
        Assert.Equal("AI", config.FindRepo(Lib)!.Tag);
        Assert.Equal("AI", config.Roots[0].Tag);
        Assert.Equal(["tag:AI", "untagged"], config.Ui.CollapsedGroups);
        Assert.Equal("Work", config.FindRepo(App)!.Tag);
    }

    [Fact]
    public void Moving_a_top_level_tag_flattens_it_and_merges_equal_names()
    {
        var config = Tagged();
        var steps = TagMove.Plan(config, "work", "home");
        Assert.Equal([new("Work", "Home/Work", false), new("Work/AI", "Home/AI", true)], steps);
        Assert.Equal(6, config.Tags.Count); // planning changes nothing

        TagMove.Apply(config, steps);
        Assert.Equal(["Home/Work", "Home", "Home/Web", "Home/AI", "Solo"], config.Tags.Select(t => t.Path));
        Assert.Equal("#111111", config.FindTag("Home/AI")!.Color); // the tag already there stays
        Assert.Equal("Home/Work", config.FindRepo(App)!.Tag);
        Assert.Equal("Home/AI", config.FindRepo(Lib)!.Tag);
        Assert.Empty(config.Ui.CollapsedTags);
    }

    [Fact]
    public void A_second_level_tag_named_like_its_parent_merges_with_it()
    {
        var config = Config((App, "X"), (Lib, "X/X"));
        config.Tags = [new() { Name = "X" }, new() { Name = "X", Parent = "X" }, new() { Name = "Y" }];
        TagMove.Apply(config, TagMove.Plan(config, "X", "Y"));
        Assert.Equal(["Y/X", "Y"], config.Tags.Select(t => t.Path));
        Assert.Equal("Y/X", config.FindRepo(App)!.Tag);
        Assert.Equal("Y/X", config.FindRepo(Lib)!.Tag);
    }

    [Theory]
    [InlineData("Home/AI", "home/web", "Home/AI Home/Web Home/Zoo", true)]
    [InlineData("Home/Web", null, "Home/AI Home/Zoo Home/Web", true)]
    [InlineData("Home/Web", "Home/Zoo", "Home/AI Home/Web Home/Zoo", true)]
    [InlineData("Home/Zoo", null, "Home/Web Home/AI Home/Zoo", false)]   // already last
    [InlineData("Home/Web", "Home/AI", "Home/Web Home/AI Home/Zoo", false)]
    [InlineData("Home/Web", "Home/Web", "Home/Web Home/AI Home/Zoo", false)]
    public void Place_orders_second_level_tags(string path, string? before, string expected, bool changed)
    {
        var config = Tagged();
        config.Tags.Add(new TagDefinition { Name = "Zoo", Parent = "Home" });
        Assert.Equal(changed, TagMove.Place(config, [path], before));
        Assert.Equal(expected, string.Join(" ", config.TagTree().Single(t => t.Top.Name == "Home").Children.Select(c => c.Path)));
        Assert.Equal(["Work", "Home", "Solo"], config.TagTree().Select(t => t.Top.Name)); // the others stay
        Assert.Equal("Home/Web", config.FindRepo(Deep)!.Tag);
    }

    [Fact]
    public void Turning_the_custom_order_off_brings_the_default_back_and_keeps_the_custom_one()
    {
        var config = Tagged();
        Assert.True(TagMove.Place(config, ["Home/AI"], "Home/Web"));
        Assert.Equal("Home/AI Home/Web", Children());

        config.CustomTagOrder = false;
        Assert.Equal("Home/Web Home/AI", Children());
        Assert.False(TagMove.Place(config, ["Home/AI"], "Home/Web")); // nothing to arrange then
        TagMove.Apply(config, TagMove.Plan(config, "Solo", "Home"));
        Assert.Equal("Home/Web Home/AI Home/Solo", Children());

        config.CustomTagOrder = true;
        Assert.Equal("Home/AI Home/Web Home/Solo", Children()); // the new one behind the arranged ones

        string Children() => string.Join(" ", config.TagTree().Single(t => t.Top.Name == "Home").Children.Select(c => c.Path));
    }

    [Fact]
    public void Place_orders_top_level_tags_and_leaves_the_default_order_alone()
    {
        var config = Tagged();
        Assert.True(TagMove.Place(config, ["Solo"], "Home"));
        Assert.Equal("Work Solo Home", Tops());
        TagMove.Apply(config, TagMove.Plan(config, "Home/AI", null));
        Assert.True(TagMove.Place(config, ["AI"], "Work"));
        Assert.Equal("AI Work Solo Home", Tops());
        Assert.Equal(["Home/Web"], config.TagTree().Single(t => t.Top.Name == "Home").Children.Select(c => c.Path));

        config.CustomTagOrder = false;
        Assert.Equal(string.Join(" ", config.Tags.Where(t => t.IsTopLevel).Select(t => t.Name)), Tops());
        Assert.False(TagMove.Place(config, ["Solo"], "Work"));
        config.CustomTagOrder = true;
        Assert.Equal("AI Work Solo Home", Tops());

        string Tops() => string.Join(" ", config.TagTree().Select(t => t.Top.Name));
    }

    [Fact]
    public void A_moved_tag_lands_between_its_new_siblings()
    {
        var config = Tagged();
        TagMove.Apply(config, TagMove.Plan(config, "Solo", "Home"));
        Assert.True(TagMove.Place(config, ["Home/Solo"], "Home/AI"));
        Assert.Equal(["Home/Web", "Home/Solo", "Home/AI"], config.TagTree().Single(t => t.Top.Name == "Home").Children.Select(c => c.Path));
    }

    // ------------------------------------------------------------ several tags → one

    [Theory]
    [InlineData("Work,Work/AI", "Work/AI")]
    [InlineData("Work,Home/Web", "Work")]
    [InlineData("Work/AI,Work", "Work/AI")]
    [InlineData("Home,Work/AI,home/Web,Home/X", "home/Web")]
    public void PickOne_prefers_the_first_and_its_second_level(string tags, string expected) =>
        Assert.Equal(expected, TagPath.PickOne(tags.Split(',')));
}
