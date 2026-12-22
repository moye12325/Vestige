using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
[DoNotParallelize]
public sealed class PreviewViewerPaneTests
{
    [STATestMethod]
    public void RotatedHighPrintDpiFitsFullViewportAndNativeKeepsPhysicalPixels()
    {
        using var workspace = new TestWorkspace();
        var encoder = new JpegBitmapEncoder();
        var metadata = new BitmapMetadata("jpg");
        metadata.SetQuery("/app1/ifd/{ushort=274}", (ushort)6);
        var source = BitmapSource.Create(1800, 1200, 300, 150, PixelFormats.Gray8, null, new byte[1800 * 1200], 1800);
        encoder.Frames.Add(BitmapFrame.Create(source, null, metadata, null));
        using (var stream = File.Create(workspace.CreateFile("portrait.jpg"))) encoder.Save(stream);
        var file = FolderCatalog.Read(workspace.Root, default).Single();
        var pane = new PreviewPane();
        Arrange(pane, 640, 450);
        pane.Dispatcher.Invoke(() => pane.Open(new(), file, null, Decision.Pending, false), DispatcherPriority.Normal);
        WaitFor(() => pane.FitImage.Source != null);
        Arrange(pane, 640, 450);
        Assert.AreEqual(450, pane.FitImage.ActualHeight, 1);
        Assert.AreEqual(300, pane.FitImage.ActualWidth, 1);
        var dpi = VisualTreeHelper.GetDpi(pane.Viewport);
        Assert.IsGreaterThanOrEqualTo((int)(450 * dpi.DpiScaleY) - 1, ((BitmapSource)pane.FitImage.Source).PixelHeight);
        pane.Dispatcher.Invoke(() => pane.SetZoom(true), DispatcherPriority.Normal);
        WaitFor(() => pane.ActualImage.Source is BitmapSource { PixelWidth: 1200 });
        Assert.AreEqual(1200, pane.ActualImage.Width * dpi.DpiScaleX, 0.001);
        Assert.AreEqual(1800, pane.ActualImage.Height * dpi.DpiScaleY, 0.001);
        pane.Reset();
    }

    [STATestMethod]
    public void SmallPortraitFillsAfterResizeAndRawOptOutDiscardsFallback()
    {
        using var workspace = new TestWorkspace();
        var file = FramingTests.Sample(workspace);
        var pane = new PreviewPane();
        Arrange(pane, 900, 900);
        pane.Dispatcher.Invoke(() => pane.Open(new(), file, null, Decision.Pending, false), DispatcherPriority.Normal);
        WaitFor(() => pane.FitImage.Source != null);
        var fallback = (BitmapSource)pane.FitImage.Source;
        Assert.AreEqual(900, pane.FitImage.Height, 0.01);
        Assert.AreEqual(600, pane.FitImage.Width, 0.01);
        Arrange(pane, 300, 600);
        pane.RefreshSize();
        Assert.AreEqual(450, pane.FitImage.Height, 0.01);
        Assert.AreEqual(300, pane.FitImage.Width, 0.01);

        var raw = file with { FullPath = Path.ChangeExtension(file.FullPath, ".dng") };
        pane.Open(new(), raw, fallback, Decision.Pending, false);
        pane.SetFallback(fallback);
        pane.SetZoom(true);
        Assert.IsNull(pane.FitImage.Source);
        Assert.IsNull(pane.ActualImage.Source);
        pane.Reset();
    }

    [STATestMethod]
    public void RepeatedWheelZoomKeepsPointerAnchoredAndSyncCopiesCenterWithoutFeedback()
    {
        using var workspace = new TestWorkspace();
        var file = FramingTests.Sample(workspace);
        var left = new PreviewPane();
        var right = new PreviewPane();
        foreach (var pane in new[] { left, right })
        {
            Arrange(pane, 200, 300);
            pane.Dispatcher.Invoke(() => pane.Open(new(), file, null, Decision.Pending, false), DispatcherPriority.Normal);
            WaitFor(() => pane.FitImage.Source != null);
        }
        int echoes = 0;
        right.ViewChanged += _ => echoes++;
        left.ViewChanged += right.MatchView;
        var pointer = new Point(160, 60);
        left.Dispatcher.Invoke(() =>
        {
            left.ZoomBy(120, pointer);
            left.ZoomBy(120, pointer);
            Assert.AreEqual(Visibility.Visible, left.ActualScroll.Visibility,
                "Show the current bitmap at the requested zoom while the original loads.");
            Assert.IsNotNull(left.ActualImage.Source);
        }, DispatcherPriority.Normal);
        WaitFor(() => left.ActualImage.Source is BitmapSource { PixelWidth: 400 } &&
                      right.ActualImage.Source is BitmapSource { PixelWidth: 400 });
        Assert.AreEqual(-70.4, Canvas.GetLeft(left.ActualImage), 0.01);
        Assert.AreEqual(-26.4, Canvas.GetTop(left.ActualImage), 0.01);
        Assert.AreEqual(288, left.ActualImage.Width, 0.01);
        Assert.AreEqual(432, left.ActualImage.Height, 0.01);
        Assert.AreEqual(0.8, left.Center.X + 60 / left.ActualImage.Width, 0.0001);
        Assert.AreEqual(0.2, left.Center.Y - 90 / left.ActualImage.Height, 0.0001);
        Assert.AreEqual(left.Center, right.Center);
        Assert.AreEqual(left.ActualImage.Width, right.ActualImage.Width);
        Point before = left.Center;
        Assert.IsTrue(left.Pan(Key.Left));
        Assert.AreNotEqual(before, left.Center);
        Assert.AreEqual(left.Center, right.Center);
        Assert.AreEqual(0, echoes);
        left.ViewChanged -= right.MatchView;
        left.Pan(Key.Right);
        Assert.AreNotEqual(left.Center, right.Center);
        left.Dispatcher.Invoke(() => left.SetZoom(false), DispatcherPriority.Normal);
        Assert.IsTrue(left.IsFit);
        Assert.IsFalse(right.IsFit);
        Assert.IsNull(left.ActualImage.Source);
        left.Reset();
        right.Reset();
    }

