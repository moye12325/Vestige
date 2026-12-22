using System.Windows;
using Vestige.Library;

namespace Vestige;

public partial class MainWindow
{
    private bool showingKeptRaw;

    private bool CanKeptRaw => !showingKeptRaw && !recycling && scanRequest is null && activeReviewFolder != null &&
        allPhotos.Any(photo => KeptRawPlan.IsKeptJpeg(photo, GetDecision(photo)));

    private void OnKeptRaw(object sender, RoutedEventArgs e)
    {
        if (!CanKeptRaw || activeReviewFolder is not { } path) return;
        showingKeptRaw = true;
        try
        {
            UpdateReviewControls();
            // Only the intersection of this window's kept JPEGs and the persisted decisions is eligible.
            // Include catalogued RAWs for identity comparison even if they are not marked kept.
            var source = allPhotos.Where(photo => KeptRawPlan.IsKeptJpeg(photo, GetDecision(photo)) ||
                RawFormats.Supports(System.IO.Path.GetExtension(photo.FullPath))).ToArray();
            var dialog = new KeptRawWindow(path, source, () => reviewStore.Load(path)) { Owner = this };
            dialog.ShowDialog();
        }
        finally
        {
            showingKeptRaw = false;
            UpdateReviewControls();
        }
    }
}
