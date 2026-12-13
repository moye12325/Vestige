using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Input;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
[DoNotParallelize]
public sealed class DevelopWindowTests
{
    [TestMethod]
    public void LatestPreviewWinsAndHistoryComparisonAndExportStayInSync()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            Dispatcher.CurrentDispatcher.BeginInvoke(async () =>
            {
                DevelopWindow? window = null;
                try
                {
                    using var workspace = new TestWorkspace();
                    var file = FramingTests.Sample(workspace);
                    window = new DevelopWindow(file) { ShowActivated = false, ShowInTaskbar = false, WindowState = WindowState.Minimized };
                    window.Show();
                    async Task Ready()
                    {
                        for (int i = 0; !window.ExportButton.IsEnabled && i < 300; i++) await Task.Delay(10);
                        Assert.IsTrue(window.ExportButton.IsEnabled, window.Status.Text);
                    }
                    await Ready();
                    window.Width = window.MinWidth;
                    window.Height = window.MinHeight;
                    window.UpdateLayout();
                    var panel = (ScrollViewer)window.Adjustments.Children.OfType<ScrollViewer>().Single();
                    Assert.IsGreaterThan(0d, panel.ScrollableHeight);
                    panel.ScrollToBottom();
                    window.UpdateLayout();
                    Assert.IsGreaterThan(0d, panel.VerticalOffset);
                    var original = window.Preview.Source;
                    Assert.IsNotNull(original);
                    Assert.IsFalse(window.UndoButton.IsEnabled);
                    window.Exposure.Value = 70;
                    window.Exposure.Value = 110;
                    window.Exposure.Value = 120;
                    Assert.IsFalse(window.ExportButton.IsEnabled);
                    await Ready();
                    var edited = window.Preview.Source;
                    Assert.AreNotSame(original, edited);
                    Assert.IsTrue(window.ResetButton.IsEnabled);
                    void ToggleOriginal() => window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
                        PresentationSource.FromVisual(window)!, Environment.TickCount, Key.Oem5) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                    ToggleOriginal();
                    Assert.AreSame(original, window.Preview.Source);
                    Assert.IsFalse(window.ExportButton.IsEnabled);
                    ToggleOriginal();
                    Assert.AreSame(edited, window.Preview.Source);
                    window.ResetButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Ready();
                    Assert.AreSame(original, window.Preview.Source);
                    window.UndoButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Ready();
                    Assert.AreEqual(120d, window.Exposure.Value);
                    window.RedoButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Ready();
                    Assert.AreEqual(0d, window.Exposure.Value);
                    window.ApplyRecipe(new(Exposure: -27, Shadows: 38));
                    await Ready();
                    Assert.AreEqual(-27d, window.Exposure.Value);
                    Assert.AreEqual(38d, window.Shadows.Value);
                    var destination = Path.Combine(workspace.Root, "output.jpg");
                    await window.ExportAsync(destination);
                    Assert.IsTrue(File.Exists(destination));
                    await window.ExportAsync(destination);
                    Assert.IsTrue(window.ExportButton.IsEnabled);
                    StringAssert.Contains(window.Status.Text, "同名");
                    var changed = File.ReadAllBytes(file.FullPath);
                    changed[^1] ^= 1;
                    File.WriteAllBytes(file.FullPath, changed);
                    File.SetLastWriteTimeUtc(file.FullPath, new DateTime(file.ModifiedTicks, DateTimeKind.Utc));
                    var stale = Path.Combine(workspace.Root, "stale.jpg");
                    await window.ExportAsync(stale);
                    Assert.IsFalse(File.Exists(stale));
                    StringAssert.Contains(window.Status.Text, "与预览不一致");
                    window.Shadows.Value = 80;
                }
                catch (Exception error) { failure = error; }
                finally
                {
                    window?.Close();
                    Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            });
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(20)));
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
