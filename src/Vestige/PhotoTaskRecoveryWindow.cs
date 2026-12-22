using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using Vestige.Library;

namespace Vestige;

internal sealed class PhotoTaskRecoveryWindow : Window
{
    private sealed record Row(PhotoTaskRecord Task, string Label);

    private readonly PhotoTaskStore store;
    private readonly ListBox tasks = new();
    private readonly TextBlock details = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 10) };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly ProgressBar progress = new() { Height = 10, Visibility = Visibility.Collapsed };
    private readonly Button resume = new() { Content = "继续任务", MinWidth = 110, IsEnabled = false };
    private readonly Button discard = new() { Content = "放弃任务", MinWidth = 110, IsEnabled = false };
    private CancellationTokenSource? running;

    internal PhotoTaskRecoveryWindow(PhotoTaskStore store)
    {
        this.store = store;
        Title = "恢复批量任务";
        Width = 720;
        Height = 520;
        MinWidth = 560;
        MinHeight = 380;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = System.Windows.Media.Brushes.White;
        Foreground = System.Windows.Media.Brushes.Black;
        Content = BuildContent();
        tasks.SelectionChanged += (_, _) => RefreshSelection();
        var itemStyle = new Style(typeof(ListBoxItem));
        itemStyle.Setters.Add(new Setter(AutomationProperties.NameProperty, new Binding(nameof(Row.Label))));
        tasks.ItemContainerStyle = itemStyle;
        resume.Click += OnResume;
        discard.Click += OnDiscard;
        Closing += OnClosing;
        Reload();
    }

    private UIElement BuildContent()
    {
        var root = new Grid { Margin = new Thickness(20) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var heading = new TextBlock
        {
            Text = "发现未完成的批量任务",
            FontSize = 21,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 12)
        };
        Grid.SetRow(heading, 0);
        root.Children.Add(heading);
        tasks.DisplayMemberPath = nameof(Row.Label);
        Grid.SetRow(tasks, 1);
        root.Children.Add(tasks);
        Grid.SetRow(details, 2);
        root.Children.Add(details);
        Grid.SetRow(progress, 3);
        root.Children.Add(progress);
        var footer = new DockPanel { Margin = new Thickness(0, 10, 0, 0), LastChildFill = false };
        DockPanel.SetDock(status, Dock.Left);
        footer.Children.Add(status);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var close = new Button { Content = "稍后", MinWidth = 90, IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };
        resume.Margin = new Thickness(8, 0, 0, 0);
        discard.Margin = new Thickness(8, 0, 0, 0);
        actions.Children.Add(resume);
        actions.Children.Add(discard);
        actions.Children.Add(close);
        footer.Children.Add(actions);
        Grid.SetRow(footer, 4);
        root.Children.Add(footer);
        return root;
    }

    private void Reload()
    {
        tasks.ItemsSource = store.LoadPending().Select(task => new Row(task, Describe(task))).ToArray();
        if (tasks.Items.Count == 0)
        {
            status.Text = "没有待恢复任务。";
            details.Text = "已完成任务不会重复执行。若任务源文件已变化，恢复时会跳过并说明原因。";
        }
    }

    internal static string Describe(PhotoTaskRecord task)
    {
        PhotoTaskItem? first = task.Items.FirstOrDefault(item => item.Status is "pending" or "failed") ?? task.Items.FirstOrDefault();
        string sample = first == null ? "无照片" : Path.GetFileName(first.FullPath);
        int pending = task.Items.Count(item => item.Status is "pending" or "failed");
        string destination = string.IsNullOrWhiteSpace(task.OutputDirectory)
            ? "同步到历史记录" : $"输出到 {Path.GetFileName(Path.TrimEndingDirectorySeparator(task.OutputDirectory))}";
        return $"{task.Operation} · {sample} 等 {task.Items.Length} 张 · 待处理 {pending} · {destination} · {task.UpdatedAt.ToLocalTime():MM-dd HH:mm}";
    }

    private PhotoTaskRecord? Selected => (tasks.SelectedItem as Row)?.Task;

    private void RefreshSelection()
    {
        PhotoTaskRecord? task = Selected;
        resume.IsEnabled = task != null && running == null;
        discard.IsEnabled = task != null && running == null;
        if (task == null) { details.Text = ""; return; }
        int succeeded = task.Items.Count(item => item.Status == "succeeded");
        int failed = task.Items.Count(item => item.Status == "failed");
        int skipped = task.Items.Count(item => item.Status == "skipped");
        details.Text = $"已完成 {succeeded} · 待处理 {task.Items.Count(item => item.Status == "pending")} · 失败 {failed} · 跳过 {skipped}" +
            (task.OutputDirectory == null ? "" : Environment.NewLine + $"输出目录：{task.OutputDirectory}");
    }

    private async void OnResume(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } task || running != null) return;
        using var request = new CancellationTokenSource();
        running = request;
        resume.IsEnabled = discard.IsEnabled = tasks.IsEnabled = false;
        progress.Visibility = Visibility.Visible;
        progress.Value = 0;
        status.Text = "正在恢复任务…";
        try
        {
            PhotoBatch batch = await PhotoTaskRecovery.ResumeAsync(task, store, update =>
            {
                progress.Maximum = Math.Max(1, update.Total);
                progress.Value = update.Completed;
                status.Text = update.CurrentFile == null ? update.Phase :
                    $"{update.Phase} · {update.Completed + 1}/{update.Total} · {Path.GetFileName(update.CurrentFile)}";
            }, request.Token);
            status.Text = batch.Summary(task.Operation == "批量调色同步", request.IsCancellationRequested);
            if (batch.Remaining == 0) store.Remove(task.Id);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        { status.Text = "任务已取消；已完成项目已保存，可稍后继续。"; }
        catch (Exception error)
        { status.Text = $"无法恢复任务：{error.Message}"; }
        finally
        {
            running = null;
            progress.Visibility = Visibility.Collapsed;
            tasks.IsEnabled = true;
            Reload();
            RefreshSelection();
        }
    }

    private void OnDiscard(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } task) return;
        store.Remove(task.Id);
        status.Text = "已放弃此任务记录；已经生成的成片不会删除。";
        Reload();
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (running == null) return;
        e.Cancel = true;
        running.Cancel();
        status.Text = "正在取消并保存已完成项目…";
    }
}
