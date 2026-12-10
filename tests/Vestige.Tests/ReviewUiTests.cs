using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Vestige.Library;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class ReviewUiTests
{
    [TestMethod]
    public void RawModeRestoresBeforeScanAndCancelledRecycleKeepsFilesAndPageLoading()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.InitializeComponent();
            Dispatcher.CurrentDispatcher.BeginInvoke(async () =>
            {
                MainWindow? window = null;
                using var workspace = new TestWorkspace();
                try
                {
                    string jpg = Path.Combine(workspace.Root, "photo.jpg");
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(2, 2, 96, 96, PixelFormats.Gray8, null, new byte[4], 2)));
                    using (var stream = File.Create(jpg)) encoder.Save(stream);
                    string raw = Path.Combine(workspace.Root, "photo.dng");
                    SyntheticDng.Write(raw);
                    var store = new ReviewStore(workspace.DatabasePath);
                    window = new MainWindow(null, store) { ShowActivated = false, WindowState = WindowState.Minimized };
                    window.Show();
                    await Open(window, workspace.Root);
                    Assert.HasCount(1, Field<PhotoFile[]>(window, "allPhotos"));
                    Assert.IsFalse(Field<bool>(window, "includeRaw"));
                    Invoke(window, "Mark", Decision.Rejected, null);

                    using var pageLoad = new CancellationTokenSource();
                    FieldInfo pageRequest = typeof(MainWindow).GetField("pageRequest", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    pageRequest.SetValue(window, pageLoad);
                    bool sawConfirmation = false, pageWasCancelled = false;
                    string confirmationPaths = "";
                    var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
                    timer.Tick += (_, _) =>
                    {
                        var dialog = app.Windows.OfType<RejectedFilesWindow>().FirstOrDefault();
                        if (dialog is null) return;
                        sawConfirmation = true;
                        pageWasCancelled = pageLoad.IsCancellationRequested;
                        confirmationPaths = ((TextBox)dialog.FindName("FileList")).Text;
                        dialog.DialogResult = false;
                        timer.Stop();
                    };
                    timer.Start();
                    Invoke(window, "OnRecycleRejected", window, new RoutedEventArgs());
                    await Until(() => !Field<bool>(window, "recycling"));
                    timer.Stop();
                    pageRequest.SetValue(window, null);
                    Assert.IsTrue(sawConfirmation);
                    StringAssert.Contains(confirmationPaths, raw);
                    Assert.IsFalse(pageWasCancelled, "Cancelling confirmation must leave the pending page load running.");
                    Assert.IsTrue(File.Exists(jpg) && File.Exists(raw));

                    var checkBox = (CheckBox)window.FindName("RawModeCheckBox");
                    checkBox.IsChecked = true;
                    checkBox.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    await Until(() => Field<object?>(window, "scanRequest") is null);
                    Assert.HasCount(2, Field<PhotoFile[]>(window, "allPhotos"));
                    var visible = Field<Array>(window, "tiles");
                    foreach (object tile in visible)
                        tile.GetType().GetMethod("SetChecked")!.Invoke(tile, [true]);
                    Invoke(window, "OpenComparison");
                    var left = (PreviewPane)window.FindName("LeftPreview");
                    var right = (PreviewPane)window.FindName("RightPreview");
                    await Until(() => Field<object?>(left, "request") is null && Field<object?>(right, "request") is null);
                    Assert.IsNotNull(((Image)left.FindName("FitImage")).Source);
                    Assert.IsNotNull(((Image)right.FindName("FitImage")).Source);
                    left.SetZoom(true);
                    right.SetZoom(true);
                    await Until(() => Field<object?>(left, "request") is null && Field<object?>(right, "request") is null);
                    Assert.IsNotNull(((Image)left.FindName("ActualImage")).Source);
                    Assert.IsNotNull(((Image)right.FindName("ActualImage")).Source);
                    Invoke(window, "ClosePreview", true);
                    Invoke(window, "FlushReviewPosition");
                    Assert.IsTrue(store.Load(workspace.Root).Position!.IncludeRaw);
                    await Open(window, workspace.Root);
                    Assert.HasCount(2, Field<PhotoFile[]>(window, "allPhotos"));

                    string rawOnly = Path.Combine(workspace.Root, "raw-only");
                    Directory.CreateDirectory(rawOnly);
                    SyntheticDng.Write(Path.Combine(rawOnly, "alone.dng"));
                    await Open(window, rawOnly);
                    Assert.IsEmpty(Field<PhotoFile[]>(window, "allPhotos"));
                    Assert.IsFalse(checkBox.IsChecked);
                    Assert.IsTrue(checkBox.IsEnabled);
                    checkBox.IsChecked = true;
                    checkBox.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    await Until(() => Field<object?>(window, "scanRequest") is null);
                    Assert.HasCount(1, Field<PhotoFile[]>(window, "allPhotos"));

                    await Open(window, workspace.Root);
                    bool confirmed = false;
                    timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
                    timer.Tick += (_, _) =>
                    {
                        var dialog = app.Windows.OfType<RejectedFilesWindow>().FirstOrDefault();
                        if (dialog is null) return;
                        var button = (Button)dialog.FindName("ConfirmButton");
                        if (button.Visibility == Visibility.Visible)
                        {
                            confirmed = true;
                            dialog.DialogResult = true;
                        }
                        else dialog.Close();
                    };
                    timer.Start();
                    Invoke(window, "OnRecycleRejected", window, new RoutedEventArgs());
                    await Until(() => !Field<bool>(window, "recycling") && Field<object?>(window, "scanRequest") is null);
                    timer.Stop();
                    Assert.IsTrue(confirmed);
                    Assert.IsFalse(File.Exists(jpg));
                    Assert.IsFalse(File.Exists(raw));
                    Assert.IsTrue(File.Exists(Path.Combine(rawOnly, "alone.dng")), "Unconfirmed RAW-only file must remain.");
                    Assert.HasCount(1, Field<PhotoFile[]>(window, "allPhotos"));
                }
                catch (Exception error) { failure = error; }
                finally
                {
                    window?.Close();
                    Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(45)), "UI test timed out.");
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static async Task Until(Func<bool> condition)
    {
        var timeout = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > timeout) Assert.Fail("UI operation timed out.");
            await Task.Delay(10);
        }
    }
    private static T Field<T>(object target, string name) => (T)target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target)!;
    private static object? Invoke(object target, string name, params object?[] args) => target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, args);
    private static Task Open(MainWindow target, string folder) => (Task)Invoke(target, "OpenFolderAsync", folder, null, null, false)!;
}
