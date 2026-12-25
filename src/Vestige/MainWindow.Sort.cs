using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Vestige.Library;

namespace Vestige;

public partial class MainWindow
{
    // Keep the scan order for batch and file operations; only the review view changes.
    private PhotoFile[]? timeOrderedPhotos;
    private PhotoFile[] ReviewPhotos => timeOrderedPhotos ?? allPhotos;
    private ReviewOrder reviewOrder;
    private CancellationTokenSource? sortRequest;

    private async void OnSortChanged(object sender, SelectionChangedEventArgs e)
    {
        if (settingReviewControls || recycling || scanRequest != null || sortRequest != null || SortPicker.SelectedIndex < 0)
            return;
        var order = (ReviewOrder)SortPicker.SelectedIndex;
        if (order == reviewOrder) return;

        PhotoFile[]? sorted = null;
        if (order != ReviewOrder.Path)
        {
            var source = allPhotos;
            using var request = new CancellationTokenSource();
            sortRequest = request;
            SortPicker.IsEnabled = false;
            CancelSort.Visibility = Visibility.Visible;
            try
            {
                // Let the picker close and show cancellation before starting a large folder.
                await Dispatcher.Yield(DispatcherPriority.Background);
                sorted = await Task.Run(() => ReviewSort.Apply(source, order, request.Token), request.Token);
                request.Token.ThrowIfCancellationRequested();
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { return; }
            finally
            {
                if (sortRequest == request)
                {
                    sortRequest = null;
                    CancelSort.Visibility = Visibility.Collapsed;
                    SortPicker.IsEnabled = true;
                }
            }
        }
        reviewOrder = order;
        timeOrderedPhotos = sorted;
        ShowFiltered(CurrentTile?.File.RelativePath, page);
    }

    private void OnCancelSort(object sender, RoutedEventArgs e) => CancelReviewSort();

    private void CancelReviewSort()
    {
        if (sortRequest == null) return;
        sortRequest.Cancel();
        sortRequest = null;
        CancelSort.Visibility = Visibility.Collapsed;
        SortPicker.IsEnabled = true;
        SortPicker.SelectedIndex = (int)reviewOrder;
    }
}
