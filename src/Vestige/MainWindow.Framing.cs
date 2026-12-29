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
        var selected = allPhotos.Where(file => checkedPhotos.Contains(PhotoIdentity.From(file))).ToArray();
        if (selected.Length == 0 && CurrentTile is { } current) selected = [current.File];
        var files = selected.Where(file => FramePhoto.Supports(file.FullPath)).ToArray();
        // If none can be framed the user chooses a fresh set, with no prior skips.
        return (files, files.Length == 0 ? 0 : selected.Length - files.Length);
    }

    private void OnFrame(object sender, RoutedEventArgs e)
    {
        if (recycling || scanRequest is not null || HiddenGridChecks) return;
        var (files, skipped) = FramingInputs();
        if (files.Length == 0) files = ChooseFrameFiles(this, folder);
        if (files.Length > 0) new FrameWindow(files, skipped) { Owner = this }.ShowDialog();
    }

    internal static PhotoFile[] ChooseFrameFiles(Window owner, string? directory)
    {
        var picker = new OpenFileDialog
        {
            Title = Ui.Text("选择要装裱的 JPG / JPEG / PNG 成片"), Filter = Ui.Text("照片|*.jpg;*.jpeg;*.png"),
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
