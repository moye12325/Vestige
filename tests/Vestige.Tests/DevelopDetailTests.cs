using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Vestige.Library;
using System.Windows.Controls.Primitives;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass, DoNotParallelize]
public sealed class DevelopDetailTests
{
    [STATestMethod]
    public void LargePhotoUsesOrientedOriginalAndKeepsZoomForSplitView()
    {
        using var workspace = new TestWorkspace();
        var encoder = new JpegBitmapEncoder();
        var metadata = new BitmapMetadata("jpg");
        metadata.SetQuery("/app1/ifd/{ushort=274}", (ushort)6);
        var input = BitmapSource.Create(2400, 1800, 96, 96, PixelFormats.Gray8, null, new byte[2400 * 1800], 2400);
        encoder.Frames.Add(BitmapFrame.Create(input, null, metadata, null));
        using (var stream = File.Create(workspace.CreateFile("vertical.jpg"))) encoder.Save(stream);
        var file = FolderCatalog.Read(workspace.Root, default).Single();
        var window = new DevelopWindow(file) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
        void WaitFor(Func<bool> condition)
        {
            var timer = Stopwatch.StartNew();
            while (!condition())
            {
                Assert.IsLessThan(TimeSpan.FromSeconds(6), timer.Elapsed, window.Status.Text);
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
                Thread.Sleep(1);
            }
        }
        try
        {
            window.Show();
            WaitFor(() => window.ExportButton.IsEnabled);
            Assert.AreEqual(1600, ((BitmapSource)window.Preview.Source).PixelHeight);
            window.Dispatcher.Invoke(() => window.ActualZoom.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)), DispatcherPriority.Normal);
            WaitFor(() => window.DetailImage.Source != null);
            var full = (BitmapSource)window.DetailImage.Source;
            Assert.AreEqual(1800, full.PixelWidth);
            Assert.AreEqual(2400, full.PixelHeight);
            var width = window.NavigatorRect.Width;
            window.DoubleZoom.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.AreSame(full, window.DetailImage.Source);
            Assert.AreEqual(width / 2, window.NavigatorRect.Width, .001);
            window.SideBySide.IsChecked = true;
            Assert.IsTrue(window.ActualZoom.IsEnabled);
            Assert.AreSame(full, window.DetailImage.Source);
            window.UpdateLayout();
            Assert.IsLessThan(width / 2, window.NavigatorRect.Width);
            window.Dispatcher.Invoke(() => window.ApplyRecipe(new(Exposure: 60) { Crop = new(1, 0, .1, .75, .9) }), DispatcherPriority.Normal);
            WaitFor(() => window.DetailImage.Source != null);
            var before = (BitmapSource)window.BeforeDetail.Source;
            var after = (BitmapSource)window.DetailImage.Source;
            Assert.AreNotSame(before, after);
            Assert.AreEqual(1800, before.PixelWidth);
            Assert.AreEqual(1440, before.PixelHeight);
            Assert.AreEqual(before.PixelHeight, after.PixelHeight);
            Assert.AreEqual(before.PixelWidth, after.PixelWidth);
            window.CompareLayout.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            Assert.IsGreaterThan(0d, window.BeforeRow.ActualHeight);
            Assert.AreEqual(Canvas.GetTop(window.BeforeDetail), Canvas.GetTop(window.DetailImage));
            window.CompareLayout.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            Assert.AreEqual(Visibility.Visible, window.DividerLayer.Visibility);
            Assert.AreEqual(window.Viewport.ActualWidth * .5, window.BeforePane.Clip.Bounds.Width, .001);
            window.CompareDivider.RaiseEvent(new DragDeltaEventArgs(55, 0) { RoutedEvent = Thumb.DragDeltaEvent });
            Assert.AreEqual(window.Viewport.ActualWidth * .5 + 55, window.BeforePane.Clip.Bounds.Width, .001);
            Assert.AreSame(before, window.BeforeDetail.Source);
            Assert.AreSame(after, window.DetailImage.Source);
            window.CropMode.IsChecked = true;
            Assert.IsFalse(window.SideBySide.IsChecked);
            Assert.IsTrue(window.CropMode.IsChecked);
            Assert.IsNull(window.BeforeDetail.Source);
            window.CropMode.IsChecked = false;
            window.FitZoom.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var panel = window.Adjustments.Children.OfType<ScrollViewer>().Single();
            panel.ScrollToEnd();
            window.UpdateLayout();
            Assert.IsGreaterThanOrEqualTo(0d, window.HistogramPlot.TranslatePoint(new(), window.Adjustments).Y);
            window.Height = window.MinHeight;
            window.UpdateLayout();
            Assert.IsGreaterThan(140d, panel.ViewportHeight);
            var bytes = File.ReadAllBytes(file.FullPath);
            bytes[^1] ^= 1;
            File.WriteAllBytes(file.FullPath, bytes);
            File.SetLastWriteTimeUtc(file.FullPath, new DateTime(file.ModifiedTicks, DateTimeKind.Utc));
            window.Dispatcher.Invoke(() => window.ActualZoom.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)), DispatcherPriority.Normal);
            WaitFor(() => window.DetailCanvas.Visibility == Visibility.Collapsed);
            Assert.IsNull(window.DetailImage.Source);
            StringAssert.Contains(window.Status.Text, "与预览不一致");
        }
        finally { window.Close(); }
    }
}
