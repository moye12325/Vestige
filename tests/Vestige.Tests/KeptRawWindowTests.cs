using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
[DoNotParallelize]
public sealed class KeptRawWindowTests
{
    [TestMethod]
    public void SpaceEstimateTracksOnlyOutstandingWritesAndClearsOnRefresh()
    {
        RunWindow(async (sample, window, gate) =>
        {
            var hint = (TextBlock)window.FindName("SpaceHint");
            long bytes = sample.Photos[1].Length;
            Assert.IsNull(hint.DataContext);
            await window.ReviewAsync(sample.Output);
            Assert.AreEqual(bytes, ((CopySpace)hint.DataContext).AdditionalBytes);
            StringAssert.Contains(hint.Text, "预计新增");
            using (File.Open(sample.Photos[1].FullPath, FileMode.Open, FileAccess.Read, FileShare.None))
                await window.CopyAsync();
            Assert.AreEqual(bytes, ((CopySpace)hint.DataContext).AdditionalBytes);
            await window.CopyAsync();
            Assert.AreEqual(0L, ((CopySpace)hint.DataContext).AdditionalBytes);
            Assert.AreEqual(bytes, ((CopySpace)hint.DataContext).SourceBytes);
            gate.Reset();
            var review = window.ReviewAsync(sample.Output);
            try { Assert.IsNull(hint.DataContext); }
            finally { gate.Set(); }
            await review;
            Assert.AreEqual(0L, ((CopySpace)hint.DataContext).SourceBytes);
        });
    }

    [TestMethod]
    public void ReviewRequiresConfirmationAndRetryOnlyCopiesUnfinishedRows()
    {
        RunWindow(async (sample, window, gate) =>
        {
            var confirm = (Button)window.FindName("ConfirmButton");
            var list = (TextBox)window.FindName("FileList");
            Assert.IsFalse(confirm.IsEnabled);
            await window.ReviewAsync(sample.Output);
            Assert.IsTrue(confirm.IsEnabled);
            Assert.IsEmpty(Directory.GetFiles(sample.Output));
            StringAssert.Contains(list.Text, sample.Photos[0].FullPath);
            StringAssert.Contains(list.Text, sample.Photos[1].FullPath);
            StringAssert.Contains(list.Text, Path.Combine(sample.Output, "a.NEF"));
            StringAssert.Contains(list.Text, "缺少");
            using (File.Open(sample.Photos[1].FullPath, FileMode.Open, FileAccess.Read, FileShare.None))
                await window.CopyAsync();
            Assert.IsTrue(confirm.IsEnabled);
            StringAssert.Contains(confirm.Content.ToString()!, "重试");
            Assert.IsEmpty(Directory.GetFiles(sample.Output));
            await window.CopyAsync();
            Assert.IsFalse(confirm.IsEnabled);
            Assert.HasCount(1, Directory.GetFiles(sample.Output));
            StringAssert.Contains(list.Text, "已复制");
        });
    }

    [TestMethod]
    public void ClosingDuringReviewCancelsAndNeverEnablesCopy()
    {
        RunWindow(async (sample, window, gate) =>
        {
            gate.Reset();
            var review = window.ReviewAsync(sample.Output);
            window.Close();
            gate.Set();
            await review;
            Assert.IsFalse(((Button)window.FindName("ConfirmButton")).IsEnabled);
            Assert.IsEmpty(Directory.GetFiles(sample.Output));
        });
    }

    [TestMethod]
    public void CloseDuringCopyRequestsCancellationAndKeepsResultsVisible()
    {
        RunWindow(async (sample, window, gate) =>
        {
            await window.ReviewAsync(sample.Output);
            gate.Reset();
            var copy = window.CopyAsync();
            window.Close();
            gate.Set();
            await copy;
            Assert.IsTrue(window.IsVisible);
            Assert.IsTrue(((Button)window.FindName("ConfirmButton")).IsEnabled);
            StringAssert.Contains(((TextBox)window.FindName("FileList")).Text, "已取消");
            Assert.IsEmpty(Directory.GetFiles(sample.Output));
        });
    }

    private static void RunWindow(Func<KeptRawSample, KeptRawWindow, ManualResetEventSlim, Task> exercise)
    {
        Exception? failure = null;
        var worker = new Thread(() =>
        {
            Dispatcher.CurrentDispatcher.InvokeAsync(async () =>
            {
                KeptRawWindow? window = null;
                try
                {
                    using var sample = new KeptRawSample();
                    sample.Pair("a");
                    sample.Add("missing.jpg");
                    using var gate = new ManualResetEventSlim(true);
                    window = new KeptRawWindow(sample.Root, sample.Photos, () =>
                    {
                        if (!gate.Wait(TimeSpan.FromSeconds(5))) throw new IOException("等待关闭超时");
                        return sample.Marks;
                    })
                        { ShowActivated = false, ShowInTaskbar = false, WindowState = WindowState.Minimized };
                    window.Show();
                    await exercise(sample, window, gate);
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
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        Assert.IsTrue(worker.Join(TimeSpan.FromSeconds(20)));
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
