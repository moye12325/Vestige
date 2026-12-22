using System.Windows;
using System.Windows.Controls;

namespace Vestige;

internal sealed class PhotoTileGrid : Panel
{
    public static readonly DependencyProperty RowsProperty = DependencyProperty.Register(
        nameof(Rows), typeof(int), typeof(PhotoTileGrid),
        new FrameworkPropertyMetadata(2, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange),
        value => value is int rows and > 0 and <= 12);

    public static readonly DependencyProperty ColumnsProperty = DependencyProperty.Register(
        nameof(Columns), typeof(int), typeof(PhotoTileGrid),
        new FrameworkPropertyMetadata(3, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange),
        value => value is int columns and > 0 and <= 12);

    public int Rows
    {
        get => (int)GetValue(RowsProperty);
        set => SetValue(RowsProperty, value);
    }

    public int Columns
    {
        get => (int)GetValue(ColumnsProperty);
        set => SetValue(ColumnsProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        Size cellSize = CellSize(availableSize);
        foreach (UIElement child in InternalChildren)
            child.Measure(cellSize);
        return availableSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        int capacity = Rows * Columns;
        int visibleCount = Math.Min(InternalChildren.Count, capacity);
        if (visibleCount == 0) return finalSize;

        Size cell = CellSize(finalSize);
        int activeRows = (visibleCount + Columns - 1) / Columns;
        double top = Math.Max(0, (finalSize.Height - activeRows * cell.Height) / 2);
        for (int row = 0; row < activeRows; row++)
        {
            int rowCount = Math.Min(Columns, visibleCount - row * Columns);
            double left = Math.Max(0, (finalSize.Width - rowCount * cell.Width) / 2);
            for (int column = 0; column < rowCount; column++)
            {
                int index = row * Columns + column;
                InternalChildren[index].Arrange(new Rect(left + column * cell.Width,
                    top + row * cell.Height, cell.Width, cell.Height));
            }
        }

        return finalSize;
    }

    private Size CellSize(Size size) => new(
        double.IsFinite(size.Width) ? size.Width / Columns : 0,
        double.IsFinite(size.Height) ? size.Height / Rows : 0);
}
