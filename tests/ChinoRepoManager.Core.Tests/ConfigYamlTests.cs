using ChinoRepoManager.Core.Config;
using YamlDotNet.Core;

namespace ChinoRepoManager.Core.Tests;

/// <summary>Checks the YAML text of the configuration without touching the file system.</summary>
public class ConfigYamlTests
{
    [Theory]
    [InlineData("null")]
    [InlineData("~")]
    [InlineData("true")]
    [InlineData("123")]
    [InlineData("1e3")]
    [InlineData("")]
    [InlineData("\tlead")]
    [InlineData("trail\t")]
    [InlineData("- item")]
    [InlineData("a: b")]
    [InlineData("#comment")]
    [InlineData("工作/AI")]
    [InlineData("multi\nline")]
    public void Special_strings_survive_a_roundtrip(string value)
    {
        var config = new AppConfig { Excludes = [value], Language = value };

        var loaded = ConfigStore.Deserialize(ConfigStore.Serialize(config))!;

        Assert.Equal(value, Assert.Single(loaded.Excludes));
        Assert.Equal(value, loaded.Language);
    }

    [Fact]
    public void File_written_by_an_older_version_is_read()
    {
        // Layout and quoting as written by YamlDotNet 16.3.0 (release 1.0.0).
        var config = ConfigStore.Deserialize("""
            # ChinoRepoManager configuration.
            version: 1
            language: en-US
            gitPath: ''
            doubleClickAction: GitExtensions
            pushScope: CurrentBranch
            roots:
            - path: D:\Sample
              enabled: true
              recursive: true
              maxDepth: 6
              tags:
              - work/AI
            excludes:
            - $RECYCLE.BIN
            - 123
            - 'a: b'
            tags:
            - name: work
              color: '#3B82F6'
            repos:
              D:\Sample\app:
                tags: []
                pushScope: AllBranches
                branchTargets:
                  main: origin/main
                skipPushCheck: true
            ui:
              width: 1440
              left: .nan
            unknownSetting: 1
            """)!;

        Assert.Equal("en-US", config.Language);
        Assert.Equal("", config.GitPath);
        Assert.Equal(RepoOpenAction.GitExtensions, config.DoubleClickAction);
        Assert.Equal(PushScope.CurrentBranch, config.PushScope);
        var root = Assert.Single(config.Roots);
        Assert.Equal(@"D:\Sample", root.Path);
        Assert.Equal("work/AI", Assert.Single(root.Tags));
        Assert.Equal(new[] { "$RECYCLE.BIN", "123", "a: b" }, config.Excludes);
        Assert.Equal("#3B82F6", Assert.Single(config.Tags).Color);
        var repo = config.Repos[@"D:\Sample\app"];
        Assert.Equal(PushScope.AllBranches, repo.PushScope);
        Assert.Equal("origin/main", repo.BranchTargets["main"]);
        Assert.True(repo.SkipPushCheck);
        Assert.True(double.IsNaN(config.Ui.Left));
    }

    [Theory]
    [InlineData("? &a [*a]\n: 1\n")]
    [InlineData("repos:\n  ? &a [*a]\n  : {}\n")]
    public void Self_referencing_key_is_a_catchable_error(string yaml) =>
        Assert.ThrowsAny<YamlException>(() => ConfigStore.Deserialize(yaml));
}
