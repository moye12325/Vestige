using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass, DoNotParallelize]
public sealed class SignatureOverviewTests
{
    [TestMethod]
    public void SevenNamedButtonsCompareWithoutChangingRestoredMarkAndSelectInOneClick() => InStudio(async studio =>
    {
        var recipe = new SignatureRecipe("云 X", SignatureKind.Seal, 9, 115);
        studio.Restore(recipe);
        await Until(() => studio.ApplyButton.IsEnabled);
        Assert.HasCount(4, studio.Choices.Items);
        var toggle = studio.OverviewButton;
        Click(toggle);
        Assert.IsFalse(studio.ApplyButton.IsEnabled || studio.SaveButton.IsEnabled);
        var cards = Cards(studio);
        Assert.HasCount(7, cards);
        await Until(() => cards.All(c => c.IsEnabled));
        studio.UpdateLayout();
        string[] labels = ["舒展", "交叠", "回锋", "飞弧", "垂锋", "斜锋", "环抱"];
        for (int i = 0; i < cards.Length; i++)
        {
            Assert.Contains(labels[i], AutomationProperties.GetName(cards[i]));
            Assert.AreEqual((i + 1).ToString(), AutomationProperties.GetAcceleratorKey(cards[i]));
            Assert.IsTrue(cards[i].IsVisible && cards[i].ActualHeight > 80 && cards[i].ActualWidth > 110);
        }
        Assert.IsTrue(KeyDown(studio, Key.Escape));
        await Until(() => studio.ApplyButton.IsEnabled);
        Assert.AreEqual(recipe, studio.Recipe);
        Click(toggle);
        await Until(() => cards[6].IsEnabled);
        Click(cards[6]);
        await Until(() => studio.ApplyButton.IsEnabled);
        Assert.AreEqual(recipe with { Kind = SignatureKind.Gesture, Variant = 6 }, studio.Recipe);
        Assert.AreEqual(0, studio.Choices.SelectedIndex);
        Assert.AreEqual(FrameInk.Auto, studio.Ink);
        var bitmap = studio.SelectedMark();
        Assert.AreEqual(2048, Math.Max(bitmap.PixelWidth, bitmap.PixelHeight));
        Assert.IsTrue(studio.SaveButton.IsEnabled && studio.PreviousGroup.IsEnabled && studio.NextGroup.IsEnabled);
    });

    [TestMethod]
    public void InvalidAndSupersededRequestsCannotSelectOldInkAndKeypadUsesLatestWeight() => InStudio(async studio =>
    {
        var toggle = studio.OverviewButton;
        Click(toggle);
        var cards = Cards(studio);
        studio.NameInput.Text = "Sol";
        await Until(() => cards[0].IsEnabled);
        studio.NameInput.Text = "!";
        Assert.IsTrue(cards.All(c => !c.IsEnabled));
        Click(cards[4]);
        await Until(() => studio.Note.Text.Contains("名字"));
        Assert.IsFalse(studio.SaveButton.IsEnabled || studio.ApplyButton.IsEnabled);
        studio.NameInput.Text = "晴";
        studio.WeightSlider.Value = 70;
        studio.NameInput.Text = "";
        Assert.IsTrue(cards.All(c => !c.IsEnabled));
        studio.NameInput.Text = "Sky 7";
        studio.WeightSlider.Value = 125;
        await Until(() => cards.All(c => c.IsEnabled));
        cards[0].Focus();
        Assert.IsTrue(KeyDown(cards[0], Key.NumPad4));
        await Until(() => studio.ApplyButton.IsEnabled);
        Assert.AreEqual(new SignatureRecipe("Sky 7", SignatureKind.Gesture, 3, 125), studio.Recipe);
    });

