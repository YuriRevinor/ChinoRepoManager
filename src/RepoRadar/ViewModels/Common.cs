using System.Windows.Media;

namespace RepoRadar.ViewModels;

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

public sealed record TagChip(string Name, Brush Brush, bool Inherited);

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
