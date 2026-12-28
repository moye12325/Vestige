using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige;

public partial class DevelopWindow
{
    // A slot keeps its identity through edits, even for two identical brushes.
    // Do not retain snapshots once they have fallen out of the session history.
    private readonly ConditionalWeakTable<DevelopLayers, object[]> layerIds = new();
    private object[] pickerIds = [];
    private int selectedLayer = -1;
    private CancellationTokenSource? overlayRequest;
    internal DevelopSettings CurrentEdit => session.Current;
    private DevelopLayers Layers => session.Current.Layers;
    private DevelopLocalLayer? SelectedLayer => selectedLayer >= 0 && selectedLayer < Layers.Count ? Layers[selectedLayer] : null;
    private DevelopSettings ActiveColor => SelectedLayer?.Settings ?? session.Current;

    private static string LayerName(DevelopMask mask) => mask switch
    {
        DevelopLinearMask => Ui.Text("线性渐变"), DevelopRadialMask => Ui.Text("径向渐变"), _ => Ui.Text("画笔")
    };

    private void SyncLayerPicker()
    {
        // CommitMask selects the newly appended slot before syncing the picker.
        // ApplyRecipe clears the selection. Undo/redo revisit a known snapshot.
        if (!layerIds.TryGetValue(Layers, out var ids))
        {
            ids = selectedLayer == pickerIds.Length && Layers.Count == pickerIds.Length + 1
                ? [.. pickerIds, new object()]
                : Layers.Select(_ => new object()).ToArray();
            layerIds.Add(Layers, ids);
        }
        else if (selectedLayer >= 0 && !ReferenceEquals(ids, pickerIds))
            selectedLayer = Array.IndexOf(ids, pickerIds[selectedLayer]);
        pickerIds = ids;
        string[] labels = [Ui.Text("全局调整"), .. Layers.Select((l, i) => $"{i + 1:00}   {LayerName(l.Mask)}{(l.Visible ? "" : Ui.Text("   · 已停用"))}")];
        if (!LayerPicker.Items.Cast<string>().SequenceEqual(labels)) LayerPicker.ItemsSource = labels;
        LayerPicker.SelectedIndex = selectedLayer + 1;
        var layer = SelectedLayer;
        RemoveLayer.Visibility = LocalPanel.Visibility = layer == null ? Visibility.Collapsed : Visibility.Visible;
        BrushPanel.Visibility = layer?.Mask is DevelopBrushMask ? Visibility.Visible : Visibility.Collapsed;
        if (layer == null) return;
        LayerStrength.Value = Math.Round(layer.Opacity * 100);
        LayerVisible.IsChecked = layer.Visible;
        LayerInvert.IsChecked = layer.Inverted;
        LayerFeather.Value = Math.Round(layer.Mask.Feather * 100);
        if (layer.Mask is DevelopBrushMask brush) BrushSize.Value = Math.Round(brush.Radius * 1000);
    }

    private void OnPickLayer(object sender, SelectionChangedEventArgs e)
    {
        if (syncing || original == null || LayerPicker.SelectedIndex < 0) return;
        FinishGesture();
        EndDrawing();
        ShowMask.IsChecked = false;
        StopPicking();
        selectedLayer = LayerPicker.SelectedIndex - 1;
        SyncControls(renderPreview: false);
    }

    private void OnRemoveLayer(object sender, RoutedEventArgs e)
    {
        if (SelectedLayer == null) return;
        var remaining = Layers.RemoveAt(selectedLayer);
        layerIds.Add(remaining, [.. pickerIds[..selectedLayer], .. pickerIds[(selectedLayer + 1)..]]);
        ApplyRecipe(session.Current with { Layers = remaining });
    }

    private void ReplaceLayer(DevelopLocalLayer layer)
    {
        var next = Layers.Replace(selectedLayer, layer);
        layerIds.Add(next, pickerIds);
        session.Set(session.Current with { Layers = next });
    }

