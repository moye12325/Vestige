using System.Windows;
using Vestige.Library;

namespace Vestige;

public partial class RejectedFilesWindow : Window
{
    internal RejectedFilesWindow(RejectedReviewOperation operation)
    {
        InitializeComponent();
        int count = operation.Groups.Sum(g => g.Files.Count);
        Summary.Text = $"待回收 {operation.Groups.Count} 组 JPG（{count} 个文件） · 跳过 {operation.SkippedGroups.Count} 组 · 不支持单独回收 {operation.Unsupported.Count} 个";
        ConfirmButton.IsEnabled = count > 0;
        var groups = operation.Groups.Select(g => "JPG：" + g.Image.FullPath + (g.Raw is null ? "\n未匹配 RAW，仅回收 JPG。" : "\nRAW：" + g.Raw.FullPath));
        var sections = new List<string>();
        if (count > 0) sections.Add("待确认 · JPG 及关联 RAW\n" + string.Join("\n\n", groups));
        if (operation.SkippedGroups.Count > 0)
            sections.Add("整组跳过 · 请核对配对、文件和标记\n" + string.Join("\n", operation.SkippedGroups));
        if (operation.Unsupported.Count > 0)
            sections.Add("不单独回收 · RAW 和其他非 JPEG 文件\n" + string.Join("\n", operation.Unsupported));
        FileList.Text = string.Join("\n\n", sections);
        if (count == 0) CancelButton.Content = "关闭";
        CancelButton.Focus();
    }

    private RejectedFilesWindow(string title, IReadOnlyList<string> lines)
    {
        InitializeComponent();
        Title = title;
        Summary.Text = title;
        Explanation.Text = "下方显示各文件的处理结果。已回收文件请到 Windows 回收站恢复；失败或跳过的文件可复查后重试。";
        FileList.Text = string.Join("\n\n", lines);
        ConfirmButton.Visibility = Visibility.Collapsed;
        CancelButton.Content = "关闭";
    }

    internal static void ShowResults(Window owner, string title, IReadOnlyList<string> lines) =>
        new RejectedFilesWindow(title, lines) { Owner = owner }.ShowDialog();

    private void OnConfirm(object sender, RoutedEventArgs e) => DialogResult = true;
}
