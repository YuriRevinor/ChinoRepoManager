using System.Windows;
using System.Windows.Controls;

namespace ChinoRepoManager.Controls;

/// <summary>
/// Lays cards out in equal-width columns that fill the available width; children marked
/// <see cref="FullRowProperty"/> (group headers) take a whole line of their own.
/// Cards of one line get the height of the tallest one.
/// </summary>
public sealed class CardPanel : Panel
{
    public static readonly DependencyProperty ItemMinWidthProperty = DependencyProperty.Register(
        nameof(ItemMinWidth), typeof(double), typeof(CardPanel),
        new FrameworkPropertyMetadata(250.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty FullRowProperty = DependencyProperty.RegisterAttached(
        "FullRow", typeof(bool), typeof(CardPanel),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    public double ItemMinWidth
    {
        get => (double)GetValue(ItemMinWidthProperty);
        set => SetValue(ItemMinWidthProperty, value);
    }

    public static bool GetFullRow(DependencyObject d) => (bool)d.GetValue(FullRowProperty);
    public static void SetFullRow(DependencyObject d, bool value) => d.SetValue(FullRowProperty, value);

    private (double Width, int Columns, double Cell) Columns(double available)
    {
        var width = double.IsInfinity(available) ? ItemMinWidth * 3 : available;
        var columns = Math.Max(1, (int)(width / Math.Max(1, ItemMinWidth)));
        // Floor, so rounding never pushes the last column past the edge.
        return (width, columns, Math.Floor(width / columns));
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var (width, columns, cell) = Columns(availableSize.Width);
        double y = 0, lineHeight = 0;
        var column = 0;
        foreach (UIElement child in InternalChildren)
        {
            if (GetFullRow(child))
            {
                if (column > 0) { y += lineHeight; column = 0; lineHeight = 0; }
                child.Measure(new Size(width, double.PositiveInfinity));
                y += child.DesiredSize.Height;
                continue;
            }
            child.Measure(new Size(cell, double.PositiveInfinity));
            lineHeight = Math.Max(lineHeight, child.DesiredSize.Height);
            if (++column == columns) { y += lineHeight; column = 0; lineHeight = 0; }
        }
        if (column > 0) y += lineHeight;
        return new Size(width, y);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (width, columns, cell) = Columns(finalSize.Width);
        var line = new List<UIElement>(columns);
        double y = 0;

        void FlushLine()
        {
            if (line.Count == 0) return;
            var height = line.Max(c => c.DesiredSize.Height);
            for (var i = 0; i < line.Count; i++)
                line[i].Arrange(new Rect(i * cell, y, cell, height));
            y += height;
            line.Clear();
        }

        foreach (UIElement child in InternalChildren)
        {
            if (GetFullRow(child))
            {
                FlushLine();
                child.Arrange(new Rect(0, y, width, child.DesiredSize.Height));
                y += child.DesiredSize.Height;
                continue;
            }
            line.Add(child);
            if (line.Count == columns) FlushLine();
        }
        FlushLine();
        return new Size(width, Math.Max(y, finalSize.Height));
    }
}
