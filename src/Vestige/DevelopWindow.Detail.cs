using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige;

public partial class DevelopWindow
{
    private double detailZoom;
    private Point detailCenter = new(.5, .5);
    private Point? panStart;
    private CancellationTokenSource? detailRequest;
    private readonly SemaphoreSlim detailWorker = new(1);

    private bool CanInspect => !pickingBalance && !loadingPhoto && !closed && edited != null && drawing == DrawingTool.None
        && CropMode.IsChecked != true && Compare.IsChecked != true
        && ShowMask.IsChecked != true && ShowClipping.IsChecked != true;

    private void UpdateDetailControls()
    {
        ActualZoom.IsEnabled = DoubleZoom.IsEnabled = NavigatorMap.IsEnabled = CanInspect && render == null;
        FitZoom.IsEnabled = detailZoom > 0;
    }

    private void FitDetail()
    {
        if (detailZoom == 0) return;
        detailZoom = 0;
        UpdateDetailControls();
        InvalidateDetail();
        detailCenter = new(.5, .5);
        panStart = null;
        if (Viewport.IsMouseCaptured) Viewport.ReleaseMouseCapture();
        if (NavigatorMap.IsMouseCaptured) NavigatorMap.ReleaseMouseCapture();
        Viewport.Cursor = null;
        DetailCanvas.Visibility = NavigatorRect.Visibility = DetailLabel.Visibility = Visibility.Collapsed;
        Preview.Visibility = Visibility.Visible;
    }

    private void InvalidateDetail()
    {
        detailRequest?.Cancel();
        detailRequest = null;
        BeforeDetail.Source = DetailImage.Source = null;
        BeforeFastDetail.Visibility = FastDetail.Visibility = Visibility.Visible;
        if (detailZoom > 0) DetailLabel.Text = Ui.Text("正在加载原尺寸细节…");
    }

    // Keep the quick proof and its histogram independent. Only this optional inspection
    // layer runs the export renderer on the full frame, after slider movement settles.
    private async void RefreshDetail()
    {
        if (detailZoom == 0 || !CanInspect) return;
        PositionDetail();
        if (detailRequest != null || DetailImage.Source != null) return;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        detailRequest = request;
        var token = request.Token;
        var photo = file;
        var decoder = raw;
        var digest = sourceDigest;
        var settings = session.Current;
        var expected = settings.Crop.PixelBounds(sourceWidth, sourceHeight);
        try
        {
            await Task.Delay(180, token);
            await detailWorker.WaitAsync(token);
            (BitmapSource Before, BitmapSource After) result;
            try
            {
                result = await Task.Run(async () =>
                {
                    BitmapSource full;
                    if (decoder != null)
                        full = (await decoder.DecodeAsync(bitsPerChannel: 16, token: token)).Image;
                    else
                    {
                        using var stream = File.OpenRead(photo.FullPath);
                        full = FramePhoto.Load(photo, stream, expectedDigest: digest).Image;
                    }
                    token.ThrowIfCancellationRequested();
                    // Both panes use the same oriented decode and integer crop. Retain the pair
                    // only during inspection so switching views cannot introduce a stale frame.
                    var before = DevelopRenderer.Render(full, new() { Crop = settings.Crop }, token);
                    var after = settings == new DevelopSettings { Crop = settings.Crop } ? before :
                        DevelopRenderer.Render(full, settings, token);
                    return (before, after);
                }, token);
            }
            finally { detailWorker.Release(); }
            if (token.IsCancellationRequested) return;
            if (result.After.PixelWidth != expected.Width || result.After.PixelHeight != expected.Height ||
                result.Before.PixelWidth != expected.Width || result.Before.PixelHeight != expected.Height)
                throw new InvalidDataException(Ui.Text("解码尺寸与预览不一致。"));
            BeforeDetail.Source = result.Before;
            DetailImage.Source = result.After;
            BeforeFastDetail.Visibility = FastDetail.Visibility = Visibility.Hidden;
            PositionDetail();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (token.IsCancellationRequested) return;
            FitDetail();
            Status.Text = Ui.Format($"无法载入原尺寸细节，已恢复适屏。{UserError.Format(ex)}");
        }
        finally { if (detailRequest == request) detailRequest = null; }
    }

    private Size DetailSize(double zoom)
    {
        var crop = session.Current.Crop.PixelBounds(sourceWidth, sourceHeight);
        var dpi = VisualTreeHelper.GetDpi(Viewport);
        return PreviewViewerMath.ImageDipSize(crop.Width, crop.Height, dpi.DpiScaleX, dpi.DpiScaleY, zoom);
    }

    private Rect FitBounds(FrameworkElement element) => edited == null ? Rect.Empty :
        DevelopCropSelection.ImageBounds(new Rect(element.RenderSize), new(edited.Image.Width, edited.Image.Height));

    private void OnMapSize(object sender, SizeChangedEventArgs e) => PositionDetail();

