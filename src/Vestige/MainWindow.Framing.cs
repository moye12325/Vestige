using System.IO;
using System.Windows;
using Microsoft.Win32;
using Vestige.Library;

namespace Vestige;

public partial class MainWindow
{
    private PhotoFile[] FramingSelection()
    {
        var selected = allPhotos.Where(file => checkedPhotos.Contains(PhotoIdentity.From(file))).ToArray();
        return selected.Length == 0 && CurrentTile is { } current ? [current.File] : selected;
    }

    private void OnFrame(object sender, RoutedEventArgs e)
    {
        if (recycling || scanRequest is not null) return;
        var selection = FramingSelection();
        var files = selection.Where(file => RawFileAssociations.IsJpeg(Path.GetExtension(file.FullPath))).ToArray();
        int skipped = files.Length == 0 ? 0 : selection.Length - files.Length;
        if (files.Length == 0) files = ChooseFrameFiles(this, folder);
        if (files.Length > 0) new FrameWindow(files, skipped) { Owner = this }.ShowDialog();
    }

    internal static PhotoFile[] ChooseFrameFiles(Window owner, string? directory)
    {
        var picker = new OpenFileDialog
        {
            Title = "选择要装裱的 JPG / JPEG 成片", Filter = "JPEG 成片|*.jpg;*.jpeg",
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
            MessageBox.Show(owner, ex.Message, "无法读取所选文件");
            return [];
        }
    }
}
