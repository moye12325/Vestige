using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass, DoNotParallelize]
public sealed class UxAuditFixesTests
{
    private static void Invoke(object target, string method, params object?[] args) =>
        target.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(target, args);

    private static PhotoFile? SelectedFile(MainWindow window) =>
        window.PhotoGrid.SelectedItem?.GetType().GetProperty("File")?.GetValue(window.PhotoGrid.SelectedItem) as PhotoFile;

    private static double Luminance(Brush? brush)
    {
        if (brush is not SolidColorBrush solid) return -1;
        Color c = solid.Color;
        return 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B;
    }

    private static T? FindVisualChild<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) return match;
            var nested = FindVisualChild<T>(child);
            if (nested is not null) return nested;
        }
        return null;
    }

    [TestMethod]
    public void GridSingleMarkAutoAdvancesAcrossPagesFiltersAndUndo() =>
        ReviewUiTests.WithReview(async (window, workspace) =>
        {
            var photos = Enumerable.Range(0, 8).Select(i => FramingTests.Sample(workspace, $"DSC_{i:00}.jpg")).ToArray();
            Assert.IsInstanceOfType<DispatcherSynchronizationContext>(SynchronizationContext.Current);
            Invoke(window, "StartReview", workspace.Root, photos, new ReviewSnapshot(null, new()), null, Stopwatch.StartNew());
            Assert.AreEqual("DSC_00.jpg", SelectedFile(window)?.Name);

            // Button click on single unmarked photo advances to next pending photo.
            window.KeepButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.AreEqual("DSC_01.jpg", SelectedFile(window)?.Name);

            // Keyboard P on single photo advances as well.
            var keyP = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), Environment.TickCount, Key.P)
            {
                RoutedEvent = UIElement.PreviewKeyDownEvent
            };
            window.PhotoGrid.RaiseEvent(keyP);
            Assert.AreEqual("DSC_02.jpg", SelectedFile(window)?.Name);

            // Undo restores focus back to the undone single photo.
            Invoke(window, "UndoMark");
            Assert.AreEqual("DSC_01.jpg", SelectedFile(window)?.Name);

            // Marking an already-Kept photo does not jump unexpectedly.
            window.PhotoGrid.SelectedIndex = 0;
            window.KeepButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.AreEqual("DSC_00.jpg", SelectedFile(window)?.Name);

            // Advance across page boundary (2x3 = 6 per page): mark index 5 -> lands on page 2 index 0 (DSC_06.jpg).
            window.PhotoGrid.SelectedIndex = 5;
            window.KeepButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.AreEqual("DSC_06.jpg", SelectedFile(window)?.Name);

            // Last photo stays on last photo.
            window.PhotoGrid.SelectedIndex = window.PhotoGrid.Items.Count - 1; // DSC_07.jpg
            Assert.AreEqual("DSC_07.jpg", SelectedFile(window)?.Name);
            window.RejectButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.AreEqual("DSC_07.jpg", SelectedFile(window)?.Name);

            // Checked multi-select does NOT auto-jump focus.
            window.PhotoGrid.SelectedIndex = window.PhotoGrid.Items.Count - 2; // DSC_06.jpg
            var tile0 = window.PhotoGrid.Items[window.PhotoGrid.Items.Count - 2];
            var tile1 = window.PhotoGrid.Items[window.PhotoGrid.Items.Count - 1];
            Invoke(window, "SetTileChecked", tile0, true);
            Invoke(window, "SetTileChecked", tile1, true);
            Invoke(window, "UpdateReviewControls");
            window.PendingButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.AreEqual("DSC_06.jpg", SelectedFile(window)?.Name);

            // Clear checks and test filtered view (Pending): marking removes item and lands on next visible item.
            window.ClearChecksButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.FilterPicker.SelectedIndex = (int)ReviewFilter.Pending;
            string firstPending = SelectedFile(window)!.Name;
            string secondPending = ((PhotoFile)window.PhotoGrid.Items[1].GetType().GetProperty("File")!.GetValue(window.PhotoGrid.Items[1])!).Name;
            window.KeepButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.AreEqual(secondPending, SelectedFile(window)?.Name);
            Assert.AreNotEqual(firstPending, SelectedFile(window)?.Name);

            // Save failure (simulated via stale activeReviewFolder = null) does not move focus.
            typeof(MainWindow).GetField("activeReviewFolder", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(window, null);
            string beforeFail = SelectedFile(window)!.Name;
            Invoke(window, "Mark", Decision.Rejected, null);
            Assert.AreEqual(beforeFail, SelectedFile(window)?.Name);

            var request = typeof(MainWindow).GetField("pageRequest", BindingFlags.NonPublic | BindingFlags.Instance)!;
            await ReviewUiTests.Until(() => request.GetValue(window) == null);
            Assert.DoesNotContain("预览", window.PageStatus.Text);
            foreach (var tile in window.PhotoGrid.Items)
                Assert.IsNotNull(tile.GetType().GetProperty("Image")!.GetValue(tile));
        }, atMinimumSize: true);

    [STATestMethod]
    public void PreviewPaneHighlightsActiveDecisionAndCompareBadge()
    {
        var pane = new PreviewPane();
        pane.SetDecision(Decision.Kept);
        Assert.AreEqual("✓ 保留", pane.DecisionText.Text);
        Assert.AreNotEqual(Brushes.Transparent, pane.KeepDecisionButton.BorderBrush);
        Assert.AreEqual(Brushes.Transparent, pane.RejectDecisionButton.BorderBrush);

        pane.SetDecision(Decision.Rejected);
        Assert.AreEqual("× 淘汰", pane.DecisionText.Text);
        Assert.AreNotEqual(Brushes.Transparent, pane.RejectDecisionButton.BorderBrush);
        Assert.AreEqual(Brushes.Transparent, pane.KeepDecisionButton.BorderBrush);

        pane.SetActive(true, compareMode: false);
        Assert.AreEqual(Visibility.Collapsed, pane.ActiveBadge.Visibility);
        pane.SetActive(true, compareMode: true);
        Assert.AreEqual(Visibility.Visible, pane.ActiveBadge.Visibility);
        pane.SetActive(false, compareMode: true);
        Assert.AreEqual(Visibility.Collapsed, pane.ActiveBadge.Visibility);
    }

    [STATestMethod]
    public void DevelopBatchWindowPreservesUnderscoresAndShowsExportWithoutScroll()
    {
        using var workspace = new TestWorkspace();
        var source = FramingTests.Sample(workspace, "DSC_0001.jpg");
        var target = FramingTests.Sample(workspace, "IMG_2026_0002.jpg");
        var archive = new DevelopArchive(workspace.DatabasePath);
        var window = new DevelopBatchWindow(archive, source, new DevelopSettings(), [source, target], _ => null)
        {
            ShowActivated = false,
            ShowInTaskbar = false,
            Opacity = 0
        };
        try
        {
            window.Show();
            window.UpdateLayout();
            var container = (ListBoxItem)window.Targets.ItemContainerGenerator.ContainerFromIndex(0);
            Assert.IsNotNull(container);
            var textBlock = FindVisualChild<TextBlock>(container);
            Assert.IsNotNull(textBlock);
            Assert.AreEqual("IMG_2026_0002.jpg", textBlock.Text);
            Assert.AreEqual(target.FullPath, container.ToolTip, "The selectable row must expose the actual input, not its non-interactive checkbox.");
            Assert.AreEqual(source.FullPath, window.SourceLabel.ToolTip);
            Assert.AreEqual(source.FullPath, window.IncludeSource.ToolTip);

            // Default window size must show Export button inside the right ScrollViewer without scrolling.
            var scroll = FindVisualChild<ScrollViewer>(window.Inputs);
            Assert.IsNotNull(scroll);
            Assert.AreEqual(0d, scroll.ScrollableHeight, 1.0, "Default DevelopBatchWindow height should fit Export without vertical scrolling.");
        }
        finally
        {
            window.Close();
        }
    }

    [STATestMethod]
    public void ProcessedLibraryWindowSelectionEmptyStatesCleanMissingAndEscape()
    {
        using var workspace = new TestWorkspace();
        var lib = new ProcessedLibrary(Path.Combine(workspace.Root, "processed.db"));
        var settings = new ProcessedLibrarySettings(Path.Combine(workspace.Root, "settings.json"), Path.Combine(workspace.Root, "out"));
        var existing = FramingTests.Sample(workspace, "kept.jpg");
        string missingOutput = Path.Combine(workspace.Root, "deleted-output.png");
        lib.Register(existing.FullPath, existing.FullPath, existing.FullPath, ProcessedKind.Develop);
        lib.Register(existing.FullPath, existing.FullPath, missingOutput, ProcessedKind.Frame);

        var window = new ProcessedLibraryWindow(lib, settings)
        {
            ShowActivated = false,
            ShowInTaskbar = false,
            Opacity = 0
        };
        try
        {
            window.Show();
            Assert.IsFalse(window.OpenSourceButton.IsEnabled);
            Assert.IsFalse(window.RevealOutputButton.IsEnabled);
            Assert.AreEqual(Visibility.Visible, window.CleanMissingButton.Visibility);
            Assert.AreEqual(2, window.Outputs.Items.Count);

            // Search with no matches distinguishes from empty library.
            window.SearchBox.Text = "nonexistent-keyword-xyz";
            Assert.AreEqual(Visibility.Visible, window.EmptyLabel.Visibility);
            StringAssert.Contains(window.EmptyLabel.Text, "没有找到匹配");
            Assert.AreEqual(Visibility.Collapsed, window.SearchPlaceholder.Visibility);

            // Clear search, select a row, verify action buttons enable.
            window.SearchBox.Text = "";
            window.Outputs.SelectedIndex = 0;
            Assert.IsTrue(window.OpenSourceButton.IsEnabled);
            Assert.IsTrue(window.RevealOutputButton.IsEnabled);

            // Clean missing removes only the missing entry.
            window.CleanMissingButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.AreEqual(1, window.Outputs.Items.Count);
            Assert.AreEqual(Visibility.Collapsed, window.CleanMissingButton.Visibility);

            // Escape closes window.
            var esc = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), Environment.TickCount, Key.Escape)
            {
                RoutedEvent = UIElement.PreviewKeyDownEvent
            };
            window.RaiseEvent(esc);
            Assert.IsTrue(esc.Handled);
        }
        finally
        {
            if (window.IsLoaded) window.Close();
        }
    }

    [STATestMethod]
    public void DarkThemeContrastAndSecondaryDialogsAreConsistent()
    {
        using var workspace = new TestWorkspace();
        var photo = FramingTests.Sample(workspace, "sample.jpg");
        var dev = new DevelopWindow(photo, [photo], new DevelopArchive(workspace.DatabasePath))
        {
            ShowActivated = false, ShowInTaskbar = false, Opacity = 0
        };
        var card = new CardImportWindow() { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
        var kept = new KeptRawWindow(workspace.Root, [photo], () => new ReviewSnapshot(null, new())) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
        var ps = new PhotoshopWindow(photo, new PhotoshopSettings(Path.Combine(workspace.Root, "ps.json")), new PhotoshopLauncher()) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
        var rej = new RejectedFilesWindow(RejectedReviewOperation.Prepare(workspace.Root, [photo], new ReviewSnapshot(null, new()))) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
        var rec = new PhotoTaskRecoveryWindow(new PhotoTaskStore(Path.Combine(workspace.Root, "tasks"))) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
        var brand = new BrandLogoWindow("Sony", new BrandLogoCache(Path.Combine(workspace.Root, "logos"))) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
        var sig = new SignatureWindow() { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
        Window[] dialogs = [card, kept, ps, rej, rec, brand, sig];
        try
        {
            Assert.IsGreaterThan(180d, Luminance(dev.JpegOutput.Foreground), "DevelopWindow JpegOutput must use bright readable foreground.");
            Assert.IsNotNull(rec.Icon, "PhotoTaskRecoveryWindow must have application icon.");
            brand.Show();
            brand.UpdateLayout();
            var brandText = FindVisualChild<TextBlock>(brand.Brands);
            Assert.AreEqual("Sony", brandText?.Text, "BrandLogoWindow ComboBox must render brand name rather than record ToString().");
            foreach (var w in dialogs)
            {
                Assert.IsTrue(Luminance(w.Background) is >= 0 and < 60, $"{w.GetType().Name} should use dark Studio background.");
                Assert.IsGreaterThan(180d, Luminance(w.Foreground), $"{w.GetType().Name} should use light readable foreground.");
            }
        }
        finally
        {
            dev.Close();
            foreach (var w in dialogs) w.Close();
        }
    }

    [TestMethod]
    public void UserErrorFormatsFriendlyChineseMessages()
    {
        Assert.AreEqual("请选择本地 RAW 文件。", UserError.Format(new ArgumentException("请选择本地 RAW 文件。", "path")));
        string missing = UserError.Format(new FileNotFoundException("Could not find file 'C:\\a\\photo.jpg'.", "C:\\a\\photo.jpg"));
        StringAssert.Contains(missing, "找不到指定文件");
        StringAssert.Contains(missing, "photo.jpg");
        Assert.IsFalse(missing.Contains("Could not find", StringComparison.OrdinalIgnoreCase));

        string dirMissing = UserError.Format(new DirectoryNotFoundException("Could not find a part of the path 'D:\\x'."));
        StringAssert.Contains(dirMissing, "找不到指定目录");

        string denied = UserError.Format(new UnauthorizedAccessException("Access to the path 'D:\\x' is denied."));
        StringAssert.Contains(denied, "没有访问");

        string customChinese = UserError.Format(new FileNotFoundException("记录的路径当前不可用。若文件已移动，请检查成片目录。", "D:\\x"));
        Assert.AreEqual("记录的路径当前不可用。若文件已移动，请检查成片目录。", customChinese);
    }
}
