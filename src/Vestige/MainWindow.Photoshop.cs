using System.Windows;
using Vestige.Library;

namespace Vestige;

public partial class MainWindow
{
    private bool showingPhotoshop;

    private PhotoFile? SingleJpegTarget => showingPhotoshop || recycling || scanRequest != null ? null :
        PhotoshopHandoff.Select(CurrentTile?.File, tiles.Where(t => t.IsChecked).Select(t => t.File),
            previewTile?.File, rightPreviewTile?.File,
            activePreview == null ? null : ReferenceEquals(activePreview, RightPreview));

    private void UpdatePhotoshopControls() =>
        PhotoshopButton.IsEnabled = PreviewPhotoshopButton.IsEnabled =
            DevelopButton.IsEnabled = PreviewDevelopButton.IsEnabled = SingleJpegTarget != null;

    private void OnDevelop(object sender, RoutedEventArgs e)
    {
        if (SingleJpegTarget is { } photo) new DevelopWindow(photo) { Owner = this }.ShowDialog();
    }

    private void OnPhotoshop(object sender, RoutedEventArgs e)
    {
        if (SingleJpegTarget is not { } photo) return;
        showingPhotoshop = true;
        try
        {
            UpdateReviewControls();
            new PhotoshopWindow(photo, new PhotoshopSettings(), new PhotoshopLauncher()) { Owner = this }.ShowDialog();
        }
        finally
        {
            showingPhotoshop = false;
            UpdateReviewControls();
        }
    }
}
