using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Windows.Threading;
using System.Windows;
using System.Windows.Controls;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
[DoNotParallelize]
public sealed class RecoveryFeedbackTests
{
    private static IEnumerable<T> Controls<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T control) yield return control;
            foreach (var nested in Controls<T>(child)) yield return nested;
        }
    }

    private static void Click(Window window, string label) => Controls<Button>(window)
        .Single(button => Equals(button.Content, label)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static PhotoTaskStore MissingPhotoTask(TestWorkspace ws)
    {
        var store = new PhotoTaskStore(Path.Combine(ws.Root, "tasks"));
        var now = DateTimeOffset.UtcNow;
        string payload = JsonSerializer.Serialize(new
        {
            Sync = false, Groups = 0, Jpeg = false,
            Settings = Convert.ToBase64String(DevelopRecipe.Encode(new DevelopSettings()))
        });
        store.Save(new("resume", "批量调色导出", Path.Combine(ws.Root, "输出"), payload, now, now,
            [new("missing.dng", Path.Combine(ws.Root, "missing.dng"), 1, 2, "pending")]));
        return store;
    }

    [STATestMethod]
    public void LastRecoveryKeepsSummaryDestinationAndReasonAfterTaskRemoval()
    {
        using var ws = new TestWorkspace();
        var store = MissingPhotoTask(ws);
        // A planned source can disappear after the preflight. Preserve the existing skip report.
        var task = store.LoadPending().Single();
        var missing = task.Items.Single();
        SyntheticDng.Write(missing.FullPath);
        var info = new FileInfo(missing.FullPath);
        store.Save(DevelopExportPlan.FreezeAsync(task with { Items = [missing with { Length = info.Length,
            ModifiedTicks = info.LastWriteTimeUtc.Ticks }] }, new DevelopArchive(ws.DatabasePath), default).GetAwaiter().GetResult());
        File.Delete(missing.FullPath);
        var window = new PhotoTaskRecoveryWindow(store);
        try
        {
            Controls<ListBox>(window).Single(list => list.Items.Count > 0).SelectedIndex = 0;
            Click(window, "继续任务");
            Assert.IsEmpty(store.LoadPending());
            string report = string.Join("\n", Controls<TextBlock>(window).Select(block => block.Text));
            StringAssert.Contains(report, "跳过 1");
            StringAssert.Contains(report, Path.Combine(ws.Root, "输出"));
            var row = Controls<ListBox>(window).SelectMany(list => list.Items.OfType<string>()).Single();
            StringAssert.Contains(row, "missing.dng");
            StringAssert.Contains(row, "已不存在");
        }
        finally { window.Close(); }
    }

    [STATestMethod]
    public void DiscardingLastRecordPreservesFileRetentionNotice()
    {
        using var ws = new TestWorkspace();
        var store = MissingPhotoTask(ws);
        var window = new PhotoTaskRecoveryWindow(store);
        try
        {
            Controls<ListBox>(window).Single(list => list.Items.Count > 0).SelectedIndex = 0;
            Click(window, "放弃任务");
            Assert.IsEmpty(store.LoadPending());
            Assert.IsTrue(Controls<TextBlock>(window).Any(block => block.Text.Contains("不会删除")));
        }
        finally { window.Close(); }
    }

    [STATestMethod]
    public void CancelButtonKeepsUnfinishedTaskSelectedForRetry()
    {
        using var ws = new TestWorkspace();
        var store = MissingPhotoTask(ws);
        var saved = store.LoadPending().Single();
        var item = saved.Items.Single();
        SyntheticDng.Write(item.FullPath);
        var info = new FileInfo(item.FullPath);
        store.Save(saved with { Items = [item with { Length = info.Length, ModifiedTicks = info.LastWriteTimeUtc.Ticks }] });
        RunRecoveryWindow(ws, store, async window =>
        {
            var list = Controls<ListBox>(window).Single(list => list.Items.Count > 0);
            list.SelectedIndex = 0;
            Assert.IsTrue(Controls<TextBlock>(window).Any(b => b.Text.Contains("当前调色") && b.Text.Contains("已完成")));
            Click(window, "按当前调色重建");
            for (int i = 0; i < 500 && !list.IsEnabled; i++) await Task.Delay(10);
            Assert.IsTrue(list.IsEnabled);
            Assert.IsFalse(DevelopExportPlan.IsLegacy(store.LoadPending().Single()));
            Assert.IsFalse(Directory.Exists(saved.OutputDirectory));
            Click(window, "继续任务");
            Assert.IsFalse(list.IsEnabled);
            Click(window, "取消恢复");
            for (int i = 0; i < 500 && !list.IsEnabled; i++) await Task.Delay(10);
            Assert.IsTrue(list.IsEnabled);
            Assert.AreEqual(0, list.SelectedIndex);
            Assert.IsTrue(Controls<Button>(window).Single(b => Equals(b.Content, "继续任务")).IsEnabled);
            Assert.IsTrue(Controls<TextBlock>(window).Any(b => b.Text.Contains("已取消")));
            Assert.HasCount(1, store.LoadPending());
            Click(window, "继续任务");
            for (int i = 0; i < 1000 && !list.IsEnabled; i++) await Task.Delay(10);
            Assert.IsEmpty(store.LoadPending());
            Assert.IsTrue(Controls<TextBlock>(window).Any(b => b.Text.Contains("已保存 1") &&
                b.Text.Contains(saved.OutputDirectory!)));
        });
    }

    [STATestMethod]
    public void OccupiedFrameStaysSelectedAndIdentifiesTheExactTarget()
    {
        using var ws = new TestWorkspace();
        var store = new PhotoTaskStore(Path.Combine(ws.Root, "tasks"));
        var file = FramingTests.Sample(ws);
        string target = ws.CreateFile(Path.Combine("prints", "unrelated.png"));
        string folder = Path.GetDirectoryName(target)!;
        var payload = JsonSerializer.Serialize(new { Jpeg = false, Style = new FrameStyle(), Folder = folder });
        var now = DateTimeOffset.UtcNow;
        store.Save(new("conflict", "批量装裱导出", folder, payload, now, now,
            [new(file.RelativePath, file.FullPath, file.Length, file.ModifiedTicks, "pending", target)]));
        RunRecoveryWindow(ws, store, async window =>
        {
            var list = Controls<ListBox>(window).Single(list => list.Items.Count > 0);
            list.SelectedIndex = 0;
            Click(window, "继续任务");
            for (int i = 0; i < 500 && !list.IsEnabled; i++) await Task.Delay(10);
            Assert.IsTrue(list.IsEnabled);
            Assert.AreEqual(0, list.SelectedIndex);
            Assert.IsTrue(Controls<TextBlock>(window).Any(block => block.Text.Contains("未保存 1")));
            var row = Controls<ListBox>(window).SelectMany(list => list.Items.OfType<string>()).Single();
            StringAssert.Contains(row, "预留输出");
            StringAssert.Contains(row, target);
            Click(window, "放弃任务");
            Assert.IsEmpty(store.LoadPending());
            CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, File.ReadAllBytes(target));
            Assert.AreEqual(0, new ProcessedLibrary(ws.DatabasePath).CountAll());
        });
    }

    private static void RunRecoveryWindow(TestWorkspace ws, PhotoTaskStore store, Func<Window, Task> exercise)
    {
        var frame = new DispatcherFrame();
        Exception? failure = null;
        Dispatcher.CurrentDispatcher.BeginInvoke(async () =>
        {
            var window = new PhotoTaskRecoveryWindow(store, new ProcessedLibrary(ws.DatabasePath),
                new DevelopArchive(Path.Combine(ws.Root, "archive.db")));
            try { await exercise(window); }
            catch (Exception error) { failure = error; }
            finally { window.Close(); frame.Continue = false; }
        });
        Dispatcher.PushFrame(frame);
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
