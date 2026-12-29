using System.Windows;
using System.Windows.Input;
using Vestige.Imaging;

namespace Vestige;

public partial class DevelopWindow
{
    private bool pickingBalance, hideLeft, hideRight, hideFilm, preferLeft;

    private void OnBalance(object sender, RoutedEventArgs e)
    {
        if (!BalanceTools.IsEnabled) return;
        if (sender == PickBalance && pickingBalance) { StopPicking(); PreviewStatus(); return; }
        FinishGesture();
        ClearTools();
        if (sender == PickBalance)
        {
            SideBySide.IsChecked = false;
            ShowClipping.IsChecked = false;
            FitDetail();
            pickingBalance = true;
            Viewport.Cursor = Cursors.Cross;
            PickBalance.Content = Ui.Text("取消  Esc");
            Status.Text = Ui.Text("在照片中点击中性灰区域，避开过曝或纯黑。Esc 取消。");
            UpdateDetailControls();
            return;
        }
        if (sender == ResetBalance) ApplyRecipe(session.Current with { Temperature = 0, Tint = 0 });
        else SampleBalance(null);
    }

    private void StopPicking()
    {
        if (!pickingBalance) return;
        pickingBalance = false;
        PickBalance.Content = Ui.Text("吸管  W");
        Viewport.Cursor = null;
        UpdateDetailControls();
    }

    internal void SampleBalance(Point? cursor)
    {
        if (original == null || SelectedLayer != null || !BalanceTools.IsEnabled) return;
        Point? location = null;
        if (cursor is Point point)
        {
            var image = FitBounds(Viewport);
            if (!pickingBalance || !image.Contains(point)) return;
            location = new((point.X - image.X) / image.Width, (point.Y - image.Y) / image.Height);
        }
        var edit = session.Current;
        var ungraded = DevelopRenderer.Render(rawInput ?? original.Image, new()
        {
            Crop = edit.Crop, Finish = new() { Lens = edit.Finish.Lens }
        });
        if (DevelopRenderer.Balance(ungraded, location) is not { } balance)
        {
            Status.Text = Ui.Text("没有找到可用的中性灰，请换一处取样。");
            return;
        }
        ApplyRecipe(edit with { Temperature = balance.Temperature, Tint = balance.Tint });
    }

    private void UpdatePanelLayout()
    {
        bool compact = ActualWidth < 1020 && !hideLeft && !hideRight;
        LibraryPanel.Visibility = hideLeft || (compact && !preferLeft) ? Visibility.Collapsed : Visibility.Visible;
        Adjustments.Visibility = hideRight || (compact && preferLeft) ? Visibility.Collapsed : Visibility.Visible;
        Filmstrip.Visibility = hideFilm || film.Length < 2 ? Visibility.Collapsed : Visibility.Visible;
    }

    private bool HandleWorkspaceKey(KeyEventArgs e)
    {
        var modifiers = Keyboard.Modifiers;
        if (modifiers is ModifierKeys.None or ModifierKeys.Shift && e.Key == Key.Tab &&
            (e.OriginalSource == this || e.OriginalSource == Viewport))
        {
            if (e.IsRepeat) return true;
            hideLeft = hideRight = !hideLeft || !hideRight;
            if (modifiers == ModifierKeys.Shift) hideFilm = hideRight;
            UpdatePanelLayout();
            return true;
        }
        if (modifiers == ModifierKeys.None && e.Key is Key.F6 or Key.F7 or Key.F8)
        {
            if (e.IsRepeat) return true;
            if (e.Key == Key.F6) hideFilm = !hideFilm;
            if (e.Key == Key.F7)
            {
                hideLeft = LibraryPanel.Visibility == Visibility.Visible;
                preferLeft = !hideLeft;
            }
            if (e.Key == Key.F8)
            {
                hideRight = Adjustments.Visibility == Visibility.Visible;
                preferLeft = hideRight;
            }
            UpdatePanelLayout();
            return true;
        }
        if (modifiers == ModifierKeys.None && e.Key == Key.Escape && pickingBalance)
        {
            StopPicking(); PreviewStatus(); return true;
        }
        if (modifiers == ModifierKeys.None && e.Key == Key.W && BalanceTools.IsEnabled)
        {
            if (!e.IsRepeat) OnBalance(PickBalance, e);
            return true;
        }
        if (modifiers == ModifierKeys.Control && e.Key == Key.U && AutoTone.IsEnabled)
        {
            if (!e.IsRepeat) OnAutoTone(AutoTone, e);
            return true;
        }
        if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.U && BalanceTools.IsEnabled)
        {
            if (!e.IsRepeat) OnBalance(AutoBalance, e);
            return true;
        }
        if (modifiers == ModifierKeys.None && e.Key is Key.K or Key.M && MaskTools.IsEnabled)
        {
            if (!e.IsRepeat) OnDrawTool(e.Key == Key.K ? AddBrush : AddLinear, e);
            return true;
        }
        if (modifiers == ModifierKeys.Shift && e.Key == Key.M && MaskTools.IsEnabled)
        {
            if (!e.IsRepeat) OnDrawTool(AddRadial, e);
            return true;
        }
        return false;
    }
}
