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

    private sealed record Sheet(SignatureKind Kind, int Start, string[] Labels)
    {
        public string Title => Kind == SignatureKind.Seal ? Ui.Text("印章") : Ui.Text("草签");
    }

    private Sheet? CurrentSheet(string name) => !overview ? null : seals
        ? new(SignatureKind.Seal, 0, SignatureArt.SealStyles(name).Select(Ui.Text).ToArray())
        : new(SignatureKind.Gesture, overviewPage * GesturesPerPage,
            Enumerable.Range(overviewPage * GesturesPerPage, GesturesPerPage).Select(GestureName).ToArray());

    private bool seals;
    private int overviewPage;
    private readonly Button[] tiles = new Button[GesturesPerPage];
    private bool overview;
    private string previewHint = "";

    private void InitializeOverview()
    {
        previewHint = Hint.Text;
        for (int i = 0; i < tiles.Length; i++)
        {
            int slot = i;
            var button = new Button { IsEnabled = false };
            AutomationProperties.SetAcceleratorKey(button, (i + 1).ToString());
            button.Click += (_, _) => ChooseTile(slot);
            tiles[i] = button;
            OverviewCards.Children.Insert(i, button);
        }
    }

    private void OnToggleOverview(object sender, RoutedEventArgs e) => ToggleSheet(false);
    private void OnToggleSeals(object sender, RoutedEventArgs e) => ToggleSheet(true);

    private void ToggleSheet(bool showSeals)
    {
        bool open = !overview || seals != showSeals;
        seals = showSeals;
        SetOverview(open);
    }

    private void SetOverview(bool open)
    {
        overview = open;
        UpdateProofPanels();
        overviewPage = 0;
        PageNavigation.Visibility = open && !seals ? Visibility.Visible : Visibility.Collapsed;
        Heading.Text = !open ? Ui.Text("签名工坊") : seals ? Ui.Text("印章一览") : Ui.Text("草签一览");
        Hint.Text = open && seals ? Ui.Text("阴刻留白字，阳刻留朱字。按卡片数字选择，Esc 返回。") : open ? Ui.Text("按 1–7 选择本页笔迹，PageUp / PageDown 翻页，Esc 返回。") : previewHint;
        SealButton.Content = open && seals ? Ui.Text("返回预览") : Ui.Text("印章一览");
        SealButton.ToolTip = open && seals ? Ui.Text("返回当前笔迹 (Esc)") : Ui.Text("比较印章 (Ctrl+I)");
        OverviewButton.Content = open && !seals ? Ui.Text("返回预览") : Ui.Text("草签一览");
        OverviewButton.ToolTip = open && !seals ? Ui.Text("返回当前笔迹 (Esc)") : Ui.Text("比较十四组草签 (Ctrl+G)");
        PreviewPanel.Visibility = GroupNavigation.Visibility = Actions.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        OverviewPrompt.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        OverviewCards.Visibility = Visibility.Collapsed;
        if (!open) ClearPreview(Ui.Text("正在生成笔迹…"));
        if (open && string.IsNullOrWhiteSpace(NameInput.Text)) NameInput.Focus();
        else (seals ? SealButton : OverviewButton).Focus();
        Refresh(immediate: true);
    }

    private void OnPreviousPage(object sender, RoutedEventArgs e) => ChangePage(-1);
    private void OnNextPage(object sender, RoutedEventArgs e) => ChangePage(1);

    private void ChangePage(int offset)
    {
        int page = overviewPage + offset;
        if (!overview || seals || page < 0 || page >= OverviewPageCount) return;
        overviewPage = page;
        if (!NameInput.IsKeyboardFocusWithin) OverviewButton.Focus();
        Refresh(immediate: true);
    }

    private void ResetOverview(Sheet sheet)
    {
        OverviewCards.Visibility = Visibility.Collapsed;
        PreviousPage.IsEnabled = overviewPage > 0;
        NextPage.IsEnabled = overviewPage + 1 < OverviewPageCount;
        PageRange.Text = Ui.Format($"第 {sheet.Start + 1}–{sheet.Start + sheet.Labels.Length} 组");
        AutomationProperties.SetName(OverviewCards, $"{sheet.Title}，{PageRange.Text}");
        OverviewPrompt.Text = Ui.Format($"正在生成{sheet.Title}…");
        ReferenceInk.Source = LightReference.Source = null;
        LightReferenceCard.Visibility = sheet.Labels.Length == 6 ? Visibility.Visible : Visibility.Collapsed;
        OverviewCards.Rows = sheet.Labels.Length <= 3 ? 1 : 2;
        OverviewCards.Columns = Math.Min(4, sheet.Labels.Length + 1);
        for (int i = 0; i < tiles.Length; i++)
        {
            tiles[i].Visibility = i < sheet.Labels.Length ? Visibility.Visible : Visibility.Collapsed;
            tiles[i].IsEnabled = false;
            tiles[i].DataContext = null;
        }
    }

    private void ShowOverview(SignatureRecipe recipe, Choice[] previews, Sheet sheet)
    {
        var reference = previews.FirstOrDefault(p => p.Kind == recipe.Kind && p.Group == recipe.Variant);
        ReferenceInk.Source = reference == null ? null : OnCharcoal(reference);
        if (LightReferenceCard.Visibility == Visibility.Visible) LightReference.Source = reference?.Preview;
        string label = recipe.Kind switch
        {
            SignatureKind.Gesture => GestureName(recipe.Variant),
            SignatureKind.Seal when SignatureArt.SealLabel(recipe.Name, recipe.Variant) == "印章 · 月印" => Ui.Text("月印"),
            _ => reference?.Label ?? ""
        };
        ReferenceLabel.Text = reference == null ? Ui.Text("当前笔迹不可用") : Ui.Format($"当前 {recipe.Variant + 1L} · {label}");
        for (int i = 0; i < sheet.Labels.Length; i++)
        {
            int group = sheet.Start + i;
            var choice = previews.FirstOrDefault(p => p.Kind == sheet.Kind && p.Group == group);
            var tile = new Tile(group, i + 1, sheet.Labels[i], choice?.Preview, choice != null && choice == reference);
            var button = tiles[i];
            button.DataContext = tile;
            button.IsEnabled = choice != null;
            string state = choice == null ? Ui.Text("，暂不可用") : tile.IsCurrent ? Ui.Text("，已选") : "";
            AutomationProperties.SetName(button, Ui.Format($"第 {tile.Number} 组{sheet.Title}，{tile.Label}{state}，快捷键 {tile.Shortcut}"));
        }
        OverviewPrompt.Text = "";
        OverviewCards.Visibility = Visibility.Visible;
        var firstAvailable = tiles.FirstOrDefault(b => b.IsEnabled);
        if (firstAvailable == null)
        {
            Note.Text = seals ? Ui.Text("印章暂不可用，请调整名字。") : Ui.Text("本页草签暂不可用，请翻页或调整名字。");
            return;
        }
        Note.Text = tiles.Take(sheet.Labels.Length).All(b => b.IsEnabled) ? Ui.Text("方向键移动，Enter 或空格选择。") : Ui.Format($"部分{sheet.Title}暂不可用，请选择其他组。");
        if (OverviewButton.IsKeyboardFocused || SealButton.IsKeyboardFocused)
            (tiles.FirstOrDefault(b => b.DataContext is Tile { IsCurrent: true }) ?? firstAvailable).Focus();
    }

    private void ChooseTile(int slot)
    {
        if (!overview || tiles[slot] is not { IsEnabled: true, DataContext: Tile tile }) return;
        variant = tile.Group;
        selection = seals ? SignatureKind.Seal : SignatureKind.Gesture;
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
        if (e.Key is Key.G or Key.I && Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (!e.IsRepeat) ToggleSheet(e.Key == Key.I);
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
        if (!seals && e.Key is (Key.PageUp or Key.PageDown))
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
        if (slot < 0 || tiles[slot].Visibility != Visibility.Visible) return;
        e.Handled = true;
        ChooseTile(slot);
    }
}
