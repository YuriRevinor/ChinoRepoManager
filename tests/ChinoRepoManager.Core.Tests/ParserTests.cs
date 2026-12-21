using ChinoRepoManager.Core.Model;
using ChinoRepoManager.Core.Git;
using ChinoRepoManager.Core.Scanning;

namespace ChinoRepoManager.Core.Tests;

public class ParserTests
{
    [Fact]
    public void StatusParser_counts_every_kind_of_change()
    {
        var output = string.Join('\0',
            "# branch.oid 1234567890abcdef1234567890abcdef12345678",
            "# branch.head main",
            "# branch.upstream origin/main",
            "# branch.ab +1 -0",
            "# stash 2",
            "1 M. N... 100644 100644 100644 aaa bbb staged.txt",
            "1 .M N... 100644 100644 100644 aaa bbb dir/with space.txt",
            "1 MM N... 100644 100644 100644 aaa bbb both.txt",
            "2 R. N... 100644 100644 100644 aaa bbb R100 new name.txt",
            "old name.txt",
            "u UU N... 100644 100644 100644 100644 aaa bbb ccc conflict.txt",
            "? untracked.txt",
            "? other/untracked2.txt",
            "");
        var s = new RepoStatus();
        StatusParser.Parse(output, s);

        Assert.Equal("main", s.Branch);
        Assert.False(s.Detached);
        Assert.Equal(2, s.Stashes);
        Assert.Equal(3, s.Staged);    // M., MM, R.
        Assert.Equal(2, s.Modified);  // .M, MM
        Assert.Equal(1, s.Conflicts);
        Assert.Equal(2, s.Untracked);
        Assert.Equal(7, s.TotalChanges);
        Assert.Contains(s.Changes, c => c.Path == "dir/with space.txt" && c.Code == " M");
        Assert.Contains(s.Changes, c => c.Path == "new name.txt" && c.Code == "R ");
        Assert.DoesNotContain(s.Changes, c => c.Path == "old name.txt");
    }

    [Fact]
    public void StatusParser_detached_and_unborn()
    {
        var s = new RepoStatus();
        StatusParser.Parse("# branch.oid (initial)\0# branch.head (detached)\0", s);
        Assert.True(s.Detached);
        Assert.True(s.Unborn);
        Assert.Null(s.Branch);
        Assert.Null(s.HeadOid);
    }

    [Theory]
    [InlineData(@"D:\Sample\app\node_modules", true)]
    [InlineData(@"D:\Sample\app\Node_Modules", true)]
    [InlineData(@"D:\Sample\app\src", false)]
    [InlineData(@"E:\Data\old", true)]
    [InlineData(@"E:\Data\old2", false)]
    [InlineData(@"E:\x\build\out", true)]
    [InlineData(@"E:\x\cache.tmp", true)]
    [InlineData(@"E:\Archive\a", true)]
    public void GlobSet_matches_names_and_paths(string path, bool excluded)
    {
        var g = new GlobSet(["node_modules", @"E:\Data\old", "build/out", "*.tmp", "E:/Archive/*", "# comment"]);
        Assert.Equal(excluded, g.IsExcluded(path));
    }

    [Fact]
    public void GlobSet_double_star()
    {
        var g = new GlobSet(["**/third_party/**", "E:/a/**/gen"]);
        Assert.True(g.IsExcluded(@"C:\p\third_party"));
        Assert.True(g.IsExcluded(@"E:\a\gen"));
        Assert.True(g.IsExcluded(@"E:\a\b\c\gen"));
        Assert.False(g.IsExcluded(@"E:\b\gen"));
    }

    [Theory]
    [InlineData("origin/main", "origin", "main")]
    [InlineData("origin/feature/x", "origin", "feature/x")]
    [InlineData("my/fork/main", "my/fork", "main")]
    [InlineData("refs/remotes/origin/dev", "origin", "dev")]
    public void SplitRemoteBranch_prefers_known_remotes(string value, string remote, string branch)
    {
        var r = RepoInspector.SplitRemoteBranch(value, ["origin", "my/fork", "my"]);
        Assert.Equal((remote, branch), r);
    }