    [STATestMethod]
    public void ChangingFileWhileZoomLoadsResetsPositionAndIgnoresOldPixels()
    {
        using var workspace = new TestWorkspace();
        var portrait = FramingTests.Sample(workspace);
        var landscape = FramingTests.Sample(workspace, "landscape.jpg", tagged: false);
        var pane = new PreviewPane();
        var decoder = new ImageThumbnails();
        Arrange(pane, 240, 240);
        pane.Dispatcher.Invoke(() =>
        {
            pane.Open(decoder, portrait, null, Decision.Pending, false);
            pane.SetZoom(true);
            pane.Open(decoder, landscape, null, Decision.Pending, false);
        }, DispatcherPriority.Normal);
        WaitFor(() => pane.FitImage.Source != null);
        Assert.AreEqual(landscape.Name, pane.FileTitle.Text);
        Assert.AreEqual(240, pane.FitImage.Width, 0.01);
        Assert.AreEqual(160, pane.FitImage.Height, 0.01);
        Assert.AreEqual(new Point(0.5, 0.5), pane.Center);
        Assert.IsTrue(pane.IsFit);
        Assert.IsNull(pane.ActualImage.Source);
        pane.Reset();
    }

    [STATestMethod]
    public void DragMovesImageAndReleasesCaptureOnMouseUpAndFit()
    {
        using var workspace = new TestWorkspace();
        var file = FramingTests.Sample(workspace);
        var pane = new PreviewPane();
        var window = new Window
        {
            Content = pane, Width = 440, Height = 420, ShowActivated = false, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -12000, Top = -12000
        };
        try
        {
            window.Show();
            pane.Dispatcher.Invoke(() => pane.Open(new(), file, null, Decision.Pending, false), DispatcherPriority.Normal);
            WaitFor(() => pane.FitImage.Source != null);
            pane.Dispatcher.Invoke(() => pane.ZoomBy(840), DispatcherPriority.Normal);
            WaitFor(() => pane.ActualImage.Source is BitmapSource { PixelWidth: 400 });
            window.UpdateLayout();
            var center = new Point(pane.Viewport.ActualWidth / 2, pane.Viewport.ActualHeight / 2);
            var stamp = Environment.TickCount;
            void Send(Point point, string action) => SendMouse(window,
                pane.Viewport.TranslatePoint(point, pane), action, stamp += 20);
            Send(center, "AbsoluteMove, Activate");
            Send(center, "Button1Press");
            Assert.IsTrue(pane.ActualImage.IsMouseCaptured);
            var destination = center + new Vector(36, -48);
            Send(destination, "AbsoluteMove");
            Send(destination, "Button1Release");
            Assert.IsFalse(pane.ActualImage.IsMouseCaptured);
            Assert.AreEqual(36, (0.5 - pane.Center.X) * pane.ActualImage.Width, 1);
            Assert.AreEqual(-48, (0.5 - pane.Center.Y) * pane.ActualImage.Height, 1);
            Send(destination, "Button1Press");
            Assert.IsTrue(pane.ActualImage.IsMouseCaptured);
            pane.Dispatcher.Invoke(() => pane.SetZoom(false), DispatcherPriority.Normal);
            Assert.IsFalse(pane.ActualImage.IsMouseCaptured);
            Send(destination, "Button1Release");
        }
        finally
        {
            pane.Reset();
            window.Close();
        }
    }

    // Exercise WPF capture and routing on this STA without moving the system pointer.
    private static void SendMouse(Window window, Point point, string action, int stamp)
    {
        var source = PresentationSource.FromVisual(window)!;
        var pixel = source.CompositionTarget.TransformToDevice.Transform(point);
        static Type Input(string name) => typeof(Mouse).Assembly.GetType("System.Windows.Input." + name)!;
        static object Create(string type, params object?[] args) => Activator.CreateInstance(Input(type),
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null, args, null)!;
        var report = Create("RawMouseInputReport", Enum.Parse(Input("InputMode"), "Foreground"), stamp,
            source, Enum.Parse(Input("RawMouseActions"), action), (int)pixel.X, (int)pixel.Y, 0, IntPtr.Zero);
        var input = (InputEventArgs)Create("InputReportEventArgs", null, report);
        input.RoutedEvent = (RoutedEvent)typeof(InputManager).GetField("PreviewInputReportEvent",
            BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        InputManager.Current.ProcessInput(input);
    }

    private static void Arrange(PreviewPane pane, double width, double height)
    {
        pane.Viewport.Measure(new Size(width, height));
        pane.Viewport.Arrange(new Rect(0, 0, width, height));
    }

    private static void WaitFor(Func<bool> condition)
    {
        var deadline = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.IsLessThan(TimeSpan.FromSeconds(5), deadline.Elapsed);
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Thread.Sleep(1);
        }
    }
}
