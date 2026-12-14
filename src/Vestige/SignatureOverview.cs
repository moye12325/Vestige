using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Vestige.Imaging;

namespace Vestige;

public partial class SignatureWindow
{
    private const int GesturesPerPage = 7;
    private const int OverviewPageCount = 2;
    private sealed record Tile(int Group, int Shortcut, string Label, BitmapSource? Preview, bool IsCurrent)
    {
        public int Number => Group + 1;
        public bool ShowShortcut => Number != Shortcut;
    }

    private int overviewPage;
    private readonly Button[] gestures = new Button[GesturesPerPage];
    private bool overview;
    private string previewHint = "";

    private void InitializeOverview()
    {
        previewHint = Hint.Text;
        for (int i = 0; i < gestures.Length; i++)
        {
            int slot = i;
            var button = new Button { IsEnabled = false };
            AutomationProperties.SetAcceleratorKey(button, (i + 1).ToString());
            button.Click += (_, _) => ChooseGesture(slot);
            gestures[i] = button;
            OverviewCards.Children.Insert(i, button);
        }
    }

    private void OnToggleOverview(object sender, RoutedEventArgs e) => SetOverview(!overview);

    private void SetOverview(bool open)
    {
        overview = open;
        UpdateProofPanels();
        overviewPage = 0;
        PageNavigation.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        Heading.Text = open ? "草签一览" : "签名工坊";
        Hint.Text = open ? "按 1–7 选择本页笔迹，PageUp / PageDown 翻页，Esc 返回。" : previewHint;
        OverviewButton.Content = open ? "返回预览" : "草签一览";
        OverviewButton.ToolTip = open ? "返回当前笔迹 (Esc)" : "比较十四组草签 (Ctrl+G)";
        PreviewPanel.Visibility = GroupNavigation.Visibility = Actions.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        OverviewPrompt.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        OverviewCards.Visibility = Visibility.Collapsed;
        if (!open) ClearPreview("正在生成笔迹…");
        if (open && string.IsNullOrWhiteSpace(NameInput.Text)) NameInput.Focus();
        else OverviewButton.Focus();
        Refresh(immediate: true);
    }

    private void OnPreviousPage(object sender, RoutedEventArgs e) => ChangePage(-1);
    private void OnNextPage(object sender, RoutedEventArgs e) => ChangePage(1);

    private void ChangePage(int offset)
    {
        int page = overviewPage + offset;
        if (!overview || page < 0 || page >= OverviewPageCount) return;
        overviewPage = page;
        if (!NameInput.IsKeyboardFocusWithin) OverviewButton.Focus();
        Refresh(immediate: true);
    }

    private void ResetOverview(int firstGroup)
    {
        OverviewCards.Visibility = Visibility.Collapsed;
        PreviousPage.IsEnabled = overviewPage > 0;
        NextPage.IsEnabled = overviewPage + 1 < OverviewPageCount;
        PageRange.Text = $"第 {firstGroup + 1}–{firstGroup + GesturesPerPage} 组";
        AutomationProperties.SetName(OverviewCards, $"草签，{PageRange.Text}");
        OverviewPrompt.Text = "正在生成草签…";
        ReferenceInk.Source = null;
        foreach (var button in gestures)
        {
            button.IsEnabled = false;
            button.DataContext = null;
        }
    }

    private void ShowOverview(SignatureRecipe recipe, Choice[] previews, int firstGroup)
    {
        var reference = previews.FirstOrDefault(p => p.Kind == recipe.Kind && p.Group == recipe.Variant);
        ReferenceInk.Source = reference == null ? null : OnCharcoal(reference);
        string label = recipe.Kind == SignatureKind.Gesture ? GestureName(recipe.Variant) : reference?.Label ?? "";
        ReferenceLabel.Text = reference == null ? "当前笔迹不可用" : $"当前 {recipe.Variant + 1L} · {label}";
        for (int i = 0; i < gestures.Length; i++)
        {
            int group = firstGroup + i;
            var choice = previews.FirstOrDefault(p => p.Kind == SignatureKind.Gesture && p.Group == group);
            var tile = new Tile(group, i + 1, GestureName(group), choice?.Preview, choice != null && choice == reference);
            var button = gestures[i];
            button.DataContext = tile;
            button.IsEnabled = choice != null;
            string state = choice == null ? "，暂不可用" : tile.IsCurrent ? "，已选" : "";
            AutomationProperties.SetName(button, $"第 {tile.Number} 组草签，{tile.Label}{state}，快捷键 {tile.Shortcut}");
        }
        OverviewPrompt.Text = "";
        OverviewCards.Visibility = Visibility.Visible;
        var firstAvailable = gestures.FirstOrDefault(b => b.IsEnabled);
        if (firstAvailable == null)
        {
            Note.Text = "本页草签暂不可用，请翻页或调整名字。";
            return;
        }
        Note.Text = gestures.All(b => b.IsEnabled) ? "方向键移动，Enter 或空格选择。" : "部分草签暂不可用，请选择其他组。";
        if (OverviewButton.IsKeyboardFocused)
            (gestures.FirstOrDefault(b => b.DataContext is Tile { IsCurrent: true }) ?? firstAvailable).Focus();
    }

    private void ChooseGesture(int slot)
    {
        if (!overview || gestures[slot] is not { IsEnabled: true, DataContext: Tile tile }) return;
        variant = tile.Group;
        selection = SignatureKind.Gesture;
        SetOverview(false);
    }

    private void OnStudioKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.D && Keyboard.Modifiers == ModifierKeys.Control && SwapProof.IsVisible)
        {
            if (!e.IsRepeat) OnSwapProof(sender, e);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.P && Keyboard.Modifiers == ModifierKeys.Control && ProofButton.IsVisible)
        {
            if (!e.IsRepeat) ToggleProof();
            e.Handled = true;
            return;
        }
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
        if (e.Key is Key.PageUp or Key.PageDown)
        {
            ChangePage(e.Key == Key.PageUp ? -1 : 1);
            e.Handled = true;
            return;
        }
        if (NameInput.IsKeyboardFocusWithin || e.OriginalSource is TextBox) return;
        int slot = e.Key switch
        {
            >= Key.D1 and <= Key.D7 => e.Key - Key.D1,
            >= Key.NumPad1 and <= Key.NumPad7 => e.Key - Key.NumPad1,
            _ => -1
        };
        if (slot < 0) return;
        e.Handled = true;
        ChooseGesture(slot);
    }
}
