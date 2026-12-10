using System.Windows;
using Vestige.Library;

namespace Vestige;

public partial class RejectedFilesWindow : Window
{
    internal RejectedFilesWindow(RejectedReviewOperation operation)
    {
        InitializeComponent();
        int count = operation.Groups.Sum(g => g.Files.Count);
        Summary.Text = $"{operation.Groups.Count} 组淘汰 JPG，共 {count} 个文件待回收";
        ConfirmButton.IsEnabled = count > 0;
        var groups = operation.Groups.Select(g => "JPG：" + g.Image.FullPath + (g.Raw is null ? "\n未匹配 RAW，仅回收 JPG。" : "\nRAW：" + g.Raw.FullPath));
        FileList.Text = string.Join("\n\n", groups);
        if (operation.Diagnostics.Count > 0)
            FileList.Text += "\n\n—— 以下项目跳过，文件保留 ——\n\n" + string.Join("\n\n", operation.Diagnostics);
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
