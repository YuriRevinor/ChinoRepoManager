using System.Windows.Media;
using ChinoRepoManager.Core.Config;

namespace ChinoRepoManager.ViewModels;

public enum ChipKind
{
    Neutral,
    Success,
    Warning,
    Danger,
    Info,
    Accent,
}

/// <summary>A small coloured badge (e.g. "3 modified", "↑2").</summary>
public sealed record Chip(string Text, ChipKind Kind, string? Tip = null);

/// <summary>A tag on a repository; <see cref="Name"/> is the tag's path ("Work" or "Work/AI").</summary>
public sealed record TagChip(string Name, Brush Brush, bool Inherited)
{
    public string Label => TagText.Label(Name);
}

public static class TagText
{
    /// <summary>How a tag path is shown: "Work", or "Work / AI" for a second-level tag.</summary>
    public static string Label(string path) =>
        TagPath.Split(path) is ({ } parent, var name) ? $"{parent} / {name}" : path;
}

/// <summary>The GitHub page of one remote.</summary>
public sealed record RemotePage(string Name, string Url)
{
    /// <summary>
    /// Splits a repository's pages into the ones shown on their own and the rest. Shown on their own: origin,
    /// then the remotes the repository's push settings name (its push remote and the remote of each branch's
    /// push target), by name. The rest, sorted by name, always stay in the list of others, even a single one.
    /// </summary>
    public static (IReadOnlyList<RemotePage> Pinned, IReadOnlyList<RemotePage> Others) Split(
        IReadOnlyDictionary<string, string>? pages, RepoSettings? settings)
    {
        if (pages is null || pages.Count == 0) return ([], []);

        var named = new HashSet<string>(StringComparer.Ordinal);
        if (settings?.PushRemote is { Length: > 0 } pushRemote) named.Add(pushRemote);
        foreach (var target in settings?.BranchTargets.Values ?? Enumerable.Empty<string>())
            if (RemoteOf(target, pages.Keys) is { } remote) named.Add(remote);

        var sorted = pages
            .OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase)
            .Select(p => new RemotePage(p.Key, p.Value))
            .ToList();
        var pinned = sorted.Where(p => p.Name == "origin").Concat(sorted.Where(p => p.Name != "origin" && named.Contains(p.Name))).ToList();
        var others = sorted.Where(p => !pinned.Contains(p)).ToList();
        return (pinned, others);
    }

    /// <summary>The remote of a "remote/branch" push target; the longest matching name wins, as remote names may hold '/'.</summary>
    private static string? RemoteOf(string target, IEnumerable<string> remotes) =>
        remotes.Where(r => target.StartsWith(r + "/", StringComparison.Ordinal)).MaxBy(r => r.Length);
}

/// <summary>An entry of a combo box: a value with its display text.</summary>
public sealed record Option<T>(T Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>How bad a repository looks; the row's colour bar follows the highest one.</summary>
public enum Severity
{
    Unknown,
    Clean,
    RemoteUpdates,
    Unpushed,
    Uncommitted,
    Error,
}

/// <summary>Fixed status colours, readable on both light and dark backgrounds.</summary>
public static class Palette
{
    public static readonly string[] TagColors =
    [
        "#3B82F6", "#22C55E", "#F59E0B", "#EF4444", "#A855F7",
        "#EC4899", "#14B8A6", "#F97316", "#64748B", "#84CC16",
    ];

    public static readonly Brush Danger = Make("#E5484D");
    public static readonly Brush Warning = Make("#F59E0B");
    public static readonly Brush Info = Make("#3B82F6");
    public static readonly Brush Accent = Make("#14B8A6");
    public static readonly Brush Success = Make("#22C55E");
    public static readonly Brush Neutral = Make("#8A8F98");
    public static readonly Brush Transparent = Brushes.Transparent;

    public static Brush For(Severity s) => s switch
    {
        Severity.Error => Danger,
        Severity.Uncommitted => Warning,
        Severity.Unpushed => Info,
        Severity.RemoteUpdates => Accent,
        Severity.Clean => Success,
        _ => Neutral,
    };

    public static Brush Make(string hex)
    {
        try
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }
        catch (FormatException)
        {
            return Neutral;
        }
    }
}
