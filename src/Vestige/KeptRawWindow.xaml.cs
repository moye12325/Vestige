using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Input;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;
using Vestige.Library;

namespace Vestige;

public partial class KeptRawWindow : Window
{
    private readonly string root;
    private readonly IReadOnlySet<PhotoIdentity>? windowKept;
    private readonly IReadOnlyList<PhotoFile> photos;
    private readonly Func<ReviewSnapshot> loadReview;
    private CancellationTokenSource? work;
    private KeptRawPlan? plan;
    private bool reviewedWithSubfolders;
    private string? destination;
    private int remaining;

    internal KeptRawWindow(string root, IReadOnlyList<PhotoFile> photos, Func<ReviewSnapshot> loadReview,
        IReadOnlySet<PhotoIdentity>? windowKept = null)
    {
        this.root = root;
        this.windowKept = windowKept;
        this.photos = photos;
        this.loadReview = loadReview;
        InitializeComponent();
        FileList.Text = Ui.Format($"审片目录  {root}");
    }

    private async void OnChoose(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Title = Ui.Text("选择 RAW 交接目录"), AddToRecent = false, DereferenceLinks = false };
        if (picker.ShowDialog(this) == true) await ReviewAsync(picker.FolderName);
    }

    private async void OnRefresh(object sender, RoutedEventArgs e)
    {
        if (work != null)
        {
            // Do not let a late automation update relabel a review or transfer in progress.
            if (PreserveFolders.IsChecked != reviewedWithSubfolders) PreserveFolders.IsChecked = reviewedWithSubfolders;
            return;
        }
        if (destination != null) await ReviewAsync(destination);
    }

    internal async Task ReviewAsync(string folder)
    {
        if (work != null) return;
        bool preserveFolders = PreserveFolders.IsChecked == true;
        reviewedWithSubfolders = preserveFolders;
        destination = folder;
        Destination.Text = folder;
        plan = null;
        remaining = 0;
        ConfirmButton.Content = Ui.Text("确认复制");
        Summary.Text = Ui.Text("正在核对文件、配对与目标目录…");
        FileList.Clear();
        await RunAsync(async token =>
        {
            var (reviewed, space) = await Task.Run(() =>
            {
                var prepared = KeptRawPlan.Prepare(root, photos, loadReview(), folder, token, windowKept, preserveFolders);
                return (prepared, CopySpace.ForRaw(prepared, token));
            }, token);
            token.ThrowIfCancellationRequested();
            SpaceHint.DataContext = space;
            plan = reviewed;
            remaining = plan.ReadyCount;
            ShowList(plan, []);
            ConfirmButton.Content = Ui.Format($"确认复制 {remaining} 份");
            Status.Text = remaining > 0 ? Ui.Text("请核对每组路径。确认后仅复制清单中标为待复制的原片。") :
                Ui.Text("没有可复制的原片。请检查目标目录、配对和保留标记，必要时重新打开审片目录。");
        });
    }

    private async void OnConfirm(object sender, RoutedEventArgs e) => await CopyAsync();

    internal async Task CopyAsync()
    {
        if (work != null || remaining == 0 || plan is not { } confirmed) return;
        if (PreserveFolders.IsChecked != reviewedWithSubfolders)
        {
            await ReviewAsync(confirmed.Destination);
            return;
        }
        await RunAsync(async token =>
        {
            var timer = Stopwatch.StartNew();
            bool reporting = true;
            IProgress<(KeptRawEntry Entry, long Bytes, bool Checking)> progress =
                new Progress<(KeptRawEntry Entry, long Bytes, bool Checking)>(p =>
                {
                    if (!reporting || work?.Token != token || token.IsCancellationRequested) return;
                    ProgressBar.IsIndeterminate = false;
                    double total = p.Entry.Raw!.Photo.Length * (p.Checking ? 2d : 1d);
                    ProgressBar.Value = p.Bytes / Math.Max(1, total);
                    Status.Text = $"{(p.Checking ? Ui.Text("正在核对") : Ui.Text("正在复制"))} {p.Entry.Raw.Photo.RelativePath}  {ProgressBar.Value:P0}";
                });
            void Report(KeptRawEntry entry, long bytes, bool checking)
            {
                if (bytes > 0 && timer.ElapsedMilliseconds < 100) return;
                timer.Restart();
                progress.Report((entry, bytes, checking));
            }
            var results = await Task.Run(() => confirmed.Copy(loadReview, token,
                (entry, bytes) => Report(entry, bytes, false), (entry, bytes) => Report(entry, bytes, true)));
            reporting = false;
            remaining = results.Count(r => r.Status != KeptRawResultStatus.Copied);
            ShowList(confirmed, results);
            ConfirmButton.Content = remaining > 0 ? Ui.Text("重试并重新核对") : Ui.Text("已完成");
            if (!token.IsCancellationRequested)
            {
                try
                {
                    var space = await Task.Run(() => CopySpace.ForRaw(confirmed, token,
                        results.Where(r => r.Published).Select(r => r.Entry)), token);
                    if (!token.IsCancellationRequested) SpaceHint.DataContext = space;
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    // Cancelling the estimate must not discard the transfer report.
                }
            }
            bool verificationFailed = results.Any(r => r.Published && r.Status == KeptRawResultStatus.Failed);
            if (results.Any(r => r.DiskFull))
            {
                Status.Text = (verificationFailed ? Ui.Text("副本核对失败，请暂勿交接。") : Ui.Text("交接未完成。")) +
                    Ui.Text("磁盘空间不足，已暂停新增写入。请释放空间后重试，已发布项只核对，不会补写。");
                return;
            }
            Status.Text = verificationFailed
                ? Ui.Text("副本核对失败，请暂勿交接。重试只核对已发布项，不会补写或覆盖。缺失或变更时请重新复查。")
                : remaining > 0 ? Ui.Text("交接未完成。重试会复制未发布项，已发布项只重新核对。配对或决定变化时请重新复查。")
                : Ui.Text("本次确认的 RAW 已全部核对一致。请从上方目录手动导入 Lightroom。");
        });
    }

    private void ShowList(KeptRawPlan reviewed, IReadOnlyList<KeptRawResult> results)
    {
        var entries = reviewed.Entries;
        int Count(KeptRawStatus status) => entries.Count(e => e.Status == status);
        string totals = results.Count == 0 ? Ui.Format($"待复制 {reviewed.ReadyCount}") :
            Ui.Format($"已核对 {results.Count - remaining}   失败 {results.Count(r => r.Status == KeptRawResultStatus.Failed)}   取消 {results.Count(r => r.Status == KeptRawResultStatus.Cancelled)}");
        int deferred = results.Count(r => r.Status == KeptRawResultStatus.Deferred);
        if (deferred > 0) totals += Ui.Format($"   未写入 {deferred}");
        int direct = entries.Count(e => e.Direct);
        Summary.Text = Ui.Format($"保留 JPG {entries.Count - direct}   直接保留 RAW {direct}   {totals}   缺失 {Count(KeptRawStatus.Missing)}   歧义 {Count(KeptRawStatus.Ambiguous)}   冲突 {Count(KeptRawStatus.Conflict)}   其他跳过 {Count(KeptRawStatus.Blocked)}");
        var outcomes = results.ToDictionary(r => r.Entry);
        var text = new StringBuilder();
        foreach (var entry in entries)
        {
            text.AppendLine(outcomes.TryGetValue(entry, out var result) ? result.Message :
                entry.Status == KeptRawStatus.Ready ? entry.Message : Ui.Text("跳过 · ") + entry.Message);
            text.AppendLine((entry.Direct ? Ui.Text("直接保留 RAW   ") : "JPG   ") + entry.Image.FullPath);
            if (!entry.Direct && entry.Raw != null) text.AppendLine("RAW  " + entry.Raw.Photo.FullPath);
            if (entry.Target != null) text.AppendLine(Ui.Text("目标  ") + entry.Target);
            text.AppendLine();
        }
        FileList.Text = text.ToString();
        FileList.ScrollToHome();
    }

    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        using var request = new CancellationTokenSource();
        work = request;
        SpaceHint.DataContext = null;
        PreserveFolders.IsEnabled = ChooseButton.IsEnabled = RefreshButton.IsEnabled = ConfirmButton.IsEnabled = false;
        CancelButton.Content = Ui.Text("取消操作");
        ProgressBar.Visibility = Visibility.Visible;
        ProgressBar.IsIndeterminate = true;
        Status.Text = "";
        try { await action(request.Token); }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { Summary.Text = Ui.Text("复查已取消。"); }
        catch (Exception error) when (KeptRawPlan.IsFileError(error) || error is SqliteException)
        {
            Summary.Text = Ui.Text("无法核对文件或审片记录，请检查后重新复查。");
            FileList.Text = error.Message;
            remaining = 0;
        }
        finally
        {
            work = null;
            ProgressBar.Visibility = Visibility.Collapsed;
            CancelButton.Content = Ui.Text("关闭");
            PreserveFolders.IsEnabled = ChooseButton.IsEnabled = RefreshButton.IsEnabled = true;
            ConfirmButton.IsEnabled = remaining > 0;
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Close();

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        Close();
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (work == null) return;
        e.Cancel = true;
        work.Cancel();
        Status.Text = Ui.Text("正在取消，请等待当前操作结束。");
    }
}
