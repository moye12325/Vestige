using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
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
    [DataRow(false)]
    [DataRow(true)]
    public void RawToggleReplansThreeDistinctDngTargets(bool space)
    {
        RunWindow(async (sample, window, gate) =>
        {
            using var fixture = new TestWorkspace();
            string seed = fixture.CreateFile("input.dng");
            SyntheticDng.Write(seed);
            var expected = new Dictionary<string, byte[]>();
            foreach (var stem in new[] { "DCIM/100CAM/0001", "DCIM/101CAM/0001", "DCIM/101CAM/0002" })
            {
                bool paired = stem.EndsWith("0001", StringComparison.Ordinal);
                if (paired) sample.Add(stem + ".jpg");
                byte[] bytes = File.ReadAllBytes(seed);
                bytes[^2] = (byte)expected.Count;
                var raw = sample.Add(stem + ".DNG", paired ? Decision.Pending : Decision.Kept, bytes);
                expected.Add(raw.RelativePath, SHA256.HashData(bytes));
            }
            await window.ReviewAsync(sample.Output);
            void CheckPlan(int ready, int conflicts)
            {
                StringAssert.Contains(window.Summary.Text, $"待复制 {ready}");
                StringAssert.Contains(window.Summary.Text, $"冲突 {conflicts}");
                Assert.AreEqual(ready > 0, window.ConfirmButton.IsEnabled);
            }
            CheckPlan(1, 2);
            foreach (bool preserve in new[] { true, false, true })
            {
                var refreshed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                void Enabled(object sender, DependencyPropertyChangedEventArgs e)
                {
                    if (e.NewValue is true) refreshed.TrySetResult();
                }
                window.PreserveFolders.IsEnabledChanged += Enabled;
                gate.Reset();
                try
                {
                    RawToggleInput.Toggle(window.PreserveFolders, space);
                    Assert.IsFalse(window.ConfirmButton.IsEnabled);
                    Assert.IsFalse(window.PreserveFolders.IsEnabled);
                    await window.CopyAsync();
                }
                finally { gate.Set(); }
                await refreshed.Task.WaitAsync(TimeSpan.FromSeconds(5));
                window.PreserveFolders.IsEnabledChanged -= Enabled;
                CheckPlan(preserve ? 3 : 1, preserve ? 0 : 2);
            }
            Assert.IsEmpty(Directory.GetFileSystemEntries(sample.Output));
            await window.CopyAsync();
            Assert.HasCount(3, Directory.GetFiles(sample.Output, "*", SearchOption.AllDirectories));
            foreach (var (relative, digest) in expected)
                foreach (string folder in new[] { sample.Root, sample.Output })
                    CollectionAssert.AreEqual(digest, SHA256.HashData(File.ReadAllBytes(Path.Join(folder, relative))));
            await window.ReviewAsync(sample.Output);
            CheckPlan(0, 3);
        }, seed: false);
    }

    [TestMethod]
    public void SwitchingFolderLayoutRechecksTargetsBeforeEnablingCopy()
    {
        RunWindow(async (sample, window, gate) =>
        {
            sample.Pair("one/same", [1]);
            sample.Pair("two/same", [2]);
            await window.ReviewAsync(sample.Output);
            Assert.AreEqual("确认复制 1 份", window.ConfirmButton.Content);

            var refreshed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.PreserveFolders.IsEnabledChanged += (_, e) =>
            {
                if (e.NewValue is true) refreshed.TrySetResult();
            };
            gate.Reset();
            try
            {
                RawToggleInput.Toggle(window.PreserveFolders, space: false);
                Assert.IsFalse(window.ConfirmButton.IsEnabled);
                Assert.IsFalse(window.PreserveFolders.IsEnabled);
                window.PreserveFolders.IsChecked = false;
                Assert.IsTrue(window.PreserveFolders.IsChecked);
            }
            finally { gate.Set(); }
            await refreshed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.IsTrue(window.ConfirmButton.IsEnabled);
            Assert.AreEqual("确认复制 3 份", window.ConfirmButton.Content);
            var first = Path.Combine(sample.Output, "one", "same.NEF");
            var second = Path.Combine(sample.Output, "two", "same.NEF");
            StringAssert.Contains(window.FileList.Text, first);
            StringAssert.Contains(window.FileList.Text, second);
            Assert.IsEmpty(Directory.GetFileSystemEntries(sample.Output));

            await window.CopyAsync();
            Assert.IsFalse(window.ConfirmButton.IsEnabled);
            CollectionAssert.AreEqual(new byte[] { 1 }, File.ReadAllBytes(first));
            CollectionAssert.AreEqual(new byte[] { 2 }, File.ReadAllBytes(second));
            Assert.IsFalse(File.Exists(Path.Combine(sample.Output, "same.NEF")));
        });
    }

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
    public void CancellingLayoutChangeDoesNotRestoreTheFlatCopyPlan()
    {
        RunWindow(async (sample, window, gate) =>
        {
            await window.ReviewAsync(sample.Output);
            Assert.IsTrue(window.ConfirmButton.IsEnabled);
            var refreshed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.PreserveFolders.IsEnabledChanged += (_, e) =>
            {
                if (e.NewValue is true) refreshed.TrySetResult();
            };
            gate.Reset();
            try
            {
                RawToggleInput.Toggle(window.PreserveFolders, space: false);
                window.Close();
            }
            finally { gate.Set(); }
            await refreshed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            StringAssert.Contains(window.Summary.Text, "取消");
            Assert.IsFalse(window.ConfirmButton.IsEnabled);
            await window.CopyAsync();
            Assert.IsEmpty(Directory.GetFileSystemEntries(sample.Output));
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

    private static void RunWindow(Func<KeptRawSample, KeptRawWindow, ManualResetEventSlim, Task> exercise, bool seed = true)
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
                    if (seed)
                    {
                        sample.Pair("a");
                        sample.Add("missing.jpg");
                    }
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
