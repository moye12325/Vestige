using System.IO;
using System.Windows;
using Microsoft.Win32;
using Vestige.Library;
using Vestige.Imaging;

namespace Vestige;

public partial class MainWindow
{
    private bool showingPhotoshop;

    private bool CanOpenEditor => !showingPhotoshop && !recycling && scanRequest == null;
    private bool MultipleGridChecks => previewTile == null && checkedPhotos.Count > 1;
    private PhotoFile? EditorTarget => !CanOpenEditor || MultipleGridChecks ? null :
        PhotoSelection.Single(CurrentTile?.File, checkedPhotos.Count == 0 ? [] : allPhotos.Where(file => checkedPhotos.Contains(PhotoIdentity.From(file))),
            previewTile?.File, rightPreviewTile?.File,
            activePreview == null ? null : ReferenceEquals(activePreview, RightPreview));

    private void UpdatePhotoshopControls()
    {
        var target = EditorTarget;
        bool multi = MultipleGridChecks;
        bool hidden = HiddenGridChecks;
        bool supported = multi && checkedPhotos.All(id => PhotoSelection.CanDevelopPath(id.Path));
        UpdateWorkflowHint(target, supported);
        // Workspace is disabled underneath the preview; use the active target, not inherited IsEnabled.
        bool canDevelop = !hidden && PhotoSelection.CanDevelop(target);
        bool canSend = !hidden && PhotoshopHandoff.JpegTarget(target) != null;
        PhotoshopButton.IsEnabled = PreviewPhotoshopButton.IsEnabled = canSend;
        DevelopToolbarButton.IsEnabled = DevelopButton.IsEnabled = canDevelop || (CanOpenEditor && !hidden && supported);
        PreviewDevelopButton.IsEnabled = canDevelop;
        PreviewRawDevelopButton.IsEnabled = RawDevelopToolbarButton.IsEnabled = canDevelop;
        string input = target?.RelativePath.Replace("_", "__") ?? Ui.Text("请选择一张照片");
        DevelopButton.Header = multi ? Ui.Format($"调色 · 已勾选 {checkedPhotos.Count:N0} 张") : Ui.Format($"调色 · {input}");
        string pairing = target is null ? "" : rawPairs.Describe(target);
        PreviewDevelopButton.ToolTip = canDevelop ? target!.FullPath : Ui.Text("请只选择一张 JPEG 或 RAW");
        DevelopToolbarButton.ToolTip = hidden ? NextAction.Text : !multi ? PreviewDevelopButton.ToolTip :
            supported ? Ui.Format($"按网格顺序，只打开勾选的 {checkedPhotos.Count:N0} 张") :
            Ui.Text("部分勾选不支持调色，请只勾选 JPEG 或 RAW。");
        RawDevelopToolbarButton.Header = target == null ? Ui.Text("调色 RAW 原片") :
            Ui.Format($"调色 RAW 原片 · {input} · {pairing.Replace("_", "__")}");
        string sourceHint = Ui.Format($"{target?.FullPath}\n扫描提示：{pairing}");
        PreviewRawDevelopButton.ToolTip = canDevelop
            ? Ui.Format($"{sourceHint}\n从 JPEG 打开时会重新核对 RAW 配对。") : Ui.Text("请只选择一张 JPEG 或 RAW");
        PreviewPhotoshopButton.ToolTip = canSend
            ? Ui.Format($"{sourceHint}\n在确认窗口选择实际交接文件。") : Ui.Text("请只选择一张 JPEG");
        PhotoshopButton.Header = Ui.Format($"用 Photoshop 打开 · {input}");
        int frameCount = previewTile == null ? checkedPhotos.Count(photo => PhotoExport.IsPhoto(photo.Path)) : 0;
        bool canFrame = target != null && PhotoExport.IsPhoto(target.FullPath);
        FrameButton.Header = frameCount > 0 ? Ui.Format($"装裱 · 可装裱 {frameCount:N0} / {checkedPhotos.Count:N0} 张") :
            canFrame ? Ui.Format($"装裱 · {input}") : Ui.Text("另选照片装裱…");
        PreviewFrameButton.IsEnabled = canFrame;
        FrameToolbarButton.IsEnabled = CanOpenEditor && !hidden && (canFrame || frameCount > 0);
        PreviewFrameButton.ToolTip = FrameToolbarButton.ToolTip = hidden ? NextAction.Text :
            canFrame ? target!.FullPath : frameCount > 0 ? FrameButton.Header : Ui.Text("请选择 JPEG、PNG 或可解码的 RAW");
        SelectRawButton.IsEnabled = OpenRawDevelopButton.IsEnabled = CanOpenEditor;
    }

