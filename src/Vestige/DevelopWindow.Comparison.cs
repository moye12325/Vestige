using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Vestige;

public partial class DevelopWindow
{
    private enum ComparisonLayout { Paired, Stacked, Wipe }
    private ComparisonLayout comparisonLayout;
    private double dividerFraction = .5;

    private void ExitWipe()
    {
        if (comparisonLayout == ComparisonLayout.Wipe) SideBySide.IsChecked = false;
    }

    private void OnCompareLayout(object sender, RoutedEventArgs e) => ChooseComparison(comparisonLayout switch
    {
        ComparisonLayout.Paired => ComparisonLayout.Stacked,
        ComparisonLayout.Stacked => ComparisonLayout.Wipe,
        _ => ComparisonLayout.Paired
    });

    private void ChooseComparison(ComparisonLayout layout)
    {
        if (SideBySide.IsChecked == true && comparisonLayout == layout)
        {
            SideBySide.IsChecked = false;
            return;
        }
        comparisonLayout = layout;
        if (SideBySide.IsChecked == true) OnCompare(SideBySide, new RoutedEventArgs());
        else SideBySide.IsChecked = true;
    }

    private void ArrangeComparison(bool enabled)
    {
        CompareLayout.Content = comparisonLayout switch
        {
            ComparisonLayout.Stacked => Ui.Text("上下"),
            ComparisonLayout.Wipe => Ui.Text("分屏"),
            _ => Ui.Text("左右")
        };
        bool paired = enabled && comparisonLayout == ComparisonLayout.Paired;
        bool stacked = enabled && comparisonLayout == ComparisonLayout.Stacked;
        bool wipe = enabled && comparisonLayout == ComparisonLayout.Wipe;
        BeforeColumn.Width = paired ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        BeforeRow.Height = stacked ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        Grid.SetRow(BeforePane, stacked ? 0 : 1);
        Grid.SetColumn(BeforePane, paired ? 0 : 1);
        BeforePane.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        AfterBadge.HorizontalAlignment = wipe ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        DetailLabel.HorizontalAlignment = wipe ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        DividerLayer.Visibility = wipe ? Visibility.Visible : Visibility.Collapsed;
        PositionDivider();
    }

    private void PositionDivider()
    {
        if (DividerLayer == null) return;
        if (DividerLayer.Visibility != Visibility.Visible) { BeforePane.Clip = null; return; }
        double x = dividerFraction * Viewport.ActualWidth;
        BeforePane.Clip = new RectangleGeometry(new Rect(0, 0, x, Viewport.ActualHeight));
        Canvas.SetLeft(CompareDivider, x - CompareDivider.Width / 2);
    }

    private void OnDividerDrag(object sender, DragDeltaEventArgs e)
    {
        if (Viewport.ActualWidth <= 0) return;
        dividerFraction = Math.Clamp(dividerFraction + e.HorizontalChange / Viewport.ActualWidth, .02, .98);
        PositionDivider();
    }

    private void OnDividerReset(object sender, MouseButtonEventArgs e)
    {
        dividerFraction = .5;
        PositionDivider();
        e.Handled = true;
    }
}
