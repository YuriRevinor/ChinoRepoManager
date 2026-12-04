using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using ChinoRepoManager.ViewModels;

namespace ChinoRepoManager.Converters;

/// <summary>true → Visible; with Invert, false → Visible. Non-bool values: non-null / non-zero / non-empty counts as true.</summary>
public sealed class VisibleIfConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var truthy = value switch
        {
            null => false,
            bool b => b,
            int i => i != 0,
            double d => d != 0,
            string s => s.Length > 0,
            System.Collections.ICollection c => c.Count > 0,
            _ => true,
        };
        return truthy ^ Invert ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class InvertBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;
}

/// <summary>"#RRGGBB" → brush (tag colour swatches in the settings window).</summary>
public sealed class HexToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Palette.Make(value as string ?? "#888888");

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Chooses the container style: group headers are not selectable.</summary>
public sealed class RowStyleSelector : StyleSelector
{
    public Style? RepoStyle { get; set; }
    public Style? HeaderStyle { get; set; }

    public override Style? SelectStyle(object item, DependencyObject container) =>
        item is GroupHeaderRow ? HeaderStyle : RepoStyle;
}
