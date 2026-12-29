using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Library;

namespace Vestige;

internal sealed class PhotoTaskRecoveryWindow : Window
{
    private sealed record Row(PhotoTaskRecord Task, string Label);

    private readonly PhotoTaskStore store;
    private readonly ProcessedLibrary? library;
    private readonly DevelopArchive? archive;
    private readonly ListBox tasks = new();
    private readonly ListBox results = new() { MaxHeight = 110, Visibility = Visibility.Collapsed };
    private readonly Button close = new() { Content = Ui.Text("稍后"), MinWidth = 90, IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };
    private readonly TextBlock details = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 10) };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
    private readonly ProgressBar progress = new() { Height = 5, Visibility = Visibility.Collapsed, BorderThickness = new Thickness(0) };
    private readonly Button resume = new() { Content = Ui.Text("继续任务"), MinWidth = 110, IsEnabled = false };
    private readonly Button discard = new() { Content = Ui.Text("放弃任务"), MinWidth = 110, IsEnabled = false };
    private CancellationTokenSource? running;

    internal PhotoTaskRecoveryWindow(PhotoTaskStore store, ProcessedLibrary? library = null, DevelopArchive? archive = null)
    {
        this.store = store;
        this.library = library;
        this.archive = archive;
        Title = Ui.Text("恢复批量任务 · Vestige");
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Vestige;component/Assets/Vestige.ico", UriKind.Absolute));
        Width = 740;
        Height = 520;
        MinWidth = 580;
        MinHeight = 380;
        FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI");
        FontSize = 14;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/Vestige;component/Studio.xaml", UriKind.Absolute)
        });
        Background = (Brush)Resources["Paper"];
        Foreground = (Brush)Resources["Ink"];
        details.Foreground = (Brush)Resources["Muted"];
        status.Foreground = (Brush)Resources["Muted"];
        progress.Foreground = (Brush)Resources["Accent"];
        progress.Background = new SolidColorBrush(Color.FromRgb(46, 51, 60));

        var buttonStyle = (Style)Resources["WorkspaceButton"];
        resume.Style = buttonStyle;
        resume.Background = new SolidColorBrush(Color.FromRgb(49, 95, 161));
        resume.Foreground = Brushes.White;
        resume.FontWeight = FontWeights.SemiBold;
        discard.Style = buttonStyle;

        tasks.Background = new SolidColorBrush(Color.FromRgb(22, 24, 28));
        tasks.Foreground = (Brush)Resources["Ink"];
        tasks.BorderBrush = (Brush)Resources["Line"];
        tasks.Padding = new Thickness(4);

        Content = BuildContent(buttonStyle);
        results.Background = tasks.Background;
        results.Foreground = tasks.Foreground;
        results.BorderBrush = tasks.BorderBrush;
        AutomationProperties.SetName(results, Ui.Text("本次恢复结果"));
        tasks.SelectionChanged += (_, _) =>
        {
            if (Selected != null)
            {
                results.Visibility = Visibility.Collapsed;
                results.ItemsSource = null;
                status.Text = "";
            }
            RefreshSelection();
        };
        var itemStyle = new Style(typeof(ListBoxItem));
        itemStyle.Setters.Add(new Setter(AutomationProperties.NameProperty, new Binding(nameof(Row.Label))));
        itemStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 7, 10, 7)));
        itemStyle.Setters.Add(new Setter(Control.ForegroundProperty, (Brush)Resources["Ink"]));
        tasks.ItemContainerStyle = itemStyle;
        resume.Click += OnResume;
        discard.Click += OnDiscard;
        close.Click += (_, e) =>
        {
            if (running == null) return;
            e.Handled = true;
            CancelRecovery();
        };
        Closing += OnClosing;
        Reload();
    }

    private UIElement BuildContent(Style buttonStyle)
    {
        var root = new Grid { Margin = new Thickness(22) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var heading = new TextBlock
        {
            Text = Ui.Text("批量任务恢复"),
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
        Grid.SetRow(results, 4);
        root.Children.Add(results);
        var message = new ScrollViewer { Content = status, MaxHeight = 88, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetRow(message, 5);
        root.Children.Add(message);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        close.Style = buttonStyle;
        resume.Margin = new Thickness(8, 0, 0, 0);
        discard.Margin = new Thickness(8, 0, 0, 0);
        actions.Children.Add(resume);
        actions.Children.Add(discard);
        actions.Children.Add(close);
        actions.Margin = new Thickness(0, 12, 0, 0);
        Grid.SetRow(actions, 6);
        root.Children.Add(actions);
        return root;
    }

    private void Reload(string? resumeId = null)
    {
        tasks.ItemsSource = store.LoadPending().Select(task => new Row(task, Describe(task))).ToArray();
        if (resumeId != null) tasks.SelectedItem = tasks.Items.OfType<Row>().FirstOrDefault(r => r.Task.Id == resumeId);
        RefreshSelection();
        if (tasks.Items.Count == 0) details.Text = Ui.Text("没有待恢复任务。已完成任务不会重复执行。");
    }

    internal static string Describe(PhotoTaskRecord task)
    {
        PhotoTaskItem? first = task.Items.FirstOrDefault(item => item.Status is "pending" or "failed") ?? task.Items.FirstOrDefault();
        string sample = first == null ? Ui.Text("无照片") : Path.GetFileName(first.FullPath);
        int pending = task.Items.Count(item => item.Status is "pending" or "failed");
        string destination = string.IsNullOrWhiteSpace(task.OutputDirectory)
            ? Ui.Text("同步到历史记录") : Ui.Format($"输出到 {Path.GetFileName(Path.TrimEndingDirectorySeparator(task.OutputDirectory))}");
        return Ui.Format($"{Ui.Text(task.Operation)} · {sample} 等 {task.Items.Length} 张 · 待处理 {pending} · {destination} · {task.UpdatedAt.ToLocalTime():MM-dd HH:mm}");
    }

    private PhotoTaskRecord? Selected => (tasks.SelectedItem as Row)?.Task;

    private void RefreshSelection()
    {
        PhotoTaskRecord? task = Selected;
        resume.IsEnabled = task != null && running == null;
        discard.IsEnabled = task != null && running == null;
        bool rebuild = task != null && DevelopExportPlan.IsLegacy(task);
        resume.Content = rebuild ? Ui.Text("按当前调色重建") : Ui.Text("继续任务");
        if (task == null) { details.Text = ""; return; }
        int succeeded = task.Items.Count(item => item.Status == "succeeded");
        int failed = task.Items.Count(item => item.Status == "failed");
        int skipped = task.Items.Count(item => item.Status == "skipped");
        details.Text = (rebuild ? Ui.Text("旧任务未记录逐张配方。重建仅为未完成项记录当前调色（无历史用默认值），可能与原计划不同。已完成的成片不变，重建后需再点继续任务。") + Environment.NewLine : "") +
            Ui.Format($"已完成 {succeeded} · 待处理 {task.Items.Count(item => item.Status == "pending")} · 失败 {failed} · 跳过 {skipped}") +
            (task.OutputDirectory == null ? "" : Environment.NewLine + Ui.Format($"输出目录：{task.OutputDirectory}"));
    }

    private async void OnResume(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } task || running != null) return;
        using var request = new CancellationTokenSource();
        running = request;
        close.Content = Ui.Text("取消恢复");
        results.Visibility = Visibility.Collapsed;
        results.ItemsSource = null;
        string report;
        PhotoBatch? batch = null;
        resume.IsEnabled = discard.IsEnabled = tasks.IsEnabled = false;
        progress.Visibility = Visibility.Visible;
        progress.Value = 0;
        status.Text = Ui.Text("正在恢复任务…");
        try
        {
            using var updates = new DispatcherProgressCoalescer<TaskProgress>(Dispatcher, update =>
            {
                if (request.IsCancellationRequested) return;
                progress.Maximum = Math.Max(1, update.Total);
                progress.Value = update.Completed;
                status.Text = update.CurrentFile == null ? Ui.Text(update.Phase) :
                    $"{Ui.Text(update.Phase)} · {update.CurrentNumber}/{update.Total} · {Path.GetFileName(update.CurrentFile)}";
            });
            if (DevelopExportPlan.IsLegacy(task))
            {
                status.Text = Ui.Text("正在核对原片并记录当前调色…");
                var frozen = await DevelopExportPlan.FreezeAsync(task, archive ?? DevelopArchive.Local, request.Token);
                request.Token.ThrowIfCancellationRequested();
                _ = DevelopExportPlan.Read(frozen);
                store.Save(frozen);
                report = Ui.Text("已按当前调色重建未完成项，尚未导出。点“继续任务”按已记录的配方导出。");
            }
            else
            {
                batch = await PhotoTaskRecovery.ResumeAsync(task, store, updates.Report, request.Token, library, archive);
                report = batch.Summary(task.Operation == "批量调色同步", request.IsCancellationRequested, task.OutputDirectory);
                if (batch.Remaining == 0) store.Remove(task.Id);
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        { report = Ui.Text("任务已取消；已完成项目已保存，可稍后继续。"); }
        catch (Exception error)
        { report = Ui.Format($"无法恢复任务：{UserError.Format(error)}"); }
        finally
        {
            running = null;
            progress.Visibility = Visibility.Collapsed;
            tasks.IsEnabled = true;
            close.Content = Ui.Text("稍后");
            close.IsEnabled = true;
            Reload(task.Id);
        }
        status.Text = report;
        if (batch != null && (batch.Remaining > 0 || batch.Warnings > 0 || batch.Skipped > 0))
        {
            results.ItemsSource = batch.Rows;
            results.Visibility = Visibility.Visible;
        }
    }

    private void OnDiscard(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } task) return;
        store.Remove(task.Id);
        results.Visibility = Visibility.Collapsed;
        results.ItemsSource = null;
        status.Text = Ui.Text("已放弃此任务记录；已经生成的成片不会删除。");
        Reload();
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (running == null) return;
        e.Cancel = true;
        CancelRecovery();
    }

    private void CancelRecovery()
    {
        close.IsEnabled = false;
        running?.Cancel();
        status.Text = Ui.Text("正在取消并保存已完成项目…");
    }
}
