using System.Windows;
using Vestige.Library;

namespace Vestige;

public partial class MainWindow
{
    private bool showingPhotoshop;

    private PhotoFile? PhotoshopTarget => showingPhotoshop || recycling || scanRequest != null ? null :
        PhotoshopHandoff.Select(CurrentTile?.File, allPhotos.Where(file => checkedPhotos.Contains(PhotoIdentity.From(file))),
            previewTile?.File, rightPreviewTile?.File,
            activePreview == null ? null : ReferenceEquals(activePreview, RightPreview));

    private bool CanPhotoshop => PhotoshopTarget != null;

    private void UpdatePhotoshopControls() =>
        PhotoshopButton.IsEnabled = PreviewPhotoshopButton.IsEnabled = CanPhotoshop;

    private void OnPhotoshop(object sender, RoutedEventArgs e)
    {
        if (PhotoshopTarget is not { } photo) return;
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
