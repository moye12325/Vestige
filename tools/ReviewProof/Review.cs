using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Proof;

internal static partial class Program
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static object? Invoke(MainWindow window, string name, params object?[] args) =>
        typeof(MainWindow).GetMethod(name, Private)!.Invoke(window, args);
    private static T Field<T>(object target, string name) =>
        (T)target.GetType().GetField(name, Private)!.GetValue(target)!;
    private static async Task WaitFor(Func<bool> done)
    {
        var timer = Stopwatch.StartNew();
        while (!done())
        {
            Check(timer.Elapsed < TimeSpan.FromSeconds(60));
            await Task.Delay(20);
        }
    }

    private static void LoadTheme()
    {
        // Load only the application's styles. App.OnStartup would show a normal window and use the user's store.
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources = new ResourceDictionary { Source = new Uri("/Vestige;component/DefaultTheme.xaml", UriKind.Relative) };
    }

    private static async Task Review(string library, string database, PhotoFile[] photos, PhotoFile[] combined)
    {
        stage = "comparison";
        LoadTheme();
        MainWindow CreateWindow() => new(null, new ReviewStore(database)); // Never call Show or Run.
        var window = CreateWindow();
        async Task Open()
        {
            await (Task)Invoke(window, "OpenFolderAsync", library, null, null, false)!;
            await WaitFor(() => Field<object?>(window, "pageRequest") == null);
            Check(Field<string?>(window, "activeReviewFolder") == library);
        }
        PhotoFile[] Visible() => Field<PhotoFile[]>(window, "photos");
        ReviewSnapshot Reload() => new ReviewStore(database).Load(library);
        var first = PhotoIdentity.From(photos[0]);
        var second = PhotoIdentity.From(photos[1]);
        bool includeRaw = combined.Length != photos.Length;
        try
        {
            await Open();
            Check(Visible().SequenceEqual(photos) && window.RawModeCheckBox.IsChecked == false);
            var grid = window.PhotoGrid;
            Check(grid.Items.Count >= 2);
            var a = grid.Items[0];
            var b = grid.Items[1];
            Invoke(window, "CompletePhotoClick", a, false);
            Invoke(window, "CompletePhotoClick", b, false);
            Check(window.CompareButton.IsEnabled);
            Invoke(window, "OpenComparison");
            var left = window.LeftPreview;
            var right = window.RightPreview;
            Task WaitForImages() => WaitFor(() => Field<object?>(left, "request") == null && Field<object?>(right, "request") == null);
            await WaitForImages();
            Check(window.PreviewPanel.Visibility == Visibility.Visible && right.Visibility == Visibility.Visible &&
                  Field<PhotoFile>(left, "file") == photos[0] && Field<PhotoFile>(right, "file") == photos[1] &&
                  left.FitImage.Source != null && right.FitImage.Source != null);
            window.SyncPreview.IsChecked = true;
            Invoke(window, "SetPreviewZoom", true);
            await WaitForImages();
            Check(left.IsActualSize && right.IsActualSize && left.ActualImage.Source is BitmapSource && right.ActualImage.Source is BitmapSource);
            window.SyncPreview.IsChecked = false;
            Invoke(window, "SetPreviewZoom", false);
            await WaitForImages();
            Check(!left.IsActualSize && right.IsActualSize);
            Invoke(window, "ClosePreview", true);
            Check(window.PreviewPanel.Visibility == Visibility.Collapsed && window.Workspace.IsEnabled);
            Console.WriteLine("PASS comparison");

            stage = "decisions";
            Invoke(window, "Mark", Decision.Kept, null);
            var saved = Reload().Decisions;
            Check(saved.Count == 2 && saved[first] == Decision.Kept && saved[second] == Decision.Kept);
            Invoke(window, "UndoMark");
            Check(Reload().Decisions.Count == 0 && !window.UndoButton.IsEnabled);
            Invoke(window, "Mark", Decision.Kept, a);
            Invoke(window, "Mark", Decision.Rejected, b);
            saved = Reload().Decisions;
            Check(saved.Count == 2 && saved[first] == Decision.Kept && saved[second] == Decision.Rejected);
            Console.WriteLine("PASS decisions");

            stage = "filters";
            async Task Filter(ReviewFilter filter, IEnumerable<PhotoFile> expected)
            {
                window.FilterPicker.SelectedIndex = (int)filter;
                Check(Visible().SequenceEqual(expected));
                await WaitFor(() => Field<object?>(window, "pageRequest") == null);
            }
            await Filter(ReviewFilter.Pending, photos.Skip(2));
            await Filter(ReviewFilter.Rejected, [photos[1]]);
            await Filter(ReviewFilter.All, photos);
            await Filter(ReviewFilter.Kept, [photos[0]]);
            if (includeRaw)
            {
                window.RawModeCheckBox.IsChecked = true;
                window.RawModeCheckBox.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                await WaitFor(() => Field<object?>(window, "scanRequest") == null && Field<object?>(window, "pageRequest") == null);
                Check(Field<PhotoFile[]>(window, "allPhotos").SequenceEqual(combined) && Visible().SequenceEqual([photos[0]]));
            }
            Console.WriteLine("PASS filters");
        }
        finally { window.Close(); }

        stage = "reopen";
        var position = Reload().Position;
        Check(position?.Filter == ReviewFilter.Kept && position.Image == first.Path && position.IncludeRaw == includeRaw);
        // A partially filled final page overlaps the previous row. Track the photo
        // in the active catalog (which can include RAW), not its old page offset.
        int anchor = Math.Min(7, combined.Length - 1);
        int lastStart = Math.Max(0, ((combined.Length - 1) / 3 - 1) * 3);
        int expectedStart = Math.Min(anchor / 3 * 3, lastStart);
        window = CreateWindow();
        try
        {
            await Open();
            Check(window.FilterPicker.SelectedIndex == (int)ReviewFilter.Kept && window.RawModeCheckBox.IsChecked == includeRaw &&
                  Visible().SequenceEqual([photos[0]]) && Field<PhotoFile[]>(window, "allPhotos").SequenceEqual(combined) &&
                  !window.UndoButton.IsEnabled && (Decision)Invoke(window, "GetDecision", photos[1])! == Decision.Rejected);
            Console.WriteLine("PASS reopen");

            stage = "position";
            window.FilterPicker.SelectedIndex = (int)ReviewFilter.All;
            await WaitFor(() => Field<object?>(window, "pageRequest") == null);
            if (anchor >= 6)
            {
                Invoke(window, "ChangePage", 1);
                await WaitFor(() => Field<object?>(window, "pageRequest") == null);
            }
            Check(Field<int>(window, "startIndex") == Math.Min(anchor / 6 * 6, lastStart));
            window.PhotoGrid.SelectedIndex = anchor - Field<int>(window, "startIndex");
        }
        finally { window.Close(); }
        position = Reload().Position;
        Check(position?.Page == Math.Min(anchor / 6 * 6, lastStart) / 6 && position.Image == combined[anchor].RelativePath);
        window = CreateWindow();
        try
        {
            await Open();
            Check(Visible().SequenceEqual(combined) && Field<int>(window, "startIndex") == expectedStart &&
                  Field<int>(window, "page") == (expectedStart + 5) / 6 &&
                  window.PhotoGrid.SelectedIndex == anchor - expectedStart);
        }
        finally { window.Close(); }
        Console.WriteLine("PASS position");
    }
}
