using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass, DoNotParallelize]
public sealed class CopySpaceTests
{
    [TestMethod]
    public void ImportPreviewDistinguishesSourceFromMissingFilesAndClearsOnInvalidScan() => InWindow(async (sample, window) =>
    {
        sample.Add("day/a.raw", [1, 2, 3]);
        sample.Add("day/b.raw", [4, 5]);
        sample.Workspace.CreateFile("output/day/a.raw", [1, 2, 3]);
        await window.ScanAsync(sample.Card, sample.Output);
        var hint = window.FindName("SpaceHint") as TextBlock;
        Assert.IsNotNull(hint);
        var space = Assert.IsInstanceOfType<CopySpace>(hint.DataContext, window.Summary.Text);
        Assert.AreEqual(5L, space.SourceBytes);
        Assert.AreEqual(2L, space.AdditionalBytes);
        Assert.IsTrue(hint.IsVisible);
        Assert.AreEqual(space.Summary, hint.Text);
        Assert.Contains("源大小 5 字节", hint.Text);
        Assert.Contains("预计新增 2 字节", hint.Text);
        Assert.Contains("目标可用", hint.Text);
        Assert.IsTrue(window.CopyButton.IsEnabled);
        Assert.IsFalse(File.Exists(sample.Target("day/b.raw")));
        await window.ScanAsync(sample.Card, sample.Card);
        Assert.IsNull(hint.DataContext);
        Assert.IsFalse(hint.IsVisible);
    });

    [TestMethod]
    public void ExistingNamesCostNothingAndNewDirectoriesAreNeverCreatedByPreview()
    {
        using var sample = new CardSample();
        sample.Add("day/a.raw", [1, 2, 3]);
        sample.Add("day/b.raw", [1, 2]);
        sample.Add("day/new/sub/c.raw", [5]);
        sample.Add("empty.raw", []);
        sample.Workspace.CreateFile("output/day/a.raw", [0]);
        var plan = sample.Prepare();
        var space = CopySpace.ForImport(plan, default, _ => 2);
        Assert.AreEqual(6L, space.SourceBytes);
        Assert.AreEqual(3L, space.AdditionalBytes);
        Assert.IsTrue(space.Insufficient);
        Assert.Contains("不足", space.Summary);
        Assert.IsFalse(Directory.Exists(sample.Target("day/new")));
        Assert.IsFalse(CopySpace.ForImport(plan, default, _ => 3).Insufficient);
        sample.Workspace.CreateFile("output/day/b.raw");
        Assert.AreEqual(1L, CopySpace.ForImport(plan, default).AdditionalBytes);
    }

    [TestMethod]
    public void UnknownFreeSpaceDoesNotHideTheEstimateOrSwallowCancellation()
    {
        using var sample = new CardSample();
        sample.Add("a.raw");
        var plan = sample.Prepare();
        var space = CopySpace.ForImport(plan, default, _ => throw new IOException());
        Assert.AreEqual(3L, space.AdditionalBytes);
        Assert.IsNull(space.AvailableBytes);
        Assert.IsFalse(space.Insufficient);
        Assert.Contains("未知", space.Summary);
        Assert.Throws<OperationCanceledException>(() => CopySpace.ForImport(plan, new(true)));
        Directory.Move(sample.Output, sample.Output + ".old");
        Directory.CreateDirectory(sample.Output);
        var replaced = CopySpace.ForImport(plan, default, _ => throw new AssertFailedException("Unexpected volume probe"));
        Assert.IsNull(replaced.AdditionalBytes);
        Assert.IsNull(replaced.AvailableBytes);
    }

    [TestMethod]
    public void BlockedAncestorLeavesEstimateUnknownWithoutLosingVolumeSize()
    {
        using var sample = new CardSample();
        sample.Add("day/sub/a.raw");
        sample.Workspace.CreateFile("output/day");
        var space = CopySpace.ForImport(sample.Prepare(), default, _ => 123);
        Assert.IsNull(space.AdditionalBytes);
        Assert.AreEqual(123L, space.AvailableBytes);
        Assert.Contains("预计新增 未知", space.Summary);
    }

    [TestMethod]
    public void RawEstimateExcludesConflictsMissingPairsAndFinishedRows()
    {
        using var sample = new KeptRawSample();
        sample.Pair("day/a", [1, 2]);
        var b = sample.Pair("night/b", [3, 4, 5]);
        sample.Pair("conflict");
        sample.Add("missing.jpg");
        File.WriteAllBytes(Path.Combine(sample.Output, "conflict.NEF"), [0]);
        var plan = sample.Prepare();
        var before = CopySpace.ForRaw(plan, default);
        Assert.AreEqual(5L, before.SourceBytes);
        Assert.AreEqual(5L, before.AdditionalBytes);
        IReadOnlyList<KeptRawResult> results;
        using (File.Open(b.FullPath, FileMode.Open, FileAccess.Read, FileShare.None))
            results = plan.Copy(() => sample.Marks);
        File.Move(Path.Combine(sample.Output, "a.NEF"), Path.Combine(sample.Output, "moved.NEF"));
        var retry = CopySpace.ForRaw(plan, default, results.Where(r => r.Status == KeptRawResultStatus.Copied).Select(r => r.Entry));
        Assert.AreEqual(5L, retry.SourceBytes);
        Assert.AreEqual(3L, retry.AdditionalBytes);
        Assert.Throws<OperationCanceledException>(() => CopySpace.ForRaw(plan, new(true)));
    }