    private void PositionDetail()
    {
        if (detailZoom <= 0) return;
        var size = DetailSize(detailZoom);
        var view = Viewport.RenderSize;
        var center = new Point(view.Width / 2, view.Height / 2);
        var offset = PreviewViewerMath.OffsetForAnchor(detailCenter, center, size, view);
        detailCenter = PreviewViewerMath.ImagePointAtViewport(center, offset, size, view);
        var dpi = VisualTreeHelper.GetDpi(Viewport);
        foreach (var image in new[] { FastDetail, DetailImage, BeforeFastDetail, BeforeDetail })
        {
            image.Width = size.Width;
            image.Height = size.Height;
            Canvas.SetLeft(image, Math.Round((Math.Max(0, view.Width - size.Width) / 2 - offset.X) * dpi.DpiScaleX) / dpi.DpiScaleX);
            Canvas.SetTop(image, Math.Round((Math.Max(0, view.Height - size.Height) / 2 - offset.Y) * dpi.DpiScaleY) / dpi.DpiScaleY);
        }
        var sampling = detailZoom >= 1 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality;
        RenderOptions.SetBitmapScalingMode(DetailImage, sampling);
        RenderOptions.SetBitmapScalingMode(BeforeDetail, sampling);
        DetailLabel.Text = DetailImage.Source == null ? Ui.Text("正在加载原尺寸细节…") : Ui.Format($"{detailZoom:P0}  ·  拖动平移  ·  Z 适屏");
        var map = FitBounds(NavigatorMap);
        if (map.IsEmpty) return;
        Canvas.SetLeft(NavigatorRect, map.Left + offset.X / size.Width * map.Width);
        Canvas.SetTop(NavigatorRect, map.Top + offset.Y / size.Height * map.Height);
        NavigatorRect.Width = Math.Min(1, view.Width / size.Width) * map.Width;
        NavigatorRect.Height = Math.Min(1, view.Height / size.Height) * map.Height;
    }

    private void OnDetailZoom(object sender, RoutedEventArgs e) =>
        SetDetailZoom(sender == FitZoom ? 0 : sender == ActualZoom ? 1 : 2);

    private void SetDetailZoom(double zoom, Point? focus = null)
    {
        if (zoom == 0) { FitDetail(); return; }
        if (!CanInspect || render != null) return;
        detailZoom = zoom;
        UpdateDetailControls();
        detailCenter = focus ?? detailCenter;
        Viewport.Cursor = Cursors.Hand;
        Preview.Visibility = Visibility.Hidden;
        DetailCanvas.Visibility = NavigatorRect.Visibility = DetailLabel.Visibility = Visibility.Visible;
        RefreshDetail();
    }

    private void LocateDetail(Point p)
    {
        var map = FitBounds(NavigatorMap);
        if (map.IsEmpty) return;
        SetDetailZoom(detailZoom == 0 ? 1 : detailZoom, new((p.X - map.Left) / map.Width, (p.Y - map.Top) / map.Height));
    }

    private void OnMapDown(object sender, MouseButtonEventArgs e)
    {
        var point = e.GetPosition(NavigatorMap);
        if (!CanInspect || render != null || !FitBounds(NavigatorMap).Contains(point)) return;
        NavigatorMap.CaptureMouse();
        LocateDetail(point);
        e.Handled = true;
    }

    private void OnMapDrag(object sender, MouseEventArgs e)
    {
        if (NavigatorMap.IsMouseCaptured) LocateDetail(e.GetPosition(NavigatorMap));
    }

    private void OnMapUp(object sender, MouseButtonEventArgs e) => NavigatorMap.ReleaseMouseCapture();

    private void OnBeforeDown(object sender, MouseButtonEventArgs e) => HandleDetailPress(e, BeforePane);

    private bool HandleDetailPress(MouseButtonEventArgs e, FrameworkElement? pane = null)
    {
        if (!CanInspect) return false;
        pane ??= Viewport;
        var point = e.GetPosition(pane);
        if (e.ClickCount == 2)
        {
            var fit = FitBounds(pane);
            if (detailZoom > 0) FitDetail();
            else if (fit.Contains(point)) SetDetailZoom(1, new((point.X - fit.Left) / fit.Width, (point.Y - fit.Top) / fit.Height));
        }
        else if (detailZoom > 0 && Viewport.CaptureMouse()) panStart = e.GetPosition(Viewport);
        else return false;
        e.Handled = true;
        return true;
    }

    private bool PanDetail(MouseEventArgs e)
    {
        if (panStart is not Point start) return false;
        var point = e.GetPosition(Viewport);
        var size = DetailSize(detailZoom);
        detailCenter += new Vector((start.X - point.X) / size.Width, (start.Y - point.Y) / size.Height);
        panStart = point;
        PositionDetail();
        e.Handled = true;
        return true;
    }

    private void OnDetailWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control || !CanInspect || render != null) return;
        e.Handled = true;
        var view = Viewport.RenderSize;
        var native = DetailSize(1);
        double fit = Math.Min(view.Width / native.Width, view.Height / native.Height);
        double current = detailZoom > 0 ? detailZoom : fit;
        double next = Math.Min(8, PreviewViewerMath.ZoomByWheel(current, e.Delta));
        if (next <= fit) { FitDetail(); return; }
        var cursor = e.GetPosition((FrameworkElement)sender);
        var delta = cursor - new Point(view.Width / 2, view.Height / 2);
        var old = DetailSize(current);
        var target = DetailSize(next);
        SetDetailZoom(next, new(
            Math.Clamp(detailCenter.X + delta.X / old.Width, 0, 1) - delta.X / target.Width,
            Math.Clamp(detailCenter.Y + delta.Y / old.Height, 0, 1) - delta.Y / target.Height));
    }
}
