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
    private PhotoFile? EditorTarget => !CanOpenEditor ? null :
        PhotoSelection.Single(CurrentTile?.File, checkedPhotos.Count == 0 ? [] : allPhotos.Where(file => checkedPhotos.Contains(PhotoIdentity.From(file))),
            previewTile?.File, rightPreviewTile?.File,
            activePreview == null ? null : ReferenceEquals(activePreview, RightPreview));

    private void UpdatePhotoshopControls()
    {
        var target = EditorTarget;
        UpdateWorkflowHint(target);
        PhotoshopButton.IsEnabled = PreviewPhotoshopButton.IsEnabled = PhotoshopHandoff.JpegTarget(target) != null;
        DevelopToolbarButton.IsEnabled = PhotoSelection.CanDevelop(target);
        DevelopButton.IsEnabled = PreviewDevelopButton.IsEnabled = PhotoSelection.CanDevelop(target);
        PreviewRawDevelopButton.IsEnabled = PhotoSelection.CanDevelop(target);
        RawDevelopToolbarButton.IsEnabled = PhotoSelection.CanDevelop(target);
        string input = target?.RelativePath.Replace("_", "__") ?? "请选择一张照片";
        DevelopButton.Header = $"调色 · {input}";
        DevelopToolbarButton.ToolTip = DevelopToolbarButton.IsEnabled ? target!.FullPath : "请只选择一张 JPEG 或 RAW";
        RawDevelopToolbarButton.Header = target == null ? "调色 RAW 原片" :
            $"调色 RAW 原片 · {input} · {rawPairs.Describe(target).Replace("_", "__")}";
        PhotoshopButton.Header = $"用 Photoshop 打开 · {input}";
        int frameCount = checkedPhotos.Count(photo => FramePhoto.Supports(photo.Path));
        FrameButton.Header = frameCount > 0 ? $"装裱 · 可装裱 {frameCount:N0} / {checkedPhotos.Count:N0} 张" :
            checkedPhotos.Count == 0 && target != null && FramePhoto.Supports(target.FullPath) ? $"装裱 · {input}" : "另选照片装裱…";
        SelectRawButton.IsEnabled = OpenRawDevelopButton.IsEnabled = CanOpenEditor;
    }

    private void OnDevelop(object sender, RoutedEventArgs e)
    {
        if (EditorTarget is { } photo && PhotoSelection.CanDevelop(photo)) new DevelopWindow(photo, photos, DevelopArchive.Local) { Owner = this }.ShowDialog();
    }

    private async void OnDevelopRaw(object sender, RoutedEventArgs e)
    {
        if (!CanOpenEditor) return;
        if (EditorTarget is not { } target) { OnOpenRawDevelop(sender, e); return; }
        if (!PhotoSelection.CanDevelop(target)) return;
        RawDevelopToolbarButton.IsEnabled = PreviewRawDevelopButton.IsEnabled = false;
        try
        {
            var photo = await Task.Run(() => PhotoSelection.RawForDevelop(target));
            if (!IsVisible || target != EditorTarget) return;
            new DevelopWindow(photo, archive: DevelopArchive.Local) { Owner = this }.ShowDialog();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            if (IsVisible) MessageBox.Show(this, ex.Message, "打开 RAW", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { if (IsVisible) UpdatePhotoshopControls(); }
    }

    private void OnOpenRawDevelop(object sender, RoutedEventArgs e)
    {
        if (!CanOpenEditor) return;
        var dialog = new OpenFileDialog { Title = "选择一张 RAW 调色", Filter = "相机 RAW|" + RawFormats.FileFilter,
            AddToRecent = false, Multiselect = false, CheckFileExists = true };
        if (dialog.ShowDialog(this) != true || !CanOpenEditor) return;
        try
        {
            var info = new FileInfo(dialog.FileName);
            if (!RawFormats.Supports(info.Extension)) throw new InvalidDataException("请选择一张 RAW 文件。");
            var photo = new PhotoFile(info.Name, info.FullName, info.Length, info.LastWriteTimeUtc.Ticks);
            new DevelopWindow(photo, archive: DevelopArchive.Local) { Owner = this }.ShowDialog();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            MessageBox.Show(this, ex.Message, "打开 RAW", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnPhotoshop(object sender, RoutedEventArgs e)
    {
        if (PhotoshopHandoff.JpegTarget(EditorTarget) is not { } photo) return;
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
