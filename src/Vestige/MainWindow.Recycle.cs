using System.Diagnostics;
using System.Windows;
using Vestige.Library;

namespace Vestige;

public partial class MainWindow
{
    private async void OnRecycleRejected(object sender, RoutedEventArgs e)
    {
        if (recycling || activeReviewFolder is not { } path) return;
        CancelReviewSort();
        recycling = true;
        ClosePreview(restoreGrid: false);
        Workspace.IsEnabled = false;
        try
        {
            SetReviewMessage(Ui.Text("正在核对淘汰项、配对和文件内容，尚未移动文件…"), false);
            FlushReviewPosition();
            var source = allPhotos.ToArray();
            var operation = await Task.Run(() => RejectedReviewOperation.Prepare(path, source, reviewStore.Load(path)));
            var dialog = new RejectedFilesWindow(operation) { Owner = this };
            if (dialog.ShowDialog() != true)
            {
                SetReviewMessage(Ui.Text("已结束复查，未移动文件。"), false);
                return;
            }
            SetReviewMessage(Ui.Text("正在复核并移入 Windows 回收站…"), false);
            pageRequest?.Cancel();
            var result = await Task.Run(() => operation.Execute(() => reviewStore.Load(path), recycleFiles));
            int succeeded = result.Count(r => r.Succeeded);
            int skipped = result.Count(r => r.Skipped);
            int failed = result.Count - succeeded - skipped;
            var lines = result.Select(r => r.Succeeded ? Ui.Format($"已回收：{r.Path}") :
                $"{(r.Skipped ? Ui.Text("跳过") : Ui.Text("失败"))}：{r.Path}\n{r.Error}")
                .Concat(operation.Diagnostics.Select(d => Ui.Text("复查时排除：") + d)).ToArray();
            string summary = Ui.Format($"已回收 {succeeded} 个 · 跳过 {skipped} 个 · 失败 {failed} 个 · 复查时排除 {operation.Diagnostics.Count} 项");
            RejectedFilesWindow.ShowResults(this, summary, lines);
            recycling = false;
            await OpenFolderAsync(path);
            if (activeReviewFolder != null) SetReviewMessage(summary, failed > 0);
        }
        catch (Exception error) when (IsReviewStoreError(error) || error is ArgumentException or NotSupportedException or System.Runtime.InteropServices.COMException)
        {
            Trace.WriteLine(error);
            SetReviewMessage(Ui.Text("回收未完成，请重新扫描并核对文件：") + error.Message);
            RejectedFilesWindow.ShowResults(this, Ui.Text("回收未完成"), [error.Message]);
        }
        finally
        {
            recycling = false;
            Workspace.IsEnabled = true;
            UpdateReviewControls();
        }
    }
}
