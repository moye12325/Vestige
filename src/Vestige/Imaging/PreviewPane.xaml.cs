using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Vestige.Library;

namespace Vestige.Imaging;

public partial class PreviewPane : UserControl
{
    private readonly DispatcherTimer resizeTimer = new(DispatcherPriority.Background)
    {
        Interval = TimeSpan.FromMilliseconds(160)
    };
    private PreviewSession? session;
    private PhotoFile? file;
    private CancellationTokenSource? request;
    private int sourceWidth, sourceHeight;
    private Point? panStart;
    private Vector panOffset;
    private int wheelRemainder;
    private double? zoom; // null follows fit as the viewport changes, 1 maps physical pixels.
    private static readonly Point Middle = new(0.5, 0.5);
    private Size ViewSize => Viewport.RenderSize;
    private Point Midpoint => new(ViewSize.Width / 2, ViewSize.Height / 2);

    internal bool IsActualSize => zoom == 1;
    internal bool IsFit => zoom is null;
    internal Point Center { get; private set; } = Middle;
    internal event Action<PreviewPane>? ViewChanged;
    internal event Action<int>? NavigateRequested;
    internal event Action? FullScreenRequested;
    internal event Action<PreviewPane, Decision>? DecisionRequested;

    public PreviewPane()
    {
        InitializeComponent();
        resizeTimer.Tick += async (_, _) =>
        {
            resizeTimer.Stop();
            await LoadAsync();
        };
    }

    internal void Open(ImageThumbnails thumbnails, PhotoFile photo, BitmapSource? fallback, Decision decision,
        bool canMark, bool includeRaw = false)
    {
        Reset();
        file = photo;
        FileTitle.Text = photo.Name;
        FileTitle.ToolTip = photo.RelativePath;
        System.Windows.Automation.AutomationProperties.SetName(Viewport, photo.Name);
        DecisionButtons.IsEnabled = canMark;
        SetDecision(decision);
        if (!new ReviewMode(includeRaw).Supports(Path.GetExtension(photo.FullPath)))
        {
            Status.Text = Ui.Text("未启用此格式的预览");
            return;
        }
        session = new PreviewSession(thumbnails, photo, includeRaw);
        SetFallback(fallback);
        _ = LoadAsync();
    }

    internal void Reset()
    {
        resizeTimer.Stop();
        request?.Cancel();
        request = null;
        session = null;
        wheelRemainder = 0;
        sourceWidth = sourceHeight = 0;
        file = null;
        EndPan();
        Center = Middle;
        zoom = null;
        ScaleLabel.Text = Ui.Text("适应");
        EndActualView();
        FitImage.Source = null;
        Status.Text = "";
    }

    internal void SetFallback(BitmapSource? image)
    {
        if (session is null || image is null || FitImage.Source is not null) return;
        FitImage.Source = image;
        LayoutImages();
    }

    private double FitScale
    {
        get
        {
            if (sourceWidth == 0 || sourceHeight == 0) return 0;
            var dpi = VisualTreeHelper.GetDpi(Viewport);
            return PreviewViewerMath.FitScale(sourceWidth, sourceHeight,
                ViewSize.Width * dpi.DpiScaleX, ViewSize.Height * dpi.DpiScaleY);
        }
    }

    private Size DisplaySize(double scale)
    {
        var dpi = VisualTreeHelper.GetDpi(Viewport);
        return PreviewViewerMath.ImageDipSize(sourceWidth, sourceHeight, dpi.DpiScaleX, dpi.DpiScaleY, scale);
    }

