using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using Vestige.Library;

namespace Vestige;

public partial class MainWindow
{
    private async void OnBackupReview(object sender, RoutedEventArgs e)
    {
        if (recycling || scanRequest != null) return;
        var dialog = new SaveFileDialog
        {
            Title = "导出 Vestige 完整备份",
            Filter = "Vestige 完整备份 (*.vbackup)|*.vbackup",
            DefaultExt = ".vbackup",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = $"Vestige-backup-{DateTime.Now:yyyy-MM-dd}.vbackup",
            AddToRecent = false
        };
        if (dialog.ShowDialog(this) != true) return;

        FlushReviewPosition();
        Workspace.IsEnabled = false;
        try
        {
            await Task.Run(() => VestigeBackup.Local.Create(dialog.FileName));
            var contents = await Task.Run(() => VestigeBackup.Local.Inspect(dialog.FileName));
            MessageBox.Show(this, $"完整备份已导出。{Environment.NewLine}{contents.Describe()}",
                "导出完成", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
        {
            MessageBox.Show(this, error.Message, "无法导出备份", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { Workspace.IsEnabled = true; }
    }

    private async void OnRestoreReview(object sender, RoutedEventArgs e)
    {
        if (recycling || scanRequest != null) return;
        var dialog = new OpenFileDialog
        {
            Title = "选择 Vestige 完整备份",
            Filter = "Vestige 完整备份 (*.vbackup)|*.vbackup|旧版审片数据库 (*.db)|*.db",
            CheckFileExists = true,
            Multiselect = false,
            AddToRecent = false
        };
        if (dialog.ShowDialog(this) != true) return;
        if (Path.GetExtension(dialog.FileName).Equals(".db", StringComparison.OrdinalIgnoreCase))
        {
            if (MessageBox.Show(this, "这是旧版审片数据库备份，只包含审片决定、浏览位置和 RAW 模式。导入会替换本机审片记录，当前记录会先自动保留。继续吗？",
                "恢复旧版审片备份", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            string? oldSafety = null, oldFailure = null;
            FlushReviewPosition(); activeReviewFolder = null; Workspace.IsEnabled = false;
            try { oldSafety = await Task.Run(() => reviewStore.RestoreFrom(dialog.FileName)); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException or Microsoft.Data.Sqlite.SqliteException or System.Text.Json.JsonException)
            { oldFailure = error.Message; }
            finally { Workspace.IsEnabled = true; }
            if (folder is { } previous) await OpenFolderAsync(previous);
            if (oldFailure != null) MessageBox.Show(this, oldFailure, "无法恢复旧版备份", MessageBoxButton.OK, MessageBoxImage.Warning);
            else if (oldSafety != null) SetReviewMessage($"审片记录已恢复；恢复前备份：{oldSafety}", false);
            return;
        }

        VestigeBackup.Contents contents;
        try { contents = await Task.Run(() => VestigeBackup.Local.Inspect(dialog.FileName)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException or System.Text.Json.JsonException)
        {
            MessageBox.Show(this, error.Message, "无法读取备份", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var mode = MessageBox.Show(this,
            $"备份时间：{contents.CreatedAt.LocalDateTime:g}{Environment.NewLine}{contents.Describe()}{Environment.NewLine}{Environment.NewLine}" +
            "选择“是”覆盖本机数据；选择“否”合并（保留本机已有记录，只补入备份中缺少的记录）。恢复前会自动导出当前数据备份。",
            "检查备份内容", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel);
        if (mode == MessageBoxResult.Cancel) return;

        string? reload = folder;
        string? safety = null;
        string? failure = null;
        FlushReviewPosition();
        activeReviewFolder = null;
        Workspace.IsEnabled = false;
        try { safety = await Task.Run(() => VestigeBackup.Local.Restore(dialog.FileName, merge: mode == MessageBoxResult.No)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException or Microsoft.Data.Sqlite.SqliteException or System.Text.Json.JsonException)
        {
            failure = error.Message;
        }
        finally { Workspace.IsEnabled = true; }

        if (reload != null) await OpenFolderAsync(reload);
        if (failure != null)
            MessageBox.Show(this, $"恢复未完成。当前数据的恢复前备份：{safety ?? "尚未创建"}{Environment.NewLine}{failure}",
                "无法恢复备份", MessageBoxButton.OK, MessageBoxImage.Warning);
        else if (safety != null)
            SetReviewMessage($"备份已恢复；恢复前数据备份：{safety}", false);
    }

    private void OnOpenDataDirectory(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(VestigeBackup.Local.DataDirectory);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{VestigeBackup.Local.DataDirectory}\"") { UseShellExecute = true });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            MessageBox.Show(this, error.Message, "无法打开数据目录", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
