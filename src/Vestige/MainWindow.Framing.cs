using System.IO;
using System.Windows;
using Microsoft.Win32;
using Vestige.Library;
using Vestige.Imaging;

namespace Vestige;

public partial class MainWindow
{
    internal (PhotoFile[] Files, int Skipped) FramingInputs()
    {
        if (!CanOpenEditor || HiddenGridChecks) return ([], 0);
        // A preview (including either side of compare) always acts on the visible photo.
        if (previewTile != null || checkedPhotos.Count == 0)
            return EditorTarget is { } target && PhotoExport.IsPhoto(target.FullPath) ? ([target], 0) : ([], 0);
        var selected = allPhotos.Where(file => checkedPhotos.Contains(PhotoIdentity.From(file))).ToArray();
        var files = selected.Where(file => PhotoExport.IsPhoto(file.FullPath)).ToArray();
        // If none can be framed the user chooses a fresh set, with no prior skips.
        return (files, files.Length == 0 ? 0 : selected.Length - files.Length);
    }

    private void OnFrame(object sender, RoutedEventArgs e)
    {
        if (!CanOpenEditor || HiddenGridChecks) return;
        var (files, skipped) = FramingInputs();
        if (files.Length == 0 && sender == FrameButton && previewTile == null) files = ChooseFrameFiles(this, folder);
        if (files.Length > 0) new FrameWindow(files, skipped) { Owner = this }.ShowDialog();
    }

    internal static PhotoFile[] ChooseFrameFiles(Window owner, string? directory)
    {
        string patterns = "*.jpg;*.jpeg;*.png;" + RawFormats.FileFilter;
        var picker = new OpenFileDialog
        {
            Title = Ui.Text("选择要装裱的 JPEG、PNG 或 RAW"),
            Filter = Ui.Format($"支持的图片|{patterns}"),
            InitialDirectory = directory ?? "", Multiselect = true, AddToRecent = false
        };
        if (picker.ShowDialog(owner) != true) return [];
        try
        {
            return picker.FileNames.Select(path =>
            {
                var file = new FileInfo(path);
                return new PhotoFile(file.Name, file.FullName, file.Length, file.LastWriteTimeUtc.Ticks);
            }).ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(owner, ex.Message, Ui.Text("无法读取所选文件"));
            return [];
        }
    }
}