    [TestMethod]
    public void RawHintLabelsThePlannedRawFilesAndShowsExactBytesOnHover() => InWindow(async (_, _) =>
    {
        using var sample = new KeptRawSample();
        var raw = new KeptRawWindow(sample.Root, sample.Photos, () => sample.Marks)
        {
            ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -10000, Width = 660, Height = 470
        };
        try
        {
            raw.Show();
            Assert.AreEqual(Visibility.Collapsed, raw.SpaceHint.Visibility);
            raw.SpaceHint.DataContext = new CopySpace(4096, 2048, 1024);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.AreEqual(Visibility.Visible, raw.SpaceHint.Visibility);
            Assert.Contains("RAW 源大小 4 KiB", raw.SpaceHint.Text);
            Assert.Contains("预计新增 2 KiB", raw.SpaceHint.Text);
            Assert.Contains("空间不足", raw.SpaceHint.Text);
            Assert.Contains($"{2048:N0} 字节", (string)raw.SpaceHint.ToolTip);
        }
        finally { raw.Close(); }
    });

    [TestMethod]
    public void LowSpaceStillAllowsVerificationAndRefreshesOnRetry()
    {
        long free = 0;
        int uiThread = 0;
        InWindow(async (sample, window) =>
        {
            uiThread = Environment.CurrentManagedThreadId;
            sample.Add("a.raw", [1]);
            sample.Add("b.raw", [2, 3]);
            sample.Workspace.CreateFile("output/a.raw", [1]);
            await window.ScanAsync(sample.Card, sample.Output);
            Assert.Contains("不足", window.SpaceHint.Text);
            Assert.Contains("核对", window.Status.Text);
            Assert.IsTrue(window.CopyButton.IsEnabled);
            using (File.Open(Path.Combine(sample.Card, "b.raw"), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                await window.CopyAsync();
                Assert.Contains("已有 1", window.Summary.Text);
                Assert.IsTrue(window.CopyButton.IsEnabled);
                free = 999;
                await window.CopyAsync();
                Assert.Contains("目标可用 999 字节", window.SpaceHint.Text);
                Assert.DoesNotContain("不足", window.SpaceHint.Text);
            }
            await window.CopyAsync();
            Assert.IsTrue(window.ReviewButton.IsEnabled);
            Assert.IsFalse(window.SpaceHint.IsVisible);
        }, _ =>
        {
            Assert.AreNotEqual(uiThread, Environment.CurrentManagedThreadId);
            return free;
        });
    }

    [TestMethod]
    public void CancellingTheSpaceRefreshPreservesTheCopyOutcome()
    {
        var refreshing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var resume = new ManualResetEventSlim();
        int probes = 0;
        InWindow(async (sample, window) =>
        {
            sample.Add("a.raw");
            sample.Workspace.CreateFile("output/a.raw", [5]);
            await window.ScanAsync(sample.Card, sample.Output);
            var copy = window.CopyAsync();
            try
            {
                await refreshing.Task.WaitAsync(TimeSpan.FromSeconds(5));
                window.Close();
            }
            finally { resume.Set(); }
            await copy;
            Assert.Contains("跳过 1", window.Summary.Text);
            Assert.Contains("请勿拔卡", window.Status.Text);
            Assert.IsTrue(window.CopyButton.IsEnabled);
            Assert.IsFalse(window.SpaceHint.IsVisible);
        }, _ =>
        {
            if (++probes == 2)
            {
                refreshing.TrySetResult();
                if (!resume.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
            }
            return 100;
        });
    }

    private static void InWindow(Func<CardSample, CardImportWindow, Task> check, Func<string, long>? available = null)
    {
        Exception? failure = null;
        var worker = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.InvokeAsync(async () =>
            {
                using var sample = new CardSample();
                var window = new CardImportWindow(available) { ShowActivated = false, ShowInTaskbar = false,
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Width = 700, Height = 510 };
                try
                {
                    window.Show();
                    // A fast scan can resume at Normal before WPF attaches the initial text binding.
                    await Dispatcher.Yield(DispatcherPriority.Loaded);
                    await check(sample, window);
                }
                catch (Exception error) { failure = error; }
                finally
                {
                    window.Close();
                    dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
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