    private void OnDevelop(object sender, RoutedEventArgs e)
    {
        if (!CanOpenEditor || HiddenGridChecks) return;
        if (MultipleGridChecks)
        {
            // Snapshot the sorted, filtered grid across pages, not the scan order or the visible tiles.
            var selected = photos.Where(file => checkedPhotos.Contains(PhotoIdentity.From(file))).ToArray();
            if (selected.Length != checkedPhotos.Count || !selected.All(PhotoSelection.CanDevelop)) return;
            var start = CurrentTile?.File is { } focus && selected.Contains(focus) ? focus : selected[0];
            new DevelopWindow(start, selected, developArchive, fromGridChecks: true) { Owner = this }.ShowDialog();
        }
        else if (EditorTarget is { } photo && PhotoSelection.CanDevelop(photo))
            new DevelopWindow(photo, photos, developArchive) { Owner = this }.ShowDialog();
    }

    private async void OnDevelopRaw(object sender, RoutedEventArgs e)
    {
        if (!CanOpenEditor || HiddenGridChecks || MultipleGridChecks) return;
        if (EditorTarget is not { } target) { OnOpenRawDevelop(sender, e); return; }
        if (!PhotoSelection.CanDevelop(target)) return;
        RawDevelopToolbarButton.IsEnabled = PreviewRawDevelopButton.IsEnabled = false;
        try
        {
            var photo = await Task.Run(() => PhotoSelection.RawForDevelop(target));
            if (!IsVisible || HiddenGridChecks || target != EditorTarget) return;
            new DevelopWindow(photo, archive: developArchive) { Owner = this }.ShowDialog();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            if (IsVisible) MessageBox.Show(this, ex.Message, Ui.Text("打开 RAW"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { if (IsVisible) UpdatePhotoshopControls(); }
    }

    private void OnOpenRawDevelop(object sender, RoutedEventArgs e)
    {
        if (!CanOpenEditor) return;
        var dialog = new OpenFileDialog { Title = Ui.Text("选择一张 RAW 调色"), Filter = Ui.Text("相机 RAW|") + RawFormats.FileFilter,
            AddToRecent = false, Multiselect = false, CheckFileExists = true };
        if (dialog.ShowDialog(this) != true || !CanOpenEditor) return;
        try
        {
            var info = new FileInfo(dialog.FileName);
            if (!RawFormats.Supports(info.Extension)) throw new InvalidDataException(Ui.Text("请选择一张 RAW 文件。"));
            var photo = new PhotoFile(info.Name, info.FullName, info.Length, info.LastWriteTimeUtc.Ticks);
            new DevelopWindow(photo, archive: developArchive) { Owner = this }.ShowDialog();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            MessageBox.Show(this, ex.Message, Ui.Text("打开 RAW"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnPhotoshop(object sender, RoutedEventArgs e)
    {
        if (HiddenGridChecks || PhotoshopHandoff.JpegTarget(EditorTarget) is not { } photo) return;
        showingPhotoshop = true;
        try
        {
            UpdateReviewControls();
            new PhotoshopWindow(photo, new PhotoshopSettings(), new PhotoshopLauncher()) { Owner = this }.ShowDialog();
        }
        finally
        {
            showingPhotoshop = false;
            UpdateReviewControls();
        }
    }
}
