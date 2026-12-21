using System.IO;
using System.Windows;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;

namespace Vestige;

public partial class MainWindow
{
    private async void OnBackupReview(object sender, RoutedEventArgs e)
    {
        if (recycling || scanRequest != null) return;
        var dialog = new SaveFileDialog
        {
            Title = "导出 Vestige 审片备份",
            Filter = "Vestige 审片数据库 (*.db)|*.db",
            DefaultExt = ".db",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = $"Vestige-review-{DateTime.Now:yyyy-MM-dd}.db",
            AddToRecent = false
        };
        if (dialog.ShowDialog(this) != true) return;

        FlushReviewPosition();
        Workspace.IsEnabled = false;
        try
        {
            await Task.Run(() => reviewStore.BackupTo(dialog.FileName));
            MessageBox.Show(this, "审片备份已导出。文件包含各文件夹的标记、浏览位置和 RAW 模式。",
                "导出完成", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception error) when (IsReviewStoreError(error) || error is ArgumentException or InvalidDataException)
        {
            MessageBox.Show(this, error.Message, "无法导出审片备份", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { Workspace.IsEnabled = true; }
    }

    private async void OnRestoreReview(object sender, RoutedEventArgs e)
    {
        if (recycling || scanRequest != null) return;
        var dialog = new OpenFileDialog
        {
            Title = "选择 Vestige 审片备份",
            Filter = "SQLite 数据库 (*.db)|*.db|所有文件 (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
            AddToRecent = false
        };
        if (dialog.ShowDialog(this) != true) return;
        if (MessageBox.Show(this,
            "导入会替换本机所有审片标记、浏览位置和 RAW 模式。当前记录会先自动备份到 Vestige 数据目录。继续吗？",
            "恢复审片记录", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        string? reload = folder;
        string? safety = null;
        string? failure = null;
        FlushReviewPosition();
        activeReviewFolder = null;
        Workspace.IsEnabled = false;
        try { safety = await Task.Run(() => reviewStore.RestoreFrom(dialog.FileName)); }
        catch (Exception error) when (IsReviewStoreError(error) || error is ArgumentException or InvalidDataException)
        {
            failure = error.Message;
        }
        finally { Workspace.IsEnabled = true; }

        if (reload != null)
            await OpenFolderAsync(reload);
        if (failure != null)
            MessageBox.Show(this, $"没有导入备份，原记录未改变。{Environment.NewLine}{failure}", "无法恢复审片记录",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        else if (safety != null)
            SetReviewMessage($"审片记录已恢复；原记录备份：{safety}", false);
    }
}
