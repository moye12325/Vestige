using System.Diagnostics;
using System.Windows;
using Vestige.Library;

namespace Vestige;

public partial class MainWindow
{
    private async void OnRecycleRejected(object sender, RoutedEventArgs e)
    {
        if (recycling || activeReviewFolder is not { } path) return;
        recycling = true;
        ClosePreview(restoreGrid: false);
        Workspace.IsEnabled = false;
        try
        {
            FlushReviewPosition();
            var source = allPhotos.ToArray();
            var operation = await Task.Run(() => RejectedReviewOperation.Prepare(path, source, reviewStore.Load(path)));
            var dialog = new RejectedFilesWindow(operation) { Owner = this };
            if (dialog.ShowDialog() != true) return;
            pageRequest?.Cancel();
            var result = await Task.Run(() => operation.Execute(() => reviewStore.Load(path), WindowsRecycleBin.MoveToRecycleBin));
            int succeeded = result.Count(r => r.Succeeded);
            string[] failures = result.Where(r => !r.Succeeded).Select(r => $"{r.Path}\n{r.Error}").ToArray();
            recycling = false;
            await OpenFolderAsync(path);
            SetReviewMessage($"已移入回收站 {succeeded} 个文件；跳过或失败 {failures.Length} 个。文件恢复请使用 Windows 回收站。");
            if (failures.Length > 0)
                RejectedFilesWindow.ShowResults(this, $"已回收 {succeeded} 个文件，以下文件保留或需要复查", failures);
        }
        catch (Exception error) when (IsReviewStoreError(error) || error is ArgumentException or NotSupportedException or System.Runtime.InteropServices.COMException)
        {
            Trace.WriteLine(error);
            SetReviewMessage("回收未完成，请重新扫描并核对文件：" + error.Message);
            RejectedFilesWindow.ShowResults(this, "回收未完成", [error.Message]);
        }
        finally
        {
            recycling = false;
            Workspace.IsEnabled = true;
            UpdateReviewControls();
        }
    }
}
