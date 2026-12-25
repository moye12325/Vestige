using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
[DoNotParallelize]
public sealed class DevelopBatchFeedbackTests
{
    [STATestMethod]
    public void SyncAndExportKeepDistinctSummariesWhenOnlyIndexRegistrationFails()
    {
        using var ws = new TestWorkspace();
        var previous = ProcessedLibrary.Local;
        var frame = new DispatcherFrame();
        Exception? failure = null;
        Dispatcher.CurrentDispatcher.BeginInvoke(async () =>
        {
            DevelopBatchWindow? window = null;
            try
            {
                ProcessedLibrary.Local = new(ws.DatabasePath);
                Assert.IsEmpty(ProcessedLibrary.Local.Search(null, null));
                using (var db = new SqliteConnection(new SqliteConnectionStringBuilder
                    { DataSource = ws.DatabasePath, Pooling = false }.ToString()))
                {
                    db.Open();
                    using var command = db.CreateCommand();
                    command.CommandText = """
                        CREATE TRIGGER reject_registration BEFORE INSERT ON processed_outputs
                        BEGIN SELECT RAISE(ABORT, 'test-index-write'); END;
                        """;
                    command.ExecuteNonQuery();
                }
                var source = FramingTests.Sample(ws, "source.jpg");
                var target = FramingTests.Sample(ws, "target.jpg");
                var archive = new DevelopArchive(Path.Combine(ws.Root, "history.db"));
                window = new DevelopBatchWindow(archive, source, new DevelopSettings { Exposure = 12 },
                    [source, target], _ => null);
                window.Targets.SelectedIndex = 0;
                await window.RunAsync(null);
                StringAssert.Contains(window.Report.Text, "已同步 1");
                Assert.DoesNotContain("输出目录", window.Report.Text);
                var output = Path.Combine(ws.Root, "成片");
                await window.RunAsync(output);
                StringAssert.Contains(window.Report.Text, "已保存 1");
                StringAssert.Contains(window.Report.Text, output);
                Assert.HasCount(1, Directory.GetFiles(output, "*", SearchOption.AllDirectories));
                Assert.IsEmpty(ProcessedLibrary.Local.Search(null, null));
                StringAssert.Contains(window.Report.Text, "索引登记失败");
                Assert.AreEqual(Visibility.Visible, window.Failures.Visibility);
                StringAssert.Contains(window.Failures.Items[0].ToString()!, "test-index-write");
                Assert.AreEqual(Visibility.Collapsed, window.ContinueButton.Visibility);
            }
            catch (Exception error) { failure = error; }
            finally
            {
                window?.Close();
                ProcessedLibrary.Local = previous;
                frame.Continue = false;
            }
        });
        Dispatcher.PushFrame(frame);
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
