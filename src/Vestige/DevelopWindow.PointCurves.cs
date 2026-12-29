using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Vestige.Imaging;

namespace Vestige;

public partial class DevelopWindow
{
    private int selectedKnot;
    private bool movingKnot;
    private Point lastCurvePointer, draggedPoint;
    private const double HitRadius = 14;
    private double PlotSize => CurvePlot.Width;

    internal static Vector CurveMotion(Point previous, Point current, bool fine) =>
        (current - previous) * (fine ? .2 : 1);

    private Vector ReadCurveMotion(Point point)
    {
        var delta = CurveMotion(lastCurvePointer, point, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
        lastCurvePointer = point;
        return delta;
    }
    private DevelopPointCurves Curves => session.Current.Finish.Points ?? DevelopPointCurves.Neutral;
    private DevelopPointCurve ActiveCurve => CurveChannels.SelectedIndex switch
    {
        2 => Curves.Red, 3 => Curves.Green, 4 => Curves.Blue, _ => Curves.Master
    };

    private void OnCurveChannel(object sender, SelectionChangedEventArgs e)
    {
        if (CurveChannels.SelectedIndex < 0) { CurveChannels.SelectedIndex = 0; return; }
        FinishCurveGesture();
        selectedKnot = 0;
        bool parametric = CurveChannels.SelectedIndex == 0;
        KnotMarkers.Children.Clear();
        KnotHover.Visibility = CurveHint.Visibility = Visibility.Collapsed;
        PointPanel.Visibility = parametric ? Visibility.Collapsed : Visibility.Visible;
        ParametricPanel.Visibility = parametric ? Visibility.Visible : Visibility.Collapsed;
        CurvePlot.Cursor = parametric ? Cursors.SizeNS : Cursors.Cross;
        CurvePlot.ToolTip = parametric ? Ui.Text("上下拖动调整对应明暗区域，双击归零") : Ui.Text("单击加点，Shift 慢调，方向键微调。双击、拖出、右键或 Delete 删除。");
        CurveLine.Stroke = CurveChannels.SelectedIndex switch
        {
            2 => Brushes.Salmon, 3 => Brushes.LightGreen, 4 => Brushes.CornflowerBlue, _ => Brushes.WhiteSmoke
        };
        if (!syncing) RefreshColorLabels(ActiveColor);
        if (CurveChannels.IsKeyboardFocusWithin) RevealCurve();
    }

    private void OnCurveExpanded(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) RevealCurve();
    }

    private void RevealCurve()
    {
        if (!IsLoaded || !CurveSection.IsExpanded || CurvePlot.IsMouseCaptured) return;
        CurveSection.UpdateLayout();
        CurvePlot.BringIntoView();
    }

    private void OnRevealCurve(object sender, RequestBringIntoViewEventArgs e)
    {
        // Mouse focus must not move the plot underneath a held pointer.
        if (Mouse.LeftButton == MouseButtonState.Pressed || CurvePlot.IsMouseCaptured)
        {
            e.Handled = true;
            return;
        }
        double viewport = AdjustmentsScroll.ViewportHeight;
        var region = new Rect(CurveSection.RenderSize);
        if (region.Height > viewport)
        {
            // With the filmstrip open, keep the graph and its readout together before the heading and help.
            double top = CurveChannels.TranslatePoint(new Point(), CurveSection).Y;
            var bottomControl = PointPanel.IsVisible ? (FrameworkElement)PointPanel : CurvePlot;
            double bottom = bottomControl.TranslatePoint(new Point(0, bottomControl.ActualHeight), CurveSection).Y;
            if (bottom - top > viewport) top = CurvePlot.TranslatePoint(new Point(), CurveSection).Y;
            if (bottom - top > viewport) return;
            region = new Rect(0, top, CurveSection.ActualWidth, Math.Min(viewport, region.Height - top));
        }
        e.Handled = true;
        CurveSection.BringIntoView(region);
    }

    private Point ToPlot(CurveKnot k) => new(PlotSize * k.X / 255d, PlotSize * (255 - k.Y) / 255d);
    private CurveKnot FromPlot(Point p) => new((byte)Math.Clamp(Math.Round(p.X * 255 / PlotSize), 0, 255),
        (byte)Math.Clamp(Math.Round((PlotSize - p.Y) * 255 / PlotSize), 0, 255));

    private void DrawPointCurve()
    {
        var curve = ActiveCurve;
        var points = new PointCollection(256);
        for (int x = 0; x <= 255; x++) points.Add(new(x * PlotSize / 255d, PlotSize * (1 - curve.Map(x) / 255)));
        CurveLine.Points = points;
        KnotMarkers.Children.Clear();
        selectedKnot = Math.Clamp(selectedKnot, 0, curve.Knots.Count - 1);
        for (int i = 0; i < curve.Knots.Count; i++)
        {
            Point p = ToPlot(curve.Knots[i]);
            var dot = new Ellipse { Width = 6, Height = 6, Stroke = CurveLine.Stroke, StrokeThickness = 1.5,
                Fill = i == selectedKnot ? CurveLine.Stroke : Brushes.Black };
            Canvas.SetLeft(dot, p.X - 3);
            Canvas.SetTop(dot, p.Y - 3);
            KnotMarkers.Children.Add(dot);
        }
        var k = curve.Knots[selectedKnot];
        PointValues.Text = Ui.Format($"输入  {k.X}     输出  {k.Y}");
        if (movingKnot) ShowCurveHint(ToPlot(k), PointValues.Text);
    }

    private void ShowCurveHint(Point p, string label)
    {
        Canvas.SetTop(CurveHint, p.Y < PlotSize / 2 ? PlotSize - 32 : 7);
        CurveReadout.Text = label;
        CurveHint.Visibility = Visibility.Visible;
    }

