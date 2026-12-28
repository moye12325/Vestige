using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using Vestige.Library;

namespace Vestige;

public partial class MainWindow
{
    private CancellationTokenSource? backupRequest;

    private void ReportBackupProgress(VestigeBackup.Progress progress)
    {
        BackupTaskBar.Visibility = Visibility.Visible;
        BackupTaskProgress.Maximum = Math.Max(1, progress.Total);
        BackupTaskProgress.Value = progress.Completed;
        string current = progress.Component == null ? "" : $" · {progress.Component}";
        BackupTaskLabel.Text = $"{Ui.Text(progress.Operation)} · {Ui.Text(progress.Phase)}{current} · {progress.Completed}/{progress.Total}";
    }

    private void OnCancelBackup(object sender, RoutedEventArgs e)
    {
        backupRequest?.Cancel();
        BackupTaskLabel.Text = Ui.Text("正在取消备份操作，请等待当前文件清理完成…");
        CancelBackupButton.IsEnabled = false;
    }

    private async void OnBackupReview(object sender, RoutedEventArgs e)
    {
        if (recycling || scanRequest != null || backupRequest != null) return;
        var dialog = new SaveFileDialog
        {
            Title = Ui.Text("导出 Vestige 完整备份"),
            Filter = Ui.Text("Vestige 完整备份 (*.vbackup)|*.vbackup"),
            DefaultExt = ".vbackup",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = $"Vestige-backup-{DateTime.Now:yyyy-MM-dd}.vbackup",
            AddToRecent = false
        };
        if (dialog.ShowDialog(this) != true) return;

        FlushReviewPosition();
        Workspace.IsEnabled = false;
        using var request = new CancellationTokenSource();
        backupRequest = request;
        CancelBackupButton.IsEnabled = true;
        try
        {
            await Task.Run(() => VestigeBackup.Local.Create(dialog.FileName, request.Token,
                progress => Dispatcher.InvokeAsync(() => ReportBackupProgress(progress))), request.Token);
            var contents = await Task.Run(() => VestigeBackup.Local.Inspect(dialog.FileName), request.Token);
            MessageBox.Show(this, Ui.Format($"完整备份已导出。{Environment.NewLine}{contents.Describe()}"),
                Ui.Text("导出完成"), MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            MessageBox.Show(this, Ui.Text("备份已取消，未完成的临时文件已清理。"), Ui.Text("备份已取消"), MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
        {
            MessageBox.Show(this, error.Message, Ui.Text("无法导出备份"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            backupRequest = null;
            BackupTaskBar.Visibility = Visibility.Collapsed;
            CancelBackupButton.IsEnabled = true;
            Workspace.IsEnabled = true;
        }
    }

    private async void OnRestoreReview(object sender, RoutedEventArgs e)
    {
        if (recycling || scanRequest != null || backupRequest != null) return;
        var dialog = new OpenFileDialog
        {
            Title = Ui.Text("选择 Vestige 完整备份"),
            Filter = Ui.Text("Vestige 完整备份 (*.vbackup)|*.vbackup|旧版审片数据库 (*.db)|*.db"),
            CheckFileExists = true,
            Multiselect = false,
            AddToRecent = false
        };
        if (dialog.ShowDialog(this) != true) return;
        if (Path.GetExtension(dialog.FileName).Equals(".db", StringComparison.OrdinalIgnoreCase))
        {
            if (MessageBox.Show(this, Ui.Text("这是旧版审片数据库备份，只包含审片决定、浏览位置和 RAW 模式。导入会替换本机审片记录，当前记录会先自动保留。继续吗？"),
                Ui.Text("恢复旧版审片备份"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            string? oldSafety = null, oldFailure = null;
            FlushReviewPosition(); activeReviewFolder = null; Workspace.IsEnabled = false;
            try { oldSafety = await Task.Run(() => reviewStore.RestoreFrom(dialog.FileName)); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException or Microsoft.Data.Sqlite.SqliteException or System.Text.Json.JsonException)
            { oldFailure = error.Message; }
            finally { Workspace.IsEnabled = true; }
            if (folder is { } previous) await OpenFolderAsync(previous);
            if (oldFailure != null) MessageBox.Show(this, oldFailure, Ui.Text("无法恢复旧版备份"), MessageBoxButton.OK, MessageBoxImage.Warning);
            else if (oldSafety != null) SetReviewMessage(Ui.Format($"审片记录已恢复；恢复前备份：{oldSafety}"), false);
            return;
        }

        VestigeBackup.Contents contents;
        try { contents = await Task.Run(() => VestigeBackup.Local.Inspect(dialog.FileName)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException or System.Text.Json.JsonException)
        {
            MessageBox.Show(this, error.Message, Ui.Text("无法读取备份"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var mode = MessageBox.Show(this,
            Ui.Format($"备份时间：{contents.CreatedAt.LocalDateTime:g}{Environment.NewLine}{contents.Describe()}{Environment.NewLine}{Environment.NewLine}") +
            Ui.Text("选择“是”覆盖本机数据；选择“否”合并（保留本机已有记录，只补入备份中缺少的记录）。恢复前会自动导出当前数据备份。"),
            Ui.Text("检查备份内容"), MessageBoxButton.YesNoCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel);
        if (mode == MessageBoxResult.Cancel) return;

        string? reload = folder;
        VestigeBackup.RestoreResult? restored = null;
        string? failure = null;
        FlushReviewPosition();
        activeReviewFolder = null;
        Workspace.IsEnabled = false;
        using var request = new CancellationTokenSource();
        backupRequest = request;
        CancelBackupButton.IsEnabled = true;
        try
        {
            restored = await Task.Run(() => VestigeBackup.Local.RestoreDetailed(dialog.FileName, merge: mode == MessageBoxResult.No,
                request.Token, progress => Dispatcher.InvokeAsync(() => ReportBackupProgress(progress))), request.Token);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            failure = Ui.Text("恢复已取消；恢复前安全备份仍会保留。");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException or Microsoft.Data.Sqlite.SqliteException or System.Text.Json.JsonException)
        {
            failure = error.Message;
        }
        finally
        {
            backupRequest = null;
            BackupTaskBar.Visibility = Visibility.Collapsed;
            CancelBackupButton.IsEnabled = true;
            Workspace.IsEnabled = true;
        }

        if (reload != null) await OpenFolderAsync(reload);
        if (failure != null)
            MessageBox.Show(this, Ui.Format($"恢复未完成。{Environment.NewLine}{failure}"),
                Ui.Text("无法恢复备份"), MessageBoxButton.OK, MessageBoxImage.Warning);
        else if (restored != null)
            SetReviewMessage(Ui.Format($"备份已恢复；恢复前数据备份：{restored.SafetyArchive}{Environment.NewLine}{restored.Describe()}"), false);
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
            MessageBox.Show(this, error.Message, Ui.Text("无法打开数据目录"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
