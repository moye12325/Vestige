using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Vestige.Imaging;

namespace Vestige;

public partial class DevelopWindow
{
    private int selectedLayer = -1;
    private CancellationTokenSource? overlayRequest;
    internal DevelopSettings CurrentEdit => session.Current;
    private DevelopLayers Layers => session.Current.Layers;
    private DevelopLocalLayer? SelectedLayer => selectedLayer >= 0 && selectedLayer < Layers.Count ? Layers[selectedLayer] : null;
    private DevelopSettings ActiveColor => SelectedLayer?.Settings ?? session.Current;

    private static string LayerName(DevelopMask mask) => mask switch
    {
        DevelopLinearMask => "线性渐变", DevelopRadialMask => "径向渐变", _ => "画笔"
    };

    private void SyncLayerPicker()
    {
        if (SelectedLayer == null) selectedLayer = -1;
        string[] labels = ["全局调整", .. Layers.Select((l, i) => $"{i + 1:00}   {LayerName(l.Mask)}{(l.Visible ? "" : "   · 已停用")}")];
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
        selectedLayer = LayerPicker.SelectedIndex - 1;
        SyncControls(renderPreview: false);
    }

    private void OnRemoveLayer(object sender, RoutedEventArgs e)
    {
        if (SelectedLayer == null || saving != null) return;
        var remaining = Layers.RemoveAt(selectedLayer);
        ApplyRecipe(session.Current with { Layers = remaining });
    }

    private void ReplaceLayer(DevelopLocalLayer layer)
    {
        session.Set(session.Current with { Layers = Layers.Replace(selectedLayer, layer) });
    }

    private void OnLayerSwitch(object sender, RoutedEventArgs e)
    {
        if (syncing || saving != null || SelectedLayer is not { } layer) return;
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
        if (ShowMask.IsChecked == true) ExitCrop();
        UpdateOverlay();
        UpdateButtons();
        if (render == null && saving == null) PreviewStatus();
    }

    private void PreviewStatus()
    {
        Status.Text = drawing != DrawingTool.None ? DrawingHint : ShowMask.IsChecked == true
            ? "红色为蒙版范围。按 O 隐藏后可导出。" : $"预览按窗口缩放，另存尺寸 {Dimensions(session.Current.Crop)}。";
    }

    private async void UpdateOverlay()
    {
        overlayRequest?.Cancel();
        MaskOverlay.Source = null;
        if (closed || ShowMask.IsChecked != true || SelectedLayer is not { } layer || MaskView() is not { } view) return;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        overlayRequest = request;
        var token = request.Token;
        try
        {
            await Task.Delay(20, token);
            var pixels = await Task.Run(() => view.Overlay(layer.Mask, layer.Inverted, token), token);
            if (token.IsCancellationRequested) return;
            MaskOverlay.Margin = new Thickness(view.Image.X, view.Image.Y, 0, 0);
            MaskOverlay.Width = view.Image.Width;
            MaskOverlay.Height = view.Image.Height;
            MaskOverlay.Source = pixels;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { if (!token.IsCancellationRequested) Status.Text = ex.Message; }
        finally { if (overlayRequest == request) overlayRequest = null; }
    }
}
