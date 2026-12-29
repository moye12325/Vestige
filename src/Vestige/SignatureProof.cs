using System.Windows;
using System.Windows.Media;
using Vestige.Imaging;

namespace Vestige;

public partial class SignatureWindow
{
    private FramePhoto? proofPhoto;
    private FrameStyle? proofStyle;
    private bool showingProof;
    private int proofRevision;
    private FrameInk? customInk;
    private bool updatingInk;
    private bool swappingProof;
    private sealed record ProofSnapshot(SignatureRecipe Recipe, Choice[] Choices, int Scale,
        FrameInk? CustomInk, ImageSource Print, ImageSource Detail);
    private ProofSnapshot? pinnedProof;

    private void UpdateComparison()
    {
        var pinned = pinnedProof;
        bool ready = showingProof && !overview && PrintProof.Source != null && InkDetail.Source != null;
        bool changed = pinned == null || Recipe != pinned.Recipe || ProofScale != pinned.Scale || customInk != pinned.CustomInk;
        PinProof.IsEnabled = ready && changed;
        SwapProof.IsEnabled = ready && changed && pinned != null;
        PinProof.Content = pinned == null ? Ui.Text("暂存这款") : Ui.Text("更新暂存");
        if (pinned == null) return;
        string label = pinned.Choices.First(c => c.Kind == pinned.Recipe.Kind).Label;
        ComparisonHint.Text = Ui.Format($"已暂存  ·  第 {pinned.Recipe.Variant + 1L} 组  {label}  ·  {pinned.Scale}%");
    }

    private ProofSnapshot CaptureProof() => new(Recipe, (Choice[])Choices.ItemsSource, (int)ProofSize.Value,
        customInk, PrintProof.Source, InkDetail.Source);

    private void OnPinProof(object sender, RoutedEventArgs e)
    {
        if (!PinProof.IsEnabled) return;
        pinnedProof = CaptureProof();
        UpdateComparison();
    }

    private void OnSwapProof(object sender, RoutedEventArgs e)
    {
        if (!SwapProof.IsEnabled || pinnedProof is not { } other) return;
        pinnedProof = CaptureProof();
        ++revision;
        ++proofRevision;
        swappingProof = true;
        try
        {
            NameInput.Text = other.Recipe.Name;
            WeightSlider.Value = other.Recipe.Weight;
            variant = other.Recipe.Variant;
            customInk = other.CustomInk;
            ProofSize.Value = other.Scale;
            ShowChoices(other.Recipe, other.Choices);
            PrintProof.Source = other.Print;
            InkDetail.Source = other.Detail;
            UpdateComparison();
        }
        finally { swappingProof = false; }
    }

    private void SelectInk(SignatureKind kind)
    {
        updatingInk = true;
        try { ProofInk.SelectedIndex = (int)(customInk ?? (kind == SignatureKind.Seal ? FrameInk.Original : FrameInk.Auto)); }
        finally { updatingInk = false; }
    }

    internal int? ProofScale => proofPhoto == null ? null : (int)ProofSize.Value;

    internal void SetProof(FramePhoto photo, FrameStyle style)
    {
        proofPhoto = photo;
        proofStyle = style;
        if (style.Mark != null) customInk = style.MarkInk;
        SelectInk(selection);
        ProofInk.SelectionChanged += (_, _) =>
        {
            if (updatingInk) return;
            customInk = Ink;
            RefreshProof();
        };
        ProofSize.Value = style.MarkScale;
        ProofSize.ValueChanged += (_, _) => RefreshProof();
        UpdateProofPanels();
    }

    private void OnToggleProof(object sender, RoutedEventArgs e) => ToggleProof();

    private void ToggleProof()
    {
        showingProof = !showingProof;
        UpdateProofPanels();
        RefreshProof();
    }

    private void UpdateProofPanels()
    {
        ProofButton.Visibility = proofPhoto != null && !overview ? Visibility.Visible : Visibility.Collapsed;
        ProofButton.Content = showingProof ? Ui.Text("返回笔迹") : Ui.Text("照片试签");
        ProofComparison.Visibility = showingProof && !overview ? Visibility.Visible : Visibility.Collapsed;
        Hint.Visibility = showingProof && !overview ? Visibility.Collapsed : Visibility.Visible;
        ProofPanel.Visibility = showingProof ? Visibility.Visible : Visibility.Collapsed;
        PaperSamples.Visibility = InkPanel.Visibility = showingProof ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ResetProof()
    {
        proofRevision++;
        PrintProof.Source = InkDetail.Source = null;
        UpdateComparison();
        ProofPrompt.Text = string.IsNullOrWhiteSpace(NameInput.Text) ? Ui.Text("在上方输入名字") : Ui.Text("正在试签…");
    }

    private async void RefreshProof()
    {
        if (swappingProof) return;
        if (showingProof && !overview && !Choices.IsEnabled && Prompt.Text.Length > 0)
        {
            ProofPrompt.Text = Prompt.Text;
            return;
        }
        ResetProof();
        if (!Choices.IsEnabled || !showingProof || overview || proofPhoto is not { } photo || proofStyle is not { } style ||
            Choices.SelectedItem is not Choice choice || choice.Group != variant) return;
        int current = proofRevision;
        var recipe = Recipe;
        style = style with { MarkScale = (int)ProofSize.Value, MarkInk = Ink };
        try
        {
            await Task.Delay(65);
            if (current != proofRevision) return;
            var result = await Task.Run(() =>
            {
                var mark = SignatureArt.Create(recipe.Name, recipe.Kind, recipe.Variant, recipe.Weight);
                var print = FrameRenderer.RenderPrint(photo, style with { Mark = mark }, out var paper);
                var detail = FrameRenderer.SignatureDetail(mark, style.MarkInk, paper);
                return (print, detail);
            });
            if (current != proofRevision) return;
            PrintProof.Source = result.print;
            InkDetail.Source = result.detail;
            ProofPrompt.Text = "";
            UpdateComparison();
        }
        catch (Exception error)
        {
            if (current == proofRevision) ProofPrompt.Text = error.Message;
        }
    }
}
