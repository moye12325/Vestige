using System.Windows;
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
        ProofButton.Content = showingProof ? "返回笔迹" : "照片试签";
        ProofPanel.Visibility = showingProof ? Visibility.Visible : Visibility.Collapsed;
        PaperSamples.Visibility = InkPanel.Visibility = showingProof ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ResetProof()
    {
        proofRevision++;
        PrintProof.Source = InkDetail.Source = null;
        ProofPrompt.Text = string.IsNullOrWhiteSpace(NameInput.Text) ? "在上方输入名字" : "正在试签…";
    }

    private async void RefreshProof()
    {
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
        }
        catch (Exception error)
        {
            if (current == proofRevision) ProofPrompt.Text = error.Message;
        }
    }
}
