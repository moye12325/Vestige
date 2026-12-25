using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass, DoNotParallelize]
public sealed class ReviewScopeTests
{
    [STATestMethod]
    public void FilteredChecksIncludeOtherPagesAndHiddenItemsButUndoOnlyActualChanges()
    {
        WithReview((window, store, root, files) =>
        {
            Click(window.KeepButton);
            Check(window, 0);
            Check(window, 1);
            Click(window.NextButton);
            Check(window, 1); // DSC_07 stays outside the first page after DSC_00 is filtered out.
            window.FilterPicker.SelectedIndex = (int)ReviewFilter.Pending;
            StringAssert.Contains(window.CheckedCount.Text, "已勾选 3 张");
            StringAssert.Contains(window.FocusLabel.Text, "其他页 1 张");
            StringAssert.Contains(window.FocusLabel.Text, "筛选外 1 张");
            StringAssert.Contains(window.FocusLabel.Text, "焦点：DSC_01.jpg");

            Click(window.KeepButton);
            StringAssert.Contains(window.ReviewMessage.Text, "已将 2 张");
            StringAssert.Contains(window.ReviewMessage.Text, "另有 1 张");
            StringAssert.Contains(window.FocusLabel.Text, "筛选外 3 张");
            CollectionAssert.AreEquivalent(new[] { files[0], files[1], files[7] }, store.Load(root).Decisions.Keys.ToArray());
            Click(window.KeepButton);
            StringAssert.Contains(window.ReviewMessage.Text, "所选 3 张");
            StringAssert.Contains(window.ReviewMessage.Text, "无需更改");
            Click(window.UndoButton);
            StringAssert.Contains(window.ReviewMessage.Text, "已撤销");
            StringAssert.Contains(window.ReviewMessage.Text, "2 张");
            Assert.AreEqual(Decision.Kept, store.Load(root).Decisions.Single().Value);
            Assert.AreEqual(files[0], store.Load(root).Decisions.Single().Key);
            StringAssert.Contains(window.FocusLabel.Text, "筛选外 1 张");
            Click(window.ClearChecksButton);
            Assert.AreEqual("范围：当前照片", window.CheckedCount.Text);
            Assert.DoesNotContain("不在本页", window.FocusLabel.Text);
        });
    }

    [STATestMethod]
    public void AllCheckedAcrossOverlappingTailPageAreMarkedAndUndoneOnce()
    {
        WithReview((window, store, root, files) =>
        {
            do
            {
                for (int i = 0; i < window.PhotoGrid.Items.Count; i++)
                    Check(window, i);
                if (!window.NextButton.IsEnabled)
                    break;
                Click(window.NextButton);
            } while (true);
            StringAssert.Contains(window.CheckedCount.Text, "已勾选 14 张");
            StringAssert.Contains(window.FocusLabel.Text, "其他页 9 张");
            Click(window.RejectButton);
            StringAssert.Contains(window.ReviewMessage.Text, "已将 14 张");
            var decisions = store.Load(root).Decisions;
            CollectionAssert.AreEquivalent(files, decisions.Keys.ToArray());
            Assert.IsTrue(decisions.Values.All(value => value == Decision.Rejected));
            Click(window.UndoButton);
            Assert.IsEmpty(store.Load(root).Decisions);
            Assert.IsFalse(window.UndoButton.IsEnabled);
        });
    }

    [STATestMethod]
    public void ConcurrentChangeRollsBackBatchAndDoesNotCreateUndo()
    {
        WithReview((window, store, root, files) =>
        {
            Check(window, 0);
            Click(window.NextButton);
            Check(window, 1);
            Assert.IsTrue(store.SaveDecisions(root, [new(files[7], Decision.Pending, Decision.Rejected)]));
            Click(window.KeepButton);
            StringAssert.Contains(window.ReviewMessage.Text, "另一窗口");
            Assert.IsFalse(window.UndoButton.IsEnabled);
            Assert.AreEqual(0, window.ReviewProgress.Value);
            Assert.AreEqual(new KeyValuePair<PhotoIdentity, Decision>(files[7], Decision.Rejected), store.Load(root).Decisions.Single());
        });
    }

