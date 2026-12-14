using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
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
    private Point center = new(0.5, 0.5);
    private Point? panStart;
    private Point panOffset;
    private bool applyingCenter;
    private int centerVersion;
    private Point appliedOffset;

    internal bool IsActualSize { get; private set; }
    internal Point Center => center;
    internal event Action<PreviewPane>? CenterChanged;
    internal event Action<PreviewPane>? ToggleZoomRequested;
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
        session = new PreviewSession(thumbnails, photo, includeRaw);
        file = photo;
        FileTitle.Text = photo.Name;
        FileTitle.ToolTip = photo.RelativePath;
        System.Windows.Automation.AutomationProperties.SetName(Viewport, photo.Name);
        FitImage.Source = fallback;
        DecisionButtons.IsEnabled = canMark;
        SetDecision(decision);
        _ = LoadAsync();
    }

    internal void Reset()
    {
        resizeTimer.Stop();
        request?.Cancel();
        session = null;
        file = null;
        EndPan();
        centerVersion++;
        applyingCenter = false;
        center = new Point(0.5, 0.5);
        IsActualSize = false;
        EndActualView();
        FitImage.Source = null;
        Status.Text = "";
    }

    internal void SetFallback(BitmapSource? image)
    {
        FitImage.Source ??= image;
    }

    internal void SetActive(bool active)
    {
        Outline.BorderBrush = active ? Brushes.PaleTurquoise : Brushes.DimGray;
    }

    internal void FocusImage()
    {
        if (!ActualScroll.IsVisible || !ActualScroll.Focus())
            Viewport.Focus();
    }

    internal void SetDecision(Decision decision) => DecisionText.Text = decision switch
    {
        Decision.Kept => "✓ 保留",
        Decision.Rejected => "× 淘汰",
        _ => "待定"
    };

    internal void SetZoom(bool actual)
    {
        if (IsActualSize == actual)
            return;
        IsActualSize = actual;
        resizeTimer.Stop();
        EndPan();
        EndActualView();
        _ = LoadAsync();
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
        bool actual = IsActualSize;
        bool isRaw = RawFormats.Supports(Path.GetExtension(photo.FullPath));
        Status.Text = actual ? "正在读取原尺寸…" : "正在读取大图…";
        try
        {
            var dpi = VisualTreeHelper.GetDpi(Viewport);
            var preview = await session.LoadAsync(
                Math.Max(1, (int)Math.Ceiling((Viewport.ActualWidth - 16) * dpi.DpiScaleX)),
                Math.Max(1, (int)Math.Ceiling((Viewport.ActualHeight - 16) * dpi.DpiScaleY)),
                actual, pending.Token);
            pending.Token.ThrowIfCancellationRequested();
            if (preview is null)
            {
                Status.Text = isRaw ? "RAW 预览不可用：文件可能不受支持或无法读取" :
                    FitImage.Source is null ? "无法读取图片" : "无法读取大图，保留已有预览";
                return;
            }

            string details = $"{Path.GetExtension(photo.Name)[1..].ToUpperInvariant()} · " +
                $"{preview.SourceWidth:N0} × {preview.SourceHeight:N0} 像素";
            if (preview.Image is null)
            {
                Status.Text = $"{details} · 超出 100% 预览上限，可适应窗口查看";
                return;
            }

            if (actual)
            {
                ActualImage.Source = preview.Image;
                ActualScroll.Visibility = Visibility.Visible;
                FitImage.Visibility = Visibility.Collapsed;
                SizeActualImage();
            }
            else
                FitImage.Source = preview.Image;

            Status.Text = $"{details} · {(actual ? "100% · 拖动查看细节" : "适应窗口")}";
        }
        catch (OperationCanceledException) when (pending.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            Trace.WriteLine(error);
            if (!pending.IsCancellationRequested)
                Status.Text = isRaw ? "RAW 预览不可用" : "无法读取大图";
        }
        finally
        {
            if (ReferenceEquals(request, pending))
                request = null;
        }
    }

    internal void RefreshSize()
    {
        if (file is null)
            return;
        if (IsActualSize)
        {
            SizeActualImage();
            return;
        }
        resizeTimer.Stop();
        resizeTimer.Start();
    }

    private void OnViewportMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2)
            return;
        ToggleZoomRequested?.Invoke(this);
        e.Handled = true;
    }

    private void OnViewportSizeChanged(object sender, SizeChangedEventArgs e) => RefreshSize();

    private void SizeActualImage()
    {
        if (ActualImage.Source is not BitmapSource image)
            return;
        var dpi = VisualTreeHelper.GetDpi(ActualImage);
        ActualImage.Width = image.PixelWidth / dpi.DpiScaleX;
        ActualImage.Height = image.PixelHeight / dpi.DpiScaleY;
        SetCenter(center);
    }

    internal void SetCenter(Point value)
    {
        center = value;
        if (!ActualScroll.IsVisible || ActualImage.Source is null)
            return;
        applyingCenter = true;
        int version = ++centerVersion;
        ActualScroll.UpdateLayout();
        appliedOffset = new(OffsetFor(value.X, ActualImage.Width, ActualScroll.ViewportWidth),
            OffsetFor(value.Y, ActualImage.Height, ActualScroll.ViewportHeight));
        ActualScroll.ScrollToHorizontalOffset(appliedOffset.X);
        ActualScroll.ScrollToVerticalOffset(appliedOffset.Y);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (version == centerVersion)
                applyingCenter = false;
        });
    }

    private static double OffsetFor(double coordinate, double size, double viewport) =>
        Math.Clamp(coordinate * size - viewport / 2, 0, Math.Max(0, size - viewport));

    private void OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (!ActualScroll.IsVisible || ActualImage.Source is null ||
            (e.HorizontalChange == 0 && e.VerticalChange == 0) ||
            e.ExtentWidthChange != 0 || e.ExtentHeightChange != 0 || e.ViewportWidthChange != 0 || e.ViewportHeightChange != 0)
            return;
        if (applyingCenter && Math.Abs(e.HorizontalOffset - appliedOffset.X) < 1 &&
            Math.Abs(e.VerticalOffset - appliedOffset.Y) < 1)
            return;

        center = new Point(
            e.HorizontalChange == 0 ? center.X : Math.Clamp((e.HorizontalOffset + e.ViewportWidth / 2) / ActualImage.Width, 0, 1),
            e.VerticalChange == 0 ? center.Y : Math.Clamp((e.VerticalOffset + e.ViewportHeight / 2) / ActualImage.Height, 0, 1));
        CenterChanged?.Invoke(this);
    }

    internal bool Pan(Key key)
    {
        if (!ActualScroll.IsVisible)
            return false;
        switch (key)
        {
            case Key.Left: ActualScroll.LineLeft(); break;
            case Key.Right: ActualScroll.LineRight(); break;
            case Key.Up: ActualScroll.LineUp(); break;
            case Key.Down: ActualScroll.LineDown(); break;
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
        FocusImage();
        if (!ActualImage.CaptureMouse())
            return;
        panStart = e.GetPosition(ActualScroll);
        panOffset = new(ActualScroll.HorizontalOffset, ActualScroll.VerticalOffset);
        e.Handled = true;
    }

    private void OnPanMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || panStart is not { } start)
            return;
        Vector delta = e.GetPosition(ActualScroll) - start;
        ActualScroll.ScrollToHorizontalOffset(panOffset.X - delta.X);
        ActualScroll.ScrollToVerticalOffset(panOffset.Y - delta.Y);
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

    private void OnDecision(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Decision decision })
            DecisionRequested?.Invoke(this, decision);
    }
}
