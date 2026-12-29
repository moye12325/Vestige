using System.IO;
using System.Windows;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.FirstOrDefault() == "--verify-package")
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            int result = e.Args.Length == 3 ? await PackageVerification.RunAsync(e.Args[1], e.Args[2]) : 1;
            Shutdown(result);
            return;
        }
        if (e.Args.FirstOrDefault() == "--verify-raw")
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            int exitCode = 1;
            try
            {
                if (e.Args.Length != 2) throw new ArgumentException("Expected --verify-raw <raw-file>.");
                var info = new FileInfo(Path.GetFullPath(e.Args[1]));
                var file = new PhotoFile(info.Name, info.FullName, info.Length, info.LastWriteTimeUtc.Ticks);
                var image = await new ImageThumbnails().LoadPreviewAsync(file, 64, 64, true, CancellationToken.None, includeRaw: true);
                if (image?.Image is { PixelWidth: > 0, PixelHeight: > 0 }) exitCode = 0;
            }
            catch (Exception error) { System.Diagnostics.Trace.WriteLine(error); }
            Shutdown(exitCode);
            return;
        }
        Ui.Initialize(new LanguageSettings().Read());
        MainWindow = new MainWindow(e.Args.FirstOrDefault());
        MainWindow.Show();
        var taskStore = new PhotoTaskStore();
        if (taskStore.LoadPending().Length > 0)
            new PhotoTaskRecoveryWindow(taskStore) { Owner = MainWindow }.ShowDialog();
    }
}
