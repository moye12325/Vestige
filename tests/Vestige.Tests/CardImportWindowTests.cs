using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
[DoNotParallelize]
public sealed class CardImportWindowTests
{
    [TestMethod]
    public void EmptySourceScansAndCopiesWithoutOfferingReview()
    {
        Run(async (sample, window) =>
        {
            await window.ScanAsync(sample.Card, sample.Output);
            StringAssert.Contains(window.Summary.Text, "没有可导入文件");
            Assert.IsTrue(window.CopyButton.IsEnabled);
            await window.CopyAsync();
            StringAssert.Contains(window.Summary.Text, "没有可导入文件");
            Assert.IsFalse(window.ReviewButton.IsEnabled);
            Assert.IsNull(window.ReviewDestination);
        });
    }

    [TestMethod]
    public void ReviewOfferedOnlyAfterFullVerificationAndWorksAfterSimulatedRemoval()
    {
        Run(async (sample, window) =>
        {
            sample.Add("day/a.jpg");
            sample.Add("day/a.NEF");
            var obstacle = sample.Workspace.CreateFile("output/day/a.jpg", [6, 6, 6]);
            Assert.IsFalse(window.CopyButton.IsEnabled);
            await window.ScanAsync(sample.Card, sample.Output);
            Assert.IsFalse(File.Exists(sample.Target("day/a.NEF")));
            Assert.IsFalse(window.ReviewButton.IsEnabled);
            Assert.IsTrue(window.CopyButton.IsEnabled);
            await window.CopyAsync();
            Assert.IsFalse(window.ReviewButton.IsEnabled);
            StringAssert.Contains(window.Summary.Text, "成功 0");
            StringAssert.Contains(window.Summary.Text, "跳过 2");
            StringAssert.Contains(window.Summary.Text, "失败 0");
            StringAssert.Contains(window.Summary.Text, "未处理 0");
            StringAssert.Contains(window.Summary.Text, sample.Output);
            StringAssert.Contains(window.CopyButton.Content.ToString()!, "重试");
            Assert.IsFalse(File.Exists(sample.Target("day/a.NEF")), "同组 JPG 内容不一致时不能发布 RAW。");
            CollectionAssert.AreEqual(new byte[] { 6, 6, 6 }, File.ReadAllBytes(obstacle));
            File.Move(obstacle, obstacle + ".saved");
            await window.CopyAsync();
            StringAssert.Contains(window.Summary.Text, "已核对 2");
            Assert.IsTrue(window.ReviewButton.IsEnabled);
            Assert.IsNull(window.ReviewDestination);
            Directory.Move(sample.Card, sample.Card + ".removed");
            window.ReviewButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.AreEqual(sample.Output, window.ReviewDestination);
            Assert.AreEqual("a.jpg", FolderCatalog.Read(window.ReviewDestination!, default).Single().Name);
            Assert.HasCount(2, FolderCatalog.Read(window.ReviewDestination!, default, includeRaw: true));
        });
    }

    [TestMethod]
    public void CloseDuringCopyCancelsAndAllowsRetryAndRescanClearsPreviousSuccess()
    {
        Run(async (sample, window) =>
        {
            sample.Add("a.raw", new byte[4000000]);
            await window.ScanAsync(sample.Card, sample.Output);
            var operation = window.CopyAsync();
            window.Close();
            await operation;
            Assert.IsTrue(window.IsVisible);
            Assert.IsTrue(window.CopyButton.IsEnabled);
            Assert.IsFalse(window.ReviewButton.IsEnabled);
            StringAssert.Contains(window.Summary.Text, "取消");
            StringAssert.Contains(window.Summary.Text, "未处理 1");
            StringAssert.Contains(window.Summary.Text, sample.Output);
            StringAssert.Contains(window.Summary.Text, "失败 0");
            StringAssert.Contains(window.CopyButton.Content.ToString()!, "重试");
            Assert.IsEmpty(Directory.GetFiles(sample.Output, "*.tmp"));
            await window.CopyAsync();
            Assert.IsTrue(window.ReviewButton.IsEnabled);
            StringAssert.Contains(window.Summary.Text, "成功 1");
            StringAssert.Contains(window.Summary.Text, sample.Output);
            await window.CopyAsync();
            StringAssert.Contains(window.Summary.Text, "新复制 0");
            StringAssert.Contains(window.Summary.Text, "已有 1");
            StringAssert.Contains(window.Summary.Text, "未处理 0");
            await window.ScanAsync(sample.Card, sample.Card);
            Assert.IsFalse(window.ReviewButton.IsEnabled);
            Assert.IsFalse(window.CopyButton.IsEnabled);
            Assert.IsNull(window.ReviewDestination);
        });
    }

    [TestMethod]
    public void ReviewRejectsReplacedDestinationWithoutConsultingTheCard()
    {
        Run(async (sample, window) =>
        {
            sample.Add("a.jpg");
            await window.ScanAsync(sample.Card, sample.Output);
            await window.CopyAsync();
            Assert.IsTrue(window.ReviewButton.IsEnabled);
            Directory.Move(sample.Card, sample.Card + ".removed");
            Directory.Move(sample.Output, sample.Output + ".previous");
            Directory.CreateDirectory(sample.Output);
            window.ReviewButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.IsNull(window.ReviewDestination);
            Assert.IsFalse(window.ReviewButton.IsEnabled);
            Assert.IsTrue(window.IsVisible);
        });
    }

    private static void Run(Func<CardSample, CardImportWindow, Task> exercise)
    {
        Exception? failure = null;
        var worker = new Thread(() =>
        {
            Dispatcher.CurrentDispatcher.InvokeAsync(async () =>
            {
                CardImportWindow? window = null;
                try
                {
                    using var sample = new CardSample();
                    window = new CardImportWindow
                    {
                        ShowActivated = false, ShowInTaskbar = false, WindowState = WindowState.Minimized
                    };
                    window.Show();
                    await exercise(sample, window);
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