    private void OnLayerSwitch(object sender, RoutedEventArgs e)
    {
        if (syncing || SelectedLayer is not { } layer) return;
        FinishGesture();
        EndDrawing();
        if (sender == LayerVisible) ShowMask.IsChecked = false;
        ReplaceLayer(layer with { Visible = LayerVisible.IsChecked == true, Inverted = LayerInvert.IsChecked == true });
        SyncControls();
    }

    private static DevelopMask WithFeather(DevelopMask mask, double feather) => mask switch
    {
        DevelopLinearMask m => new DevelopLinearMask(m.Start, m.End, feather),
        DevelopRadialMask m => new DevelopRadialMask(m.Center, m.RadiusX, m.RadiusY, feather, m.AngleDegrees),
        DevelopBrushMask m => Brush(m, m.Radius, feather),
        _ => throw new ArgumentException(nameof(mask))
    };

    private static DevelopBrushMask Brush(DevelopBrushMask m, double radius, double feather) =>
        DevelopBrushMask.FromStrokes(m.Strokes.Select(s => s.AsEnumerable()), radius, feather);

    private void AdjustActive(object sender, DevelopSettings edit)
    {
        if (SelectedLayer is not { } layer) { session.Set(edit); return; }
        if (sender == LayerFeather)
            ReplaceLayer(layer with { Mask = WithFeather(layer.Mask, LayerFeather.Value / 100) });
        else if (sender == BrushSize && layer.Mask is DevelopBrushMask brush)
            ReplaceLayer(layer with { Mask = Brush(brush, BrushSize.Value / 1000, brush.Feather) });
        else
        {
            ShowMask.IsChecked = false;
            ReplaceLayer(sender == LayerStrength ? layer with { Opacity = LayerStrength.Value / 100 } : layer with { Settings = edit });
        }
    }

    private DevelopMaskView? MaskView()
    {
        if (original == null || edited == null || Compare.IsChecked == true) return null;
        var rect = DevelopCropSelection.ImageBounds(new Rect(Viewport.RenderSize), new(edited.Image.Width, edited.Image.Height));
        return rect.IsEmpty ? null : new(rect, session.Current.Crop, original.Image.PixelWidth, original.Image.PixelHeight);
    }

    private void OnShowMask(object sender, RoutedEventArgs e)
    {
        if (syncing) return;
        if (ShowMask.IsChecked == true) { ExitWipe(); FitDetail(); ExitCrop(); }
        UpdateOverlay();
        UpdateButtons();
        if (render == null) PreviewStatus();
    }

    private void PreviewStatus()
    {
        Status.Text = drawing != DrawingTool.None ? DrawingHint : ShowMask.IsChecked == true
            ? Ui.Text("红色为蒙版范围。按 O 隐藏后可导出。") : Ui.Format($"另存尺寸 {Dimensions(session.Current.Crop)}。");
    }

    private async void UpdateOverlay()
    {
        overlayRequest?.Cancel();
        MaskOverlay.Source = null;
        if (closed || ShowMask.IsChecked != true || SelectedLayer is not { } layer) return;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        overlayRequest = request;
        var token = request.Token;
        try
        {
            await Task.Delay(20, token);
            // Display requests a fresh overlay when the new proof arrives. Until then
            // the current crop may already differ from the image still on screen.
            if (render != null || MaskView() is not { } view) return;
            var pixels = await Task.Run(() => view.Overlay(layer.Mask, layer.Inverted, token), token);
            if (token.IsCancellationRequested) return;
            MaskOverlay.Margin = new Thickness(view.Image.X, view.Image.Y, 0, 0);
            MaskOverlay.Width = view.Image.Width;
            MaskOverlay.Height = view.Image.Height;
            MaskOverlay.Source = pixels;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { if (!token.IsCancellationRequested) Status.Text = UserError.Format(ex); }
        finally { if (overlayRequest == request) overlayRequest = null; }
    }
}
