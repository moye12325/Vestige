using System.Windows;
using Vestige.Library;

namespace Vestige;

public partial class MainWindow
{
    private bool showingKeptRaw;

    private bool CanKeptRaw => !showingKeptRaw && !recycling && scanRequest is null && activeReviewFolder != null &&
        allPhotos.Any(photo => KeptRawPlan.IsKeptInput(photo, GetDecision(photo)));

    private void OnKeptRaw(object sender, RoutedEventArgs e)
    {
        if (!CanKeptRaw || activeReviewFolder is not { } path) return;
        showingKeptRaw = true;
        try
        {
            UpdateReviewControls();
            // Retain all scanned RAW identities for pairing, but never expand eligibility on refresh.
            var kept = allPhotos.Where(p => KeptRawPlan.IsKeptInput(p, GetDecision(p))).Select(PhotoIdentity.From).ToHashSet();
            var dialog = new KeptRawWindow(path, allPhotos, () => reviewStore.Load(path), kept) { Owner = this };
            dialog.ShowDialog();
        }
        finally
        {
            showingKeptRaw = false;
            UpdateReviewControls();
        }
    }
}