    private void LayoutImages()
    {
        if ((IsFit || sourceWidth == 0) && FitImage.Source is BitmapSource bitmap)
        {
            // The fallback may be a thumbnail. Once decoded use the original oriented
            // pixel dimensions, independent of thumbnail rounding and embedded DPI.
            var dpi = VisualTreeHelper.GetDpi(Viewport);
            int width = sourceWidth > 0 ? sourceWidth : bitmap.PixelWidth;
            int height = sourceHeight > 0 ? sourceHeight : bitmap.PixelHeight;
            double scale = PreviewViewerMath.FitScale(width, height,
                ViewSize.Width * dpi.DpiScaleX, ViewSize.Height * dpi.DpiScaleY);
            var size = PreviewViewerMath.ImageDipSize(width, height, dpi.DpiScaleX, dpi.DpiScaleY, scale);
            FitImage.Width = size.Width;
            FitImage.Height = size.Height;
        }
        ScaleLabel.Text = zoom is double value ? $"{value * 100:0.#}%" : Ui.Text("适应");
        if (zoom is not double manual || sourceWidth == 0) return;
        var image = DisplaySize(manual);
        ActualImage.Width = image.Width;
        ActualImage.Height = image.Height;
        RenderOptions.SetBitmapScalingMode(ActualImage, manual >= 1 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
        PositionImage(image);
    }

    private void PositionImage(Size image)
    {
        var offset = PreviewViewerMath.OffsetForAnchor(Center, Midpoint, image, ViewSize);
        Canvas.SetLeft(ActualImage, Math.Max(0, ViewSize.Width - image.Width) / 2 - offset.X);
        Canvas.SetTop(ActualImage, Math.Max(0, ViewSize.Height - image.Height) / 2 - offset.Y);
        UpdateBar(HorizontalBar, image.Width, ViewSize.Width, offset.X);
        UpdateBar(VerticalBar, image.Height, ViewSize.Height, offset.Y);
    }

    private static void UpdateBar(ScrollBar bar, double extent, double viewport, double offset)
    {
        bar.Maximum = Math.Max(0, extent - viewport);
        bar.ViewportSize = viewport;
        bar.LargeChange = viewport;
        bar.SmallChange = 32;
        bar.Value = offset;
        bar.Visibility = bar.Maximum > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static readonly SolidColorBrush ActiveOutlineBrush = Freeze(new SolidColorBrush(Color.FromRgb(118, 174, 255)));
    private static readonly SolidColorBrush InactiveOutlineBrush = Freeze(new SolidColorBrush(Color.FromRgb(48, 51, 56)));
    private static readonly SolidColorBrush DefaultButtonBg = Freeze(new SolidColorBrush(Color.FromRgb(41, 44, 50)));
    private static readonly SolidColorBrush KeptActiveBg = Freeze(new SolidColorBrush(Color.FromRgb(30, 74, 59)));
    private static readonly SolidColorBrush KeptActiveBorder = Freeze(new SolidColorBrush(Color.FromRgb(110, 224, 173)));
    private static readonly SolidColorBrush RejectedActiveBg = Freeze(new SolidColorBrush(Color.FromRgb(82, 37, 40)));
    private static readonly SolidColorBrush RejectedActiveBorder = Freeze(new SolidColorBrush(Color.FromRgb(255, 141, 137)));
    private static readonly SolidColorBrush PendingActiveBg = Freeze(new SolidColorBrush(Color.FromRgb(49, 64, 87)));
    private static readonly SolidColorBrush PendingActiveBorder = Freeze(new SolidColorBrush(Color.FromRgb(136, 183, 255)));
    private static readonly SolidColorBrush KeptTextBrush = Freeze(new SolidColorBrush(Color.FromRgb(120, 223, 176)));
    private static readonly SolidColorBrush RejectedTextBrush = Freeze(new SolidColorBrush(Color.FromRgb(255, 159, 153)));
    private static readonly SolidColorBrush PendingTextBrush = Freeze(new SolidColorBrush(Color.FromRgb(161, 167, 177)));

    private static SolidColorBrush Freeze(SolidColorBrush brush) { brush.Freeze(); return brush; }

    internal void SetActive(bool active, bool compareMode = false)
    {
        Outline.BorderBrush = active ? ActiveOutlineBrush : InactiveOutlineBrush;
        ActiveBadge.Visibility = active && compareMode ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void FocusImage() => Viewport.Focus();

    internal void SetDecision(Decision decision)
    {
        DecisionText.Text = decision switch
        {
            Decision.Kept => Ui.Text("✓ 保留"),
            Decision.Rejected => Ui.Text("× 淘汰"),
            _ => Ui.Text("待定")
        };
        DecisionText.Foreground = decision switch
        {
            Decision.Kept => KeptTextBrush,
            Decision.Rejected => RejectedTextBrush,
            _ => PendingTextBrush
        };
        KeepDecisionButton.Background = decision == Decision.Kept ? KeptActiveBg : DefaultButtonBg;
        KeepDecisionButton.BorderBrush = decision == Decision.Kept ? KeptActiveBorder : Brushes.Transparent;
        RejectDecisionButton.Background = decision == Decision.Rejected ? RejectedActiveBg : DefaultButtonBg;
        RejectDecisionButton.BorderBrush = decision == Decision.Rejected ? RejectedActiveBorder : Brushes.Transparent;
        PendingDecisionButton.Background = decision == Decision.Pending ? PendingActiveBg : DefaultButtonBg;
        PendingDecisionButton.BorderBrush = decision == Decision.Pending ? PendingActiveBorder : Brushes.Transparent;
    }

    internal void SetZoom(bool actual) => ApplyView(actual ? 1 : null, actual ? Center : Middle);

    internal void MatchView(PreviewPane source) => ApplyView(source.zoom, source.Center);

    private void ApplyView(double? scale, Point center)
    {
        if (session is null) return;
        bool switchResolution = IsFit != (scale is null);
        if (zoom == scale)
        {
            Center = center;
            if (scale.HasValue && sourceWidth > 0) PositionImage(DisplaySize(scale.Value));
            return;
        }
        EndPan();
        wheelRemainder = 0;
        zoom = scale;
        Center = center;
        LayoutImages();
        if (!switchResolution) return;
        resizeTimer.Stop();
        if (IsFit)
            EndActualView();
        else if (sourceWidth > 0 && FitImage.Source is BitmapSource fit)
            ShowDetail(fit);
        _ = LoadAsync();
    }

    internal void ZoomBy(int delta, Point? pointer = null)
    {
        double current = zoom ?? FitScale;
        if (current <= 0 || sourceWidth == 0) return;
        double next = PreviewViewerMath.ZoomByWheel(current, delta);
        if (next == current || (next > current) != (delta > 0)) return;
        ZoomAt(next, pointer ?? Midpoint);
    }

    private void ZoomAt(double scale, Point pointer)
    {
        var before = DisplaySize(zoom ?? FitScale);
        var offset = PreviewViewerMath.OffsetForAnchor(Center, Midpoint, before, ViewSize);
        var anchor = PreviewViewerMath.ImagePointAtViewport(pointer, offset, before, ViewSize);
        var after = DisplaySize(scale);
        var nextOffset = PreviewViewerMath.OffsetForAnchor(anchor, pointer, after, ViewSize);
        ApplyView(scale, PreviewViewerMath.ImagePointAtViewport(Midpoint, nextOffset, after, ViewSize));
        ViewChanged?.Invoke(this);
    }

    private void ShowDetail(BitmapSource bitmap)
    {
        ActualImage.Source = bitmap;
        ActualScroll.Visibility = Visibility.Visible;
        FitImage.Visibility = Visibility.Collapsed;
    }

    private void EndActualView()
    {
        ActualScroll.Visibility = Visibility.Collapsed;
        ActualImage.Source = null;
        FitImage.Visibility = Visibility.Visible;
    }

    private async Task LoadAsync()
    {
        if (file is not { } photo || session is null)
            return;
        request?.Cancel();
        using var pending = new CancellationTokenSource();
        request = pending;
        bool actual = !IsFit;
        bool isRaw = RawFormats.Supports(Path.GetExtension(photo.FullPath));
        Status.Text = actual ? Ui.Text("正在读取原尺寸…") : Ui.Text("正在读取大图…");
        try
        {
            var dpi = VisualTreeHelper.GetDpi(Viewport);
            var preview = await session.LoadAsync(
                Math.Max(1, (int)Math.Ceiling(Viewport.ActualWidth * dpi.DpiScaleX)),
                Math.Max(1, (int)Math.Ceiling(Viewport.ActualHeight * dpi.DpiScaleY)),
                actual, pending.Token);
            pending.Token.ThrowIfCancellationRequested();
            if (preview is null)
            {
                Status.Text = isRaw ? Ui.Text("RAW 预览不可用：文件可能不受支持或无法读取") :
                    FitImage.Source is null ? Ui.Text("无法读取图片") : Ui.Text("无法读取大图，保留已有预览");
                return;
            }

            string details = $"{Path.GetExtension(photo.Name)[1..].ToUpperInvariant()} · " +
                Ui.Format($"{preview.SourceWidth:N0} × {preview.SourceHeight:N0} 像素");
            if (preview.Image is null)
            {
                Status.Text = Ui.Format($"{details} · 超出原尺寸上限，仅可查看预览");
                return;
            }

            sourceWidth = preview.SourceWidth;
            sourceHeight = preview.SourceHeight;
            if (actual)
                ShowDetail(preview.Image);
            else
                FitImage.Source = preview.Image;
            LayoutImages();
            Status.Text = $"{details} · {(actual ? Ui.Text("拖动查看细节") : Ui.Text("适应窗口"))}";
        }
        catch (OperationCanceledException) when (pending.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            Trace.WriteLine(error);
            if (!pending.IsCancellationRequested)
                Status.Text = isRaw ? Ui.Text("RAW 预览不可用") : Ui.Text("无法读取大图");
        }
        finally
        {
            if (ReferenceEquals(request, pending))
                request = null;
        }
    }

    internal void RefreshSize()
    {
        if (session is null) return;
        LayoutImages();
        if (!IsFit) return;
        resizeTimer.Stop();
        resizeTimer.Start();
    }

    private void OnViewportSizeChanged(object sender, SizeChangedEventArgs e) => RefreshSize();

    private void OnViewportMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2) return;
        FocusImage();
        if (IsFit)
            ZoomAt(1, e.GetPosition(Viewport));
        else
        {
            SetZoom(false);
            ViewChanged?.Invoke(this);
        }
        e.Handled = true;
    }

    private void OnViewportWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            FocusImage();
            ZoomBy(e.Delta, e.GetPosition(Viewport));
        }
        else if (Keyboard.Modifiers == ModifierKeys.None && IsFit && Navigation.Visibility == Visibility.Visible)
        {
            wheelRemainder += e.Delta;
            int steps = wheelRemainder / 120;
            wheelRemainder %= 120;
            if (steps != 0) NavigateRequested?.Invoke(-steps);
        }
        else if (Keyboard.Modifiers == ModifierKeys.None && !IsFit)
            PanBy(new Vector(0, -e.Delta * 0.5));
        else return;
        e.Handled = true;
    }

    private void OnScroll(object sender, ScrollEventArgs e) => PanTo(new(HorizontalBar.Value, VerticalBar.Value));

    private void PanTo(Vector offset)
    {
        if (zoom is not double scale || sourceWidth == 0) return;
        Size image = DisplaySize(scale);
        offset.X = Math.Clamp(offset.X, 0, Math.Max(0, image.Width - ViewSize.Width));
        offset.Y = Math.Clamp(offset.Y, 0, Math.Max(0, image.Height - ViewSize.Height));
        Center = PreviewViewerMath.ImagePointAtViewport(Midpoint, offset, image, ViewSize);
        PositionImage(image);
        ViewChanged?.Invoke(this);
    }

    private void PanBy(Vector delta) => PanTo(new Vector(HorizontalBar.Value, VerticalBar.Value) + delta);

    internal bool Pan(Key key)
    {
        if (IsFit) return false;
        switch (key)
        {
            case Key.Left: PanBy(new(-48, 0)); break;
            case Key.Right: PanBy(new(48, 0)); break;
            case Key.Up: PanBy(new(0, -48)); break;
            case Key.Down: PanBy(new(0, 48)); break;
            default: return false;
        }
        return true;
    }

    private void OnPanStart(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            OnViewportMouseLeftButtonDown(sender, e);
            return;
        }
        var start = e.GetPosition(ActualScroll);
        FocusImage();
        if (!ActualImage.CaptureMouse())
            return;
        panStart = start;
        panOffset = new(HorizontalBar.Value, VerticalBar.Value);
        e.Handled = true;
    }

    private void OnPanMove(object sender, MouseEventArgs e)
    {
        if (!ActualImage.IsMouseCaptured || panStart is not { } start)
            return;
        Vector delta = e.GetPosition(ActualScroll) - start;
        PanTo(panOffset - delta);
        e.Handled = true;
    }

    private void OnPanEnd(object sender, MouseButtonEventArgs e) => EndPan();

    private void OnPanLost(object sender, MouseEventArgs e) => panStart = null;

    private void EndPan()
    {
        panStart = null;
        if (ActualImage.IsMouseCaptured)
            ActualImage.ReleaseMouseCapture();
    }

    private void OnPrevious(object sender, RoutedEventArgs e) => NavigateRequested?.Invoke(-1);
    private void OnNext(object sender, RoutedEventArgs e) => NavigateRequested?.Invoke(1);
    private void OnZoomIn(object sender, RoutedEventArgs e) => ZoomBy(120);
    private void OnZoomOut(object sender, RoutedEventArgs e) => ZoomBy(-120);
    private void OnFullScreen(object sender, RoutedEventArgs e) => FullScreenRequested?.Invoke();

    private void OnDecision(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Decision decision })
            DecisionRequested?.Invoke(this, decision);
    }
}