    private void HoverKnot(Point p)
    {
        int hit = HitKnot(p);
        CurvePlot.Cursor = hit < 0 ? Cursors.Cross : Cursors.Hand;
        KnotHover.Visibility = hit < 0 ? Visibility.Collapsed : Visibility.Visible;
        if (hit < 0) return;
        var at = ToPlot(ActiveCurve.Knots[hit]);
        Canvas.SetLeft(KnotHover, at.X - 8);
        Canvas.SetTop(KnotHover, at.Y - 8);
    }

    private void OnCurveLeave(object sender, MouseEventArgs e)
    {
        KnotHover.Visibility = Visibility.Collapsed;
        if (!movingKnot && CurveChannels.SelectedIndex > 0) CurvePlot.Cursor = Cursors.Cross;
    }

    private void SetCurve(DevelopPointCurve curve)
    {
        var curves = CurveChannels.SelectedIndex switch
        {
            2 => Curves with { Red = curve }, 3 => Curves with { Green = curve },
            4 => Curves with { Blue = curve }, _ => Curves with { Master = curve }
        };
        var finish = session.Current.Finish with { Points = curves == DevelopPointCurves.Neutral ? null : curves };
        session.Set(session.Current with { Finish = finish });
        RequestPreview();
    }

    private int HitKnot(Point p)
    {
        var knots = ActiveCurve.Knots;
        int hit = -1;
        double best = HitRadius * HitRadius;
        for (int i = 0; i < knots.Count; i++)
        {
            double d = (ToPlot(knots[i]) - p).LengthSquared;
            if (d <= best) { best = d; hit = i; }
        }
        return hit;
    }

    private void StartKnot(Point p, int clicks)
    {
        CurvePlot.Focus();
        var knots = ActiveCurve.Knots.ToList();
        var next = FromPlot(p);
        int hit = HitKnot(p);
        if (clicks == 2 && hit >= 0) { RemoveKnot(hit); return; }
        if (hit < 0) hit = knots.FindIndex(k => k.X == next.X);
        if (hit < 0 && knots.Count >= DevelopPointCurve.MaxKnots) { Status.Text = Ui.Text("每条曲线最多 16 个点。"); return; }
        if (!CurvePlot.CaptureMouse()) return;
        movingKnot = true;
        KnotHover.Visibility = Visibility.Collapsed;
        lastCurvePointer = p;
        draggedPoint = ToPlot(hit >= 0 ? knots[hit] : next);
        gestureStart = session.Current;
        session.BeginGesture();
        if (hit >= 0) { selectedKnot = hit; DrawPointCurve(); return; }
        selectedKnot = knots.FindIndex(k => k.X > next.X);
        knots.Insert(selectedKnot, next);
        SetCurve(new(knots));
    }

    private bool DraggedOutside(Point p) => selectedKnot > 0 && selectedKnot < ActiveCurve.Knots.Count - 1 &&
        (p.X < 0 || p.Y < 0 || p.X > PlotSize || p.Y > PlotSize);

    private void DragKnot(Point p)
    {
        // Keep the grab offset and subpixel remainder even when Shift changes mid-drag.
        draggedPoint += ReadCurveMotion(p);
        if (DraggedOutside(p)) { ShowCurveHint(p, Ui.Text("松开删除控制点")); return; }
        MoveKnot(FromPlot(draggedPoint));
        ShowCurveHint(draggedPoint, PointValues.Text);
    }

    private void MoveKnot(CurveKnot next)
    {
        var knots = ActiveCurve.Knots.ToArray();
        int index = selectedKnot;
        byte x = index == 0 || index == knots.Length - 1 ? knots[index].X :
            (byte)Math.Clamp((int)next.X, knots[index - 1].X + 1, knots[index + 1].X - 1);
        if (knots[index] == new CurveKnot(x, next.Y)) return;
        knots[index] = new(x, next.Y);
        SetCurve(new(knots));
    }

    private void RemoveKnot(int index)
    {
        var knots = ActiveCurve.Knots.ToList();
        if (index <= 0 || index >= knots.Count - 1) return;
        if (!movingKnot) FinishGesture();
        KnotHover.Visibility = Visibility.Collapsed;
        knots.RemoveAt(index);
        selectedKnot = index - 1;
        SetCurve(new(knots));
    }

    private void OnRemoveKnot(object sender, MouseButtonEventArgs e)
    {
        if (CurveChannels.SelectedIndex <= 0 || movingKnot) return;
        RemoveKnot(HitKnot(e.GetPosition(CurvePlot)));
        e.Handled = true;
    }

    private void OnKnotKey(object sender, KeyEventArgs e)
    {
        if (CurveChannels.SelectedIndex <= 0 || movingKnot || Keyboard.Modifiers != ModifierKeys.None) return;
        var k = ActiveCurve.Knots[selectedKnot];
        static byte Step(int v) => (byte)Math.Clamp(v, 0, 255);
        KnotHover.Visibility = Visibility.Collapsed;
        switch (e.Key)
        {
            case Key.Delete: RemoveKnot(selectedKnot); break;
            case Key.Left: MoveKnot(k with { X = Step(k.X - 1) }); break;
            case Key.Right: MoveKnot(k with { X = Step(k.X + 1) }); break;
            case Key.Up: MoveKnot(k with { Y = Step(k.Y + 1) }); break;
            case Key.Down: MoveKnot(k with { Y = Step(k.Y - 1) }); break;
            default: return;
        }
        e.Handled = true;
    }

    private void OnResetCurve(object sender, RoutedEventArgs e)
    {
        FinishGesture();
        selectedKnot = 0;
        KnotHover.Visibility = Visibility.Collapsed;
        SetCurve(DevelopPointCurve.Linear);
    }
}
