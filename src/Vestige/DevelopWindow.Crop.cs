using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Vestige.Imaging;

namespace Vestige;

public partial class DevelopWindow
{
    private Point? cropStart;
    private double? CropAspect => CropRatio.SelectedIndex switch
    {
        1 => 1, 2 => 3d / 2, 3 => 2d / 3, 4 => 4d / 5, 5 => 5d / 4,
        6 => 16d / 9, 7 => 9d / 16, _ => null
    };

    private string Dimensions(DevelopCrop crop)
    {
        var bounds = crop.PixelBounds(sourceWidth, sourceHeight);
        return $"{bounds.Width} × {bounds.Height}";
    }

    private void ChangeCrop(DevelopCrop crop)
    {
        if (!CropTools.IsEnabled) return;
        ExitCrop();
        ApplyRecipe(session.Current with { Crop = crop });
    }

    private void OnRotate(object sender, RoutedEventArgs e) => ChangeCrop(session.Current.Crop.RotateClockwise());
    private void OnClearCrop(object sender, RoutedEventArgs e) => ChangeCrop(new(session.Current.Crop.QuarterTurns));
    private void OnCenterCrop(object sender, RoutedEventArgs e)
    {
        if (CropAspect is double ratio)
            ChangeCrop(session.Current.Crop.FitAspect(sourceWidth, sourceHeight, ratio));
    }

    private void OnCropRatio(object sender, SelectionChangedEventArgs e)
    {
        if (CenterCrop != null) CenterCrop.IsEnabled = CropAspect.HasValue;
    }

    private void OnCropMode(object sender, RoutedEventArgs e)
    {
        bool active = CropMode.IsChecked == true;
        if (active) { StopPicking(); ExitWipe(); FitDetail(); EndDrawing(); ShowMask.IsChecked = false; UpdateClipping(); }
        UpdateDetailControls();
        Viewport.Cursor = active ? Cursors.Cross : null;
        if (!active) ClearSelection();
        Status.Text = active ? Ui.Text("在照片上拖动框选，松开应用，Esc 取消。") : Ui.Format($"另存尺寸 {Dimensions(session.Current.Crop)}。");
    }

    private void ClearSelection()
    {
        cropStart = null;
        CropOverlay.Visibility = Visibility.Collapsed;
        if (Viewport.IsMouseCaptured) Viewport.ReleaseMouseCapture();
        UpdateButtons();
    }

    private void ExitCrop()
    {
        if (CropMode.IsChecked == true) CropMode.IsChecked = false;
    }

    private void OnViewportSize(object sender, SizeChangedEventArgs e)
    {
        if (cropStart != null) ExitCrop();
        if (drawingView != null) EndDrawing();
        MaskGuide.Visibility = Visibility.Collapsed;
        PositionDivider();
        PositionDetail();
        if (original != null) UpdateOverlay();
    }

    private void OnPhotoLostCapture(object sender, MouseEventArgs e)
    {
        panStart = null;
        if (cropStart != null) ExitCrop();
        if (drawingView != null) EndDrawing();
    }

    private void OnPhotoDown(object sender, MouseButtonEventArgs e)
    {
        Viewport.Focus();
        if (pickingBalance) { SampleBalance(e.GetPosition(Viewport)); e.Handled = true; return; }
        if (HandleDetailPress(e)) return;
        if (drawing != DrawingTool.None) { StartMask(e.GetPosition(Viewport)); e.Handled = true; return; }
        if (CropMode.IsChecked != true || !CropTools.IsEnabled || edited == null) return;
        var point = e.GetPosition(Viewport);
        if (!DevelopCropSelection.ImageBounds(new Rect(Viewport.RenderSize), new Size(edited.Image.Width, edited.Image.Height)).Contains(point)) return;
        FinishGesture();
        Viewport.CaptureMouse();
        cropStart = point;
        UpdateButtons();
        e.Handled = true;
    }

    private DevelopCropSelection? SelectionAt(Point end) => cropStart is Point start && edited != null
        ? DevelopCropSelection.TryCreate(session.Current.Crop, new Rect(Viewport.RenderSize),
            new Size(edited.Image.Width, edited.Image.Height), start, end, CropAspect) : null;

    private void OnPhotoMove(object sender, MouseEventArgs e)
    {
        if (PanDetail(e)) return;
        if (drawingView != null) { MoveMask(e.GetPosition(Viewport)); return; }
        if (drawing is DrawingTool.Brush or DrawingTool.Append) { HoverBrush(e.GetPosition(Viewport)); return; }
        if (cropStart == null) return;
        if (SelectionAt(e.GetPosition(Viewport)) is not { } selection)
        {
            CropOverlay.Visibility = Visibility.Collapsed;
            Status.Text = Ui.Text("拖动以框选区域，Esc 取消。");
            return;
        }
        var rect = selection.ViewBounds;
        Canvas.SetLeft(SelectionBox, rect.Left);
        Canvas.SetTop(SelectionBox, rect.Top);
        SelectionBox.Width = rect.Width;
        SelectionBox.Height = rect.Height;
        CropShade.Data = new CombinedGeometry(GeometryCombineMode.Exclude,
            new RectangleGeometry(new Rect(Viewport.RenderSize)), new RectangleGeometry(rect));
        CropOverlay.Visibility = Visibility.Visible;
        Status.Text = Ui.Format($"裁切后 {Dimensions(selection.Crop)}，松开应用，Esc 取消。");
    }

    private void OnPhotoUp(object sender, MouseButtonEventArgs e)
    {
        if (panStart != null) { Viewport.ReleaseMouseCapture(); e.Handled = true; return; }
        if (drawingView != null) { CommitMask(e.GetPosition(Viewport)); e.Handled = true; return; }
        if (cropStart == null) return;
        var selection = SelectionAt(e.GetPosition(Viewport));
        ClearSelection();
        if (selection != null) ChangeCrop(selection.Crop);
        else Status.Text = Ui.Text("选区过小，请重新拖动。");
        e.Handled = true;
    }
}
