using System.Windows;

namespace Vestige;

public partial class MainWindow
{
    private bool showingCardImport;
    private bool CanCardImport => !showingCardImport && !recycling && scanRequest is null;

    private async void OnCardImport(object sender, RoutedEventArgs e)
    {
        if (!CanCardImport) return;
        showingCardImport = true;
        try
        {
            UpdateReviewControls();
            var dialog = new CardImportWindow { Owner = this };
            dialog.ShowDialog();
            if (dialog.ReviewDestination is { } destination)
                await OpenFolderAsync(destination);
        }
        finally
        {
            showingCardImport = false;
            UpdateReviewControls();
        }
    }
}
