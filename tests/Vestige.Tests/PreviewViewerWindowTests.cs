using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass, DoNotParallelize]
public sealed class PreviewViewerWindowTests
{
    [STATestMethod]
    public void NavigationFollowsScrolledGridAcrossOverlappingPagesAndRestoresWindow()
    {
        using var workspace = new TestWorkspace();
        var photos = Enumerable.Range(0, 10).Select(i => FramingTests.Sample(workspace, $"{i}.jpg")).ToArray();
        var window = new MainWindow(null, new ReviewStore(workspace.DatabasePath))
        {
            ShowActivated = false, ShowInTaskbar = false, Opacity = 0
        };
        var pane = window.LeftPreview;
        var grid = window.PhotoGrid;
        void Invoke(string method, params object?[] args) =>
            typeof(MainWindow).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, args);
        void KeyPress(Key key)
        {
            var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window),
                Environment.TickCount, key) { RoutedEvent = UIElement.PreviewKeyDownEvent };
            pane.RaiseEvent(args);
            Assert.IsTrue(args.Handled, key.ToString());
        }
        void CheckPhoto(int index)
        {
            Assert.AreEqual(photos[index].Name, pane.FileTitle.Text);
            Assert.AreEqual(photos[index], grid.SelectedItem.GetType().GetProperty("File")!.GetValue(grid.SelectedItem));
            Assert.AreEqual(index > 0, pane.PreviousPhoto.IsEnabled);
            Assert.AreEqual(index < photos.Length - 1, pane.NextPhoto.IsEnabled);
        }
        try
        {
            window.Show();
            window.Dispatcher.Invoke(() =>
            {
                Invoke("StartReview", workspace.Root, photos, null, null, Stopwatch.StartNew());
                Invoke("ShowStartIndex", 3, 8, null);
                Invoke("OpenPreview", grid.SelectedItem, null);
                CheckPhoto(8);
                pane.NextPhoto.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                CheckPhoto(9);
                KeyPress(Key.Right);
                CheckPhoto(9);
                for (int i = 8; i >= 0; i--)
                {
                    KeyPress(Key.Left);
                    CheckPhoto(i);
                }
                KeyPress(Key.Left);
                CheckPhoto(0);
                KeyPress(Key.End);
                CheckPhoto(9);
                KeyPress(Key.Home);
                CheckPhoto(0);
                void Wheel(int delta) => pane.Viewport.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta)
                    { RoutedEvent = UIElement.PreviewMouseWheelEvent });
                Wheel(-60);
                CheckPhoto(0);
                Wheel(-60);
                CheckPhoto(1);
                Wheel(120);
                CheckPhoto(0);
                KeyPress(Key.D1);
                Wheel(-120);
                CheckPhoto(0);
                Assert.IsTrue(pane.IsActualSize);
                KeyPress(Key.Right);
                CheckPhoto(0);
                KeyPress(Key.PageDown);
                CheckPhoto(1);
                Assert.IsTrue(pane.IsFit);
                KeyPress(Key.F11);
                Assert.IsFalse(pane.FileTitle.IsVisible);
                KeyPress(Key.Tab);
                Assert.IsTrue(pane.FileTitle.IsVisible);
                Assert.AreEqual(WindowStyle.None, window.WindowStyle);
                Assert.AreEqual(WindowState.Maximized, window.WindowState);
                KeyPress(Key.Escape);
                Assert.AreEqual(WindowState.Normal, window.WindowState);
                Assert.AreEqual(WindowStyle.SingleBorderWindow, window.WindowStyle);
                Assert.AreEqual(ResizeMode.CanResize, window.ResizeMode);
                Assert.IsTrue(window.PreviewPanel.IsVisible);
                KeyPress(Key.Escape);
                Assert.IsFalse(window.PreviewPanel.IsVisible);
                Assert.IsTrue(window.Workspace.IsEnabled);
                Assert.AreEqual(1, grid.SelectedIndex);
            }, DispatcherPriority.Normal);
        }
        finally { window.Close(); }
    }
}