    [TestMethod]
    public void EditingKeepsDigitsAndSwitchingViewsNeverDisplaysAnotherRecipesPreview() => InStudio(async studio =>
    {
        studio.Restore(new("星云", SignatureKind.Gesture, 7, 100));
        await Until(() => studio.ApplyButton.IsEnabled);
        Click(studio.OverviewButton);
        var cards = Cards(studio);
        await Until(() => cards[0].IsEnabled);
        Assert.IsFalse(KeyDown(studio.NameInput, Key.D2));
        Assert.IsFalse(KeyDown(studio, Key.D8));
        Assert.Contains("8", studio.ReferenceLabel.Text);
        studio.UpdateLayout();
        Assert.AreSame(cards[1], cards[0].PredictFocus(FocusNavigationDirection.Right));
        Assert.AreSame(cards[5], cards[1].PredictFocus(FocusNavigationDirection.Down));
        studio.NameInput.Text = "云 2";
        Assert.IsTrue(KeyDown(studio, Key.Escape));
        Assert.IsNull(studio.LargePreview.Source);
        Assert.IsFalse(studio.ApplyButton.IsEnabled);
        Click(studio.OverviewButton);
        await Until(() => cards[1].IsEnabled);
        Assert.IsTrue(KeyDown(studio, Key.D2));
        await Until(() => studio.ApplyButton.IsEnabled);
        Assert.AreEqual(new SignatureRecipe("云 2", SignatureKind.Gesture, 1, 100), studio.Recipe);
        Assert.IsFalse(studio.OverviewCards.IsVisible);
        Assert.IsNotNull(studio.LargePreview.Source);
    });

    [TestMethod]
    public void FailedTileKeepsItsSlotAndLateFailureCannotReplaceANewerOverview()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        BitmapSource Render(string name, SignatureKind kind, int group, int weight, int edge)
        {
            if (name == "Slow")
            {
                started.TrySetResult();
                if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
                if (group == 6) finished.TrySetResult();
                throw new InvalidOperationException("Old request");
            }
            if (group == 2) throw new InvalidOperationException("Missing tile");
            return SignatureArt.Create(name, kind, group, weight, edge);
        }

        InStudio(async studio =>
        {
            Click(studio.OverviewButton);
            studio.NameInput.Text = "Slow";
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            studio.NameInput.Text = "New";
            var cards = Cards(studio);
            try { await Until(() => cards[6].IsEnabled); }
            finally { release.Set(); }
            await finished.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.IsTrue(studio.OverviewCards.IsVisible);
            Assert.IsFalse(cards[2].IsEnabled);
            Assert.Contains("暂不可用", AutomationProperties.GetName(cards[2]));
            Assert.Contains("部分", studio.Note.Text);
            Click(cards[2]);
            Assert.IsTrue(studio.OverviewCards.IsVisible);
            Click(cards[3]);
            await Until(() => studio.ApplyButton.IsEnabled);
            Assert.AreEqual(new SignatureRecipe("New", SignatureKind.Gesture, 3, 100), studio.Recipe);
        }, Render);
    }

    private static Button[] Cards(SignatureWindow studio) =>
        studio.OverviewCards.Children.OfType<Button>().ToArray();

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static bool KeyDown(UIElement studio, Key key)
    {
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(studio)!, 0, key)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        studio.RaiseEvent(args);
        return args.Handled;
    }

    private static async Task Until(Func<bool> ready)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!ready()) await Task.Delay(15, timeout.Token);
    }

    private static void InStudio(Func<SignatureWindow, Task> check,
        SignatureWindow.PreviewRenderer? render = null)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.BeginInvoke(async () =>
            {
                SignatureWindow? studio = null;
                try
                {
                    studio = new SignatureWindow(render ?? SignatureArt.Create) { ShowActivated = false, ShowInTaskbar = false,
                        WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Width = 620, Height = 520 };
                    studio.Show();
                    await check(studio);
                }
                catch (Exception ex) { failure = ex; }
                finally
                {
                    studio?.Close();
                    dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(30)));
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