    [Fact]
    public void Worktree_list_parsing()
    {
        const string output = "worktree D:/Sample/app\nHEAD abc\nbranch refs/heads/main\n\n" +
                              "worktree D:/Sample/app-feature\nHEAD def\nbranch refs/heads/feature\n\n" +
                              "worktree D:/Sample/bare.git\nbare\n\n";
        var list = RepoDiscovery.ParseWorktreeList(output);
        Assert.Equal(3, list.Count);
        Assert.Equal(@"D:\Sample\app-feature", list[1].Path);
        Assert.True(list[2].Bare);
    }

    [Fact]
    public void LsRemote_and_config_parsing()
    {
        var heads = RepoInspector.ParseLsRemote("aaa\trefs/heads/main\nbbb\trefs/heads/feat/x\nccc\trefs/tags/v1\n");
        Assert.Equal("aaa", heads["main"]);
        Assert.Equal("bbb", heads["feat/x"]);
        Assert.False(heads.ContainsKey("v1"));

        var cfg = RepoInspector.ParseConfigZ("remote.origin.url\nhttps://x\0branch.Feat.pushremote\nfork\0").ToList();
        Assert.Equal(("branch.Feat.pushremote", "fork"), cfg[1]);
    }

    [Theory]
    [InlineData("https://github.com/owner/repo.git", "https://github.com/owner/repo")]
    [InlineData("https://github.com/owner/repo", "https://github.com/owner/repo")]
    [InlineData("https://github.com/owner/repo/", "https://github.com/owner/repo")]
    [InlineData("https://user:ghp_secret@github.com/owner/repo.git", "https://github.com/owner/repo")]
    [InlineData("http://GitHub.com/Owner/My.Repo", "https://github.com/Owner/My.Repo")]
    [InlineData("https://www.github.com/owner/repo", "https://github.com/owner/repo")]
    [InlineData("git@github.com:owner/repo.git", "https://github.com/owner/repo")]
    [InlineData("github.com:owner/repo", "https://github.com/owner/repo")]
    [InlineData("ssh://git@github.com/owner/repo.git", "https://github.com/owner/repo")]
    [InlineData("ssh://git@github.com:22/owner/re_po-1", "https://github.com/owner/re_po-1")]
    [InlineData("git://github.com/owner/repo.git", "https://github.com/owner/repo")]
    [InlineData("  https://github.com/owner/repo.git  ", "https://github.com/owner/repo")]
    [InlineData("git@gitlab.com:owner/repo.git", null)]
    [InlineData("ssh://git@gitlab.com/owner/repo.git", null)]
    [InlineData("git://example.org/repo.git", null)]
    [InlineData("https://github.com/owner", null)]
    [InlineData("https://github.com/owner/repo/tree/main", null)]
    [InlineData("https://github.com/owner/.git", null)]
    [InlineData(@"E:\repos\bare.git", null)]
    [InlineData("../other", null)]
    [InlineData("file:///E:/repos/bare.git", null)]
    [InlineData("", null)]
    // any other host: the generic rule for http(s) urls
    [InlineData("https://gitlab.com/owner/repo.git", "https://gitlab.com/owner/repo")]
    [InlineData("https://gitlab.com/group/sub/repo.git/", "https://gitlab.com/group/sub/repo")]
    [InlineData("https://oauth2:glpat-secret@gitlab.example.com/a/b.git?x=1#frag", "https://gitlab.example.com/a/b")]
    [InlineData("http://Git.Example.COM:3000/team/Repo.GIT", "http://git.example.com:3000/team/Repo")]
    [InlineData("https://git.example.com:443/team/repo", "https://git.example.com/team/repo")]
    [InlineData("https://bitbucket.org/owner/repo", "https://bitbucket.org/owner/repo")]
    [InlineData("https://org@dev.azure.com/org/proj/_git/repo", "https://dev.azure.com/org/proj/_git/repo")]
    [InlineData("https://github.com.evil.example/owner/repo", "https://github.com.evil.example/owner/repo")]
    [InlineData("https://git.example.com/my%20repo.git", "https://git.example.com/my%20repo")]
    [InlineData("https://git.example.com/", null)]
    [InlineData("https://git.example.com/.git", null)]
    [InlineData("ftp://git.example.com/repo.git", null)]
    public void Remote_url_becomes_the_repository_page(string url, string? expected) =>
        Assert.Equal(expected, RemoteWebPage.FromUrl(url));
}
