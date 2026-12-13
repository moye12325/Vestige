using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Vestige.Imaging;

namespace Vestige;

public partial class SignatureWindow
{
    private const int GestureCount = 7;
    private sealed record Tile(int Number, string Label, BitmapSource? Preview, bool IsCurrent);
    private readonly Button[] gestures = new Button[GestureCount];
    private bool overview;
    private string previewHint = "";

    private void InitializeOverview()
    {
        previewHint = Hint.Text;
        for (int i = 0; i < gestures.Length; i++)
        {
            int group = i;
            var button = new Button { IsEnabled = false };
            AutomationProperties.SetAcceleratorKey(button, (i + 1).ToString());
            button.Click += (_, _) => ChooseGesture(group);
            gestures[i] = button;
            OverviewCards.Children.Insert(i, button);
        }
    }

    private void OnToggleOverview(object sender, RoutedEventArgs e) => SetOverview(!overview);

    private void SetOverview(bool open)
    {
        overview = open;
        Heading.Text = open ? "草签一览" : "签名工坊";
        Hint.Text = open ? "点选或按 1–7 查看大图，按 Esc 返回当前笔迹。" : previewHint;
        OverviewButton.Content = open ? "返回预览" : "草签一览";
        OverviewButton.ToolTip = open ? "返回当前笔迹 (Esc)" : "比较七组草签 (Ctrl+G)";
        PreviewPanel.Visibility = GroupNavigation.Visibility = Actions.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        OverviewPrompt.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        OverviewCards.Visibility = Visibility.Collapsed;
        if (!open) ClearPreview("正在生成笔迹…");
        if (open && string.IsNullOrWhiteSpace(NameInput.Text)) NameInput.Focus();
        else OverviewButton.Focus();
        Refresh(immediate: true);
    }

    private void ResetOverview()
    {
        OverviewCards.Visibility = Visibility.Collapsed;
        OverviewPrompt.Text = "正在生成草签…";
        ReferenceInk.Source = null;
        foreach (var button in gestures)
        {
            button.IsEnabled = false;
            button.DataContext = null;
        }
    }

    private void ShowOverview(SignatureRecipe recipe, Choice[] previews)
    {
        var reference = previews.FirstOrDefault(p => p.Kind == recipe.Kind && p.Group == recipe.Variant);
        ReferenceInk.Source = reference == null ? null : OnCharcoal(reference);
        string label = recipe.Kind == SignatureKind.Gesture ? GestureName(recipe.Variant) : reference?.Label ?? "";
        ReferenceLabel.Text = reference == null ? "当前笔迹不可用" : $"当前 {recipe.Variant + 1L} · {label}";
        for (int i = 0; i < gestures.Length; i++)
        {
            var choice = previews.FirstOrDefault(p => p.Kind == SignatureKind.Gesture && p.Group == i);
            var tile = new Tile(i + 1, GestureName(i), choice?.Preview, choice != null && choice == reference);
            var button = gestures[i];
            button.DataContext = tile;
            button.IsEnabled = choice != null;
            string state = choice == null ? "，暂不可用" : tile.IsCurrent ? "，已选" : "";
            AutomationProperties.SetName(button, $"第 {tile.Number} 组草签，{tile.Label}{state}");
        }
        OverviewPrompt.Text = "";
        OverviewCards.Visibility = Visibility.Visible;
        Note.Text = gestures.All(b => b.IsEnabled) ? "方向键移动，Enter 或空格选择。" : "部分草签暂不可用，请选择其他组。";
        if (OverviewButton.IsKeyboardFocused)
            (gestures.FirstOrDefault(b => b.DataContext is Tile { IsCurrent: true }) ?? gestures.First(b => b.IsEnabled)).Focus();
    }

    private void ChooseGesture(int group)
    {
        if (!overview || !gestures[group].IsEnabled) return;
        variant = group;
        selection = SignatureKind.Gesture;
        SetOverview(false);
    }

    private void OnStudioKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.G && Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (!e.IsRepeat) SetOverview(!overview);
            e.Handled = true;
            return;
        }
        if (!overview || Keyboard.Modifiers != ModifierKeys.None) return;
        if (e.Key == Key.Escape)
        {
            SetOverview(false);
            e.Handled = true;
            return;
        }
        if (NameInput.IsKeyboardFocusWithin || e.OriginalSource is TextBox) return;
        int group = e.Key switch
        {
            >= Key.D1 and <= Key.D7 => e.Key - Key.D1,
            >= Key.NumPad1 and <= Key.NumPad7 => e.Key - Key.NumPad1,
            _ => -1
        };
        if (group < 0) return;
        e.Handled = true;
        ChooseGesture(group);
    }
}