    [STATestMethod]
    public void LastMatchingMarkOffersRecoveryButEmptyDirectoryDoesNot()
    {
        WithReview((window, store, root, files) =>
        {
            var showAll = window.FindName("ShowAllButton") as Button;
            Assert.IsNotNull(showAll);
            Assert.AreEqual(Visibility.Collapsed, showAll.Visibility);
            Click(window.KeepButton);
            window.FilterPicker.SelectedIndex = (int)ReviewFilter.Kept;
            Click(window.PendingButton);
            Assert.AreEqual(Visibility.Visible, showAll.Visibility);
            Assert.AreEqual(0, window.PhotoGrid.Items.Count);
            Click(window.UndoButton);
            Assert.AreEqual(Visibility.Collapsed, showAll.Visibility);
            Assert.AreEqual(1, window.PhotoGrid.Items.Count);
            window.FilterPicker.SelectedIndex = (int)ReviewFilter.Rejected;
            Assert.AreEqual(Visibility.Visible, showAll.Visibility);
            Invoke(window, "StartReview", root, Array.Empty<PhotoFile>(), store.Load(root), null, Stopwatch.StartNew());
            Assert.AreEqual(Visibility.Collapsed, showAll.Visibility);
        });
    }

    [STATestMethod]
    public void NextActionTracksCurrentDecisionAndRealEditorTargetRatherThanGlobalProgress()
    {
        WithReview((window, store, root, files) =>
        {
            StringAssert.Contains(window.NextAction.Text, "P 保留");
            Click(window.KeepButton);
            // Auto-advance lands on a pending photo; the previous decision is not a reason to edit this one.
            StringAssert.Contains(window.FocusLabel.Text, "DSC_01.jpg");
            StringAssert.Contains(window.NextAction.Text, "P 保留");
            window.PhotoGrid.SelectedIndex = 0;
            StringAssert.Contains(window.NextAction.Text, "调色");
            StringAssert.Contains(window.NextAction.Text, "装裱");
            StringAssert.Contains(window.NextAction.Text, "Ctrl+S");
            Check(window, 0);
            window.FilterPicker.SelectedIndex = (int)ReviewFilter.Pending;
            StringAssert.Contains(window.FocusLabel.Text, "DSC_01.jpg");
            StringAssert.Contains(window.NextAction.Text, "勾选");
            StringAssert.Contains(window.NextAction.Text, "DSC_00.jpg");
            StringAssert.Contains(window.DevelopButton.Header.ToString()!, "DSC__00.jpg");
            Check(window, 0);
            StringAssert.Contains(window.NextAction.Text, "C 对比");
            Assert.IsFalse(window.DevelopToolbarButton.IsEnabled);
            Check(window, 1);
            StringAssert.Contains(window.NextAction.Text, "批量标记");
            Click(window.ClearChecksButton);
            StringAssert.Contains(window.NextAction.Text, "P 保留");
            Click(window.RejectButton);
            window.FilterPicker.SelectedIndex = (int)ReviewFilter.Rejected;
            StringAssert.Contains(window.NextAction.Text, "复查淘汰项");
        });
    }

    [STATestMethod]
    public void ReviewShortcutGuideIsVisibleWithGridAndDoesNotInviteMarkingEmptyResults()
    {
        WithReview((window, store, root, files) =>
        {
            var guide = window.FindName("ReviewShortcuts") as TextBlock;
            Assert.IsNotNull(guide);
            Assert.IsTrue(guide.IsVisible);
            foreach (string key in new[] { "方向键", "空格", "Enter", "C", "Ctrl+Z", "Page Up", "Page Down" })
                StringAssert.Contains(guide.Text, key);
            window.FilterPicker.SelectedIndex = (int)ReviewFilter.Kept;
            Assert.IsFalse(guide.IsVisible);
            Click(window.ShowAllButton);
            Assert.IsTrue(guide.IsVisible);
        });
    }


    private static void WithReview(Action<MainWindow, ReviewStore, string, PhotoIdentity[]> test)
    {
        using var workspace = new TestWorkspace();
        var photos = Enumerable.Range(0, 14).Select(i => FramingTests.Sample(workspace, $"DSC_{i:00}.jpg")).ToArray();
        var store = new ReviewStore(workspace.DatabasePath);
        var window = new MainWindow(null, store) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
        try
        {
            window.Dispatcher.Invoke(() =>
            {
                window.Show();
                Invoke(window, "StartReview", workspace.Root, photos, store.Load(workspace.Root), null, Stopwatch.StartNew());
                test(window, store, workspace.Root, photos.Select(PhotoIdentity.From).ToArray());
            });
        }
        finally
        {
            window.Close();
        }
    }

    private static void Check(MainWindow window, int index) => Invoke(window, "OnReviewCheckChanged",
        new CheckBox { DataContext = window.PhotoGrid.Items[index], IsChecked = true }, new RoutedEventArgs());

    private static void Click(Button button)
    {
        Assert.IsTrue(button.IsEnabled, button.Name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static void Invoke(object target, string name, params object?[] args) =>
        target.GetType().GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(target, args);
}
