using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Vestige.Imaging;

namespace Vestige;

public partial class DevelopWindow
{
    private enum DrawingTool { None, Linear, Radial, Brush, Append }
    private DrawingTool drawing;
    private DevelopMaskView? drawingView;
    private readonly List<Point> draft = [];
    private const double InitialBrushRadius = .04;
    private double Radius => drawing == DrawingTool.Append && SelectedLayer?.Mask is DevelopBrushMask brush
        ? brush.Radius : InitialBrushRadius;
    private string DrawingHint => drawing switch
    {
        DrawingTool.Linear => Ui.Text("拖出渐变，起点透明，终点完全生效。Esc 取消。"),
        DrawingTool.Radial => Ui.Text("沿对角拖出椭圆。Esc 取消。"),
        DrawingTool.Brush => Ui.Text("单击或拖动画笔。每次落笔可单独撤销。"),
        DrawingTool.Append => Ui.Text("继续涂抹，Esc 结束。调整光线或色彩查看效果。"),
        _ => ""
    };

    private void OnDrawTool(object sender, RoutedEventArgs e)
    {
        if (original == null || edited == null || Compare.IsChecked == true || render != null) return;
        StopPicking();
        ExitWipe();
        FitDetail();
        FinishGesture();
        ExitCrop();
        EndDrawing();
        if (sender == ContinueBrush)
        {
            if (SelectedLayer?.Mask is not DevelopBrushMask) return;
            drawing = DrawingTool.Append;
        }
        else
        {
            if (Layers.Count >= DevelopLayers.MaxCount) return;
            drawing = sender == AddLinear ? DrawingTool.Linear : sender == AddRadial ? DrawingTool.Radial : DrawingTool.Brush;
        }
        ShowMask.IsChecked = drawing == DrawingTool.Append;
        Viewport.Cursor = Cursors.Cross;
        CropTools.Visibility = Visibility.Hidden;
        FinishMask.Visibility = Visibility.Visible;
        Status.Text = DrawingHint;
        UpdateButtons();
    }

    private void ClearDraft()
    {
        drawingView = null;
        draft.Clear();
        BrushStroke.Points.Clear();
        MaskGuide.Visibility = Visibility.Collapsed;
        MaskGuide.Clip = null;
        GuideShape.Data = GuideShadow.Data = null;
        if (Viewport.IsMouseCaptured) Viewport.ReleaseMouseCapture();
    }

    private void EndDrawing()
    {
        if (drawing == DrawingTool.None) return;
        drawing = DrawingTool.None;
        Viewport.Cursor = null;
        ClearDraft();
        CropTools.Visibility = Visibility.Visible;
        FinishMask.Visibility = Visibility.Collapsed;
        UpdateButtons();
    }

    private void OnFinishMask(object sender, RoutedEventArgs e)
    {
        EndDrawing();
        ShowMask.IsChecked = false;
        Status.Text = Ui.Format($"另存尺寸 {Dimensions(session.Current.Crop)}。");
    }

    private void StartMask(Point point)
    {
        if (MaskView() is not { } view || !view.Image.Contains(point) || drawingView != null) return;
        if (drawing is DrawingTool.Append or DrawingTool.Brush && Layers.PointCount >= DevelopLayers.MaxPoints)
        {
            Status.Text = Ui.Text("画笔点数已达上限，请移除部分笔触。");
            return;
        }
        FinishGesture();
        if (!Viewport.CaptureMouse()) return;
        drawingView = view;
        draft.Add(point);
        if (drawing is DrawingTool.Brush or DrawingTool.Append) BrushStroke.Points.Add(point);
        MaskGuide.Clip = new RectangleGeometry(view.Image);
        MoveMask(point);
        UpdateButtons();
    }

    private void MoveMask(Point point)
    {
        if (drawingView is not { } view) return;
        var rect = view.Image;
        point = new(Math.Clamp(point.X, rect.Left, rect.Right), Math.Clamp(point.Y, rect.Top, rect.Bottom));
        Point start = draft[0];
        bool brush = drawing is DrawingTool.Brush or DrawingTool.Append;
        if (brush)
        {
            if ((draft[^1] - point).Length >= 1 && draft.Count < DevelopLayers.MaxPoints - Layers.PointCount)
            {
                draft.Add(point);
                BrushStroke.Points.Add(point);
            }
            ShowNib(view, draft[^1]);
            return;
        }
        var geometry = new GeometryGroup();
        if (drawing == DrawingTool.Linear)
        {
            geometry.Children.Add(new LineGeometry(start, point));
            geometry.Children.Add(new EllipseGeometry(start, 3, 3));
            geometry.Children.Add(new EllipseGeometry(point, 6, 6));
        }
        else geometry.Children.Add(new EllipseGeometry(new Rect(start, point)));
        geometry.Freeze();
        GuideShape.Data = GuideShadow.Data = geometry;
        MaskGuide.Visibility = Visibility.Visible;
    }

    private void ShowNib(DevelopMaskView view, Point point)
    {
        double radius = view.BrushRadius(Radius);
        BrushStroke.StrokeThickness = radius * 2;
        GuideShape.Data = GuideShadow.Data = new EllipseGeometry(point, radius, radius);
        MaskGuide.Visibility = Visibility.Visible;
    }

    private void HoverBrush(Point point)
    {
        if (MaskView() is not { } view || !view.Image.Contains(point))
        {
            MaskGuide.Visibility = Visibility.Collapsed;
            return;
        }
        MaskGuide.Clip = new RectangleGeometry(view.Image);
        ShowNib(view, point);
    }

    private void OnPhotoLeave(object sender, MouseEventArgs e)
    {
        if (drawingView == null) MaskGuide.Visibility = Visibility.Collapsed;
    }

    private void CommitMask(Point end)
    {
        if (drawingView is not { } view) return;
        // The button-up position can be resynchronized by WPF on capture. Only actual
        // mouse moves extend a brush path, so a click always remains a single dab.
        var first = view.ToSource(draft[0]);
        var last = view.ToSource(end);
        var rect = new Rect(first, last);
        var points = draft.Select(view.ToSource).ToArray();
        var distance = end - draft[0];
        ClearDraft();
        DevelopMask? mask = drawing switch
        {
            DrawingTool.Linear when distance.Length >= 4 && first != last => new DevelopLinearMask(first, last),
            DrawingTool.Radial when Math.Abs(distance.X) >= 4 && Math.Abs(distance.Y) >= 4 && rect.Width > 0 && rect.Height > 0
                => new DevelopRadialMask(first + (last - first) * .5, rect.Width * .5, rect.Height * .5),
            DrawingTool.Brush => new DevelopBrushMask(points, Radius),
            DrawingTool.Append when SelectedLayer?.Mask is DevelopBrushMask m => DevelopBrushMask.FromStrokes(
                m.Strokes.Select(path => path.AsEnumerable()).Append(points), m.Radius, m.Feather),
            _ => null
        };
        if (mask == null) { Status.Text = Ui.Text("选区过小，请重新拖动。"); return; }
        if (drawing == DrawingTool.Append) ReplaceLayer(SelectedLayer! with { Mask = mask });
        else
        {
            var next = Layers.Add(new(mask, new()));
            session.Set(session.Current with { Layers = next });
            selectedLayer = next.Count - 1;
        }
        if (mask is DevelopBrushMask) drawing = DrawingTool.Append;
        else EndDrawing();
        SyncControls();
        ShowMask.IsChecked = true;
    }
}
