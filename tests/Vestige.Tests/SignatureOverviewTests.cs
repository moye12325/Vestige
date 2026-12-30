using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass, DoNotParallelize]
public sealed class SignatureOverviewTests
{
    [TestMethod]
    [DataRow(Key.NumPad4)]
    [DataRow(Key.Escape)]
    [DataRow(Key.PageDown)]
    public void PlainOverviewKeysAreIndependentOfAmbientShift(Key key) => InStudio(async studio =>
    {
        studio.NameInput.Text = "Sky";
        Click(studio.OverviewButton);
        var cards = Cards(studio);
        await Until(() => cards.All(c => c.IsEnabled));
        var shift = new byte[256];
        const int virtualShift = 0x10;
        shift[virtualShift] = shift[KeyInterop.VirtualKeyFromKey(Key.LeftShift)] = 0x80;
        WithThreadKeys(shift, () =>
        {
            Assert.AreEqual(ModifierKeys.Shift, Keyboard.Modifiers);
            Assert.IsFalse(RaiseKey(cards[0], key));
            Assert.IsTrue(KeyDown(cards[0], key));
            Assert.AreEqual(ModifierKeys.Shift, Keyboard.Modifiers);
        });
    });

    [TestMethod]
    public void SealSheetChoosesMoonByKeyboardAndKeepsCurrentComparison() => InStudio(async studio =>
    {
        var original = new SignatureRecipe("星河", SignatureKind.Script, 7, 115);
        studio.Restore(original);
        await Until(() => studio.ApplyButton.IsEnabled);
        Click(studio.SealButton);
        var cards = Cards(studio);
        await Until(() => cards[2].IsEnabled);
        studio.UpdateLayout();
        Assert.AreEqual(3, cards.Count(c => c.IsVisible));
        Assert.IsFalse(studio.PageNavigation.IsVisible);
        Assert.IsNotNull(studio.ReferenceInk.Source);
        Assert.Contains("月印", AutomationProperties.GetName(cards[2]));
        Assert.IsFalse(KeyDown(studio, Key.D4));
        Assert.IsFalse(KeyDown(studio, Key.PageDown));
        Assert.IsTrue(KeyDown(studio, Key.Escape));
        await Until(() => studio.ApplyButton.IsEnabled);
        Assert.AreEqual(original, studio.Recipe);
        Click(studio.SealButton);
        await Until(() => cards[2].IsEnabled);
        Assert.IsTrue(KeyDown(cards[0], Key.NumPad3));
        await Until(() => studio.ApplyButton.IsEnabled);
        Assert.AreEqual(original with { Variant = 2, Kind = SignatureKind.Seal }, studio.Recipe);
        Assert.AreEqual(FrameInk.Original, studio.Ink);
    });

    [TestMethod]
    public void ChangingSealAlphabetRefreshesSlotsAndSwitchingSheetsCannotApplyStaleInk() => InStudio(async studio =>
    {
        studio.NameInput.Text = "Cedar";
        Click(studio.SealButton);
        var cards = Cards(studio);
        await Until(() => cards[5].IsEnabled);
        Assert.Contains("方印", AutomationProperties.GetName(cards[5]));
        Assert.IsTrue(studio.LightReference.IsVisible);
        Assert.IsNotNull(studio.LightReference.Source);
        studio.NameInput.Text = "天 T";
        Assert.IsTrue(cards.All(c => !c.IsEnabled));
        await Until(() => cards[0].IsEnabled);
        Assert.AreEqual(2, cards.Count(c => c.IsEnabled));
        Assert.IsNull(studio.LightReference.Source);
        Assert.IsFalse(studio.LightReference.IsVisible);
        Click(studio.OverviewButton);
        await Until(() => cards[6].IsEnabled);
        Assert.Contains("草签", AutomationProperties.GetName(cards[0]));
        Click(studio.SealButton);
        await Until(() => cards[1].IsEnabled);
        Click(cards[1]);
        await Until(() => studio.ApplyButton.IsEnabled);
        Assert.AreEqual(new SignatureRecipe("天 T", SignatureKind.Seal, 1, 100), studio.Recipe);
    });

    [TestMethod]
    public void SmallStudioShowsLargerSealAndBrightCharcoalSampleWithoutChangingInk() => InStudio(async studio =>
    {
        studio.Restore(new("秋水", SignatureKind.Seal, 2, 110));
        await Until(() => studio.ApplyButton.IsEnabled);
        studio.UpdateLayout();
        Assert.IsGreaterThanOrEqualTo(75d, studio.LargePreview.ActualHeight);
        Assert.AreSame(studio.LargePreview.Source, studio.LightInk.Source);
        var sample = (DrawingGroup)((DrawingImage)studio.DarkInk.Source).Drawing;
        Assert.AreSame(studio.LightInk.Source, ((ImageBrush)sample.OpacityMask).ImageSource);
        var fill = (SolidColorBrush)((GeometryDrawing)sample.Children.Single()).Brush;
        Assert.AreEqual(Color.FromRgb(237, 111, 83), fill.Color);
        Assert.AreEqual(FrameInk.Original, studio.Ink);
    });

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
        for (int i = 0; i < cards.Length; i++)
        {
            Assert.Contains($"第 {i + 1} 组", AutomationProperties.GetName(cards[i]));
            Assert.Contains(SignatureArt.GestureName(i), AutomationProperties.GetName(cards[i]));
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

    [TestMethod]
    public void PageButtonsKeepAnOffPageReferenceAndSelectActualGroupAfterEditing() => InStudio(async studio =>
    {
        studio.Restore(new("云隙", SignatureKind.Gesture, 2, 100));
        await Until(() => studio.ApplyButton.IsEnabled);
        Click(studio.OverviewButton);
        var cards = Cards(studio);
        await Until(() => cards.All(c => c.IsEnabled));
        var previous = studio.PreviousPage;
        var next = studio.NextPage;
        Assert.AreEqual("第 1–7 组", studio.PageRange.Text);
        Assert.IsTrue(!previous.IsEnabled && next.IsEnabled);
        Assert.AreEqual("PageUp", AutomationProperties.GetAcceleratorKey(previous));
        Assert.AreEqual("PageDown", AutomationProperties.GetAcceleratorKey(next));
        Click(next);
        await Until(() => cards.All(c => c.IsEnabled));
        Assert.IsTrue(previous.IsEnabled && !next.IsEnabled);
        Assert.AreEqual("第 8–14 组", studio.PageRange.Text);
        studio.UpdateLayout();
        Assert.IsNotNull(studio.ReferenceInk.Source);
        Assert.Contains(SignatureArt.GestureName(2), studio.ReferenceLabel.Text);
        for (int i = 0; i < cards.Length; i++)
        {
            string title = AutomationProperties.GetName(cards[i]);
            Assert.Contains($"第 {8 + i} 组", title);
            Assert.Contains(SignatureArt.GestureName(7 + i), title);
            Assert.AreEqual((i + 1).ToString(), AutomationProperties.GetAcceleratorKey(cards[i]));
            Assert.DoesNotContain("已选", title);
            var number = (TextBlock)cards[i].Template.FindName("Number", cards[i]);
            var shortcut = (TextBlock)cards[i].Template.FindName("Shortcut", cards[i]);
            Assert.AreEqual((8 + i).ToString(), number.Text);
            Assert.IsTrue(shortcut.IsVisible);
            Assert.AreEqual($"按 {1 + i}", shortcut.Text);
        }
        studio.NameInput.Text = "";
        Assert.IsTrue(cards.All(c => !c.IsEnabled));
        studio.NameInput.Text = "Sky 2";
        studio.WeightSlider.Value = 115;
        await Until(() => cards.All(c => c.IsEnabled));
        Assert.Contains("第 8 组", AutomationProperties.GetName(cards[0]));
        Assert.IsNotNull(studio.ReferenceInk.Source);
        Click(cards[6]);
        await Until(() => studio.ApplyButton.IsEnabled);
        Assert.AreEqual(new SignatureRecipe("Sky 2", SignatureKind.Gesture, 13, 115), studio.Recipe);
        Click(studio.OverviewButton);
        await Until(() => cards[0].IsEnabled);
        Assert.Contains("第 1 组", AutomationProperties.GetName(cards[0]));
        Assert.Contains("14", studio.ReferenceLabel.Text);
        Click(next);
        await Until(() => cards[6].IsEnabled);
        Assert.Contains("已选", AutomationProperties.GetName(cards[6]));
        Click(previous);
        await Until(() => cards[0].IsEnabled);
        Assert.Contains("第 1 组", AutomationProperties.GetName(cards[0]));
    });

    [TestMethod]
    [DataRow(Key.D1, 7)]
    [DataRow(Key.NumPad7, 13)]
    public void PageKeysStayInBoundsAndNumbersSelectLocalSlots(Key key, int variant) => InStudio(async studio =>
    {
        var original = new SignatureRecipe("Aster", SignatureKind.Seal, 11, 110);
        studio.Restore(original);
        await Until(() => studio.ApplyButton.IsEnabled);
        Assert.IsFalse(KeyDown(studio, Key.PageDown));
        Click(studio.OverviewButton);
        var cards = Cards(studio);
        await Until(() => cards[0].IsEnabled);
        Assert.IsTrue(KeyDown(cards[0], Key.PageDown));
        Assert.IsTrue(KeyDown(studio, Key.PageDown));
        await Until(() => cards[0].IsEnabled);
        Assert.IsNotNull(studio.ReferenceInk.Source);
        Assert.Contains("第 8 组", AutomationProperties.GetName(cards[0]));
        Assert.IsFalse(KeyDown(studio.NameInput, key));
        Assert.IsTrue(KeyDown(studio, Key.Escape));
        await Until(() => studio.ApplyButton.IsEnabled);
        Assert.AreEqual(original, studio.Recipe);
        Click(studio.OverviewButton);
        Assert.IsTrue(KeyDown(studio, Key.PageDown));
        Assert.IsTrue(KeyDown(studio, Key.PageUp));
        await Until(() => cards[0].IsEnabled);
        Assert.Contains("第 1 组", AutomationProperties.GetName(cards[0]));
        Assert.IsTrue(KeyDown(studio, Key.PageDown));
        await Until(() => cards[6].IsEnabled);
        Assert.IsTrue(KeyDown(cards[0], key));
        await Until(() => studio.ApplyButton.IsEnabled);
        Assert.AreEqual(original with { Variant = variant, Kind = SignatureKind.Gesture }, studio.Recipe);
    });

    [TestMethod]
    public void UnavailableSecondPageKeepsTheReferenceAndAllowsPagingBack() => InStudio(async studio =>
    {
        studio.Restore(new("Nova", SignatureKind.Gesture, 2, 100));
        await Until(() => studio.ApplyButton.IsEnabled);
        Click(studio.OverviewButton);
        var cards = Cards(studio);
        await Until(() => cards[0].IsEnabled);
        Click(studio.NextPage);
        await Until(() => studio.Note.Text.Length > 0);
        Assert.IsTrue(studio.OverviewCards.IsVisible);
        Assert.IsNotNull(studio.ReferenceInk.Source);
        Assert.IsTrue(cards.All(c => !c.IsEnabled));
        Assert.IsTrue(KeyDown(studio, Key.D1));
        Assert.AreEqual(2, studio.Recipe.Variant);
        Assert.IsTrue(KeyDown(studio, Key.PageUp));
        await Until(() => cards[2].IsEnabled);
        Assert.Contains("已选", AutomationProperties.GetName(cards[2]));
    }, (name, kind, group, weight, edge) => group >= 7
        ? throw new InvalidOperationException("Unavailable page")
        : SignatureArt.Create(name, kind, group, weight, edge));

    [TestMethod]
    public void PhotoProofUsesCurrentLayoutAndShowsActualInkDetailWithoutWriting() => InStudio(async studio =>
    {
        using var ws = new TestWorkspace();
        var input = FramingTests.Sample(ws);
        var photo = FramePhoto.Load(input, 500);
        File.Delete(input.FullPath); // A proof must work from the existing preview alone.
        Assert.IsFalse(studio.ProofButton.IsVisible);
        var style = new FrameStyle(FrameTemplate.Signature, Border: 6, Paper: FramePaper.Charcoal,
            Signature: "10 / 25", MarkScale: 125, Ratio: FrameRatio.Square, CollectorsPrint: true);
        studio.SetProof(photo, style);
        studio.Restore(new("秋山", SignatureKind.Gesture, 4, 115));
        await Until(() => studio.ApplyButton.IsEnabled);
        Assert.IsTrue(studio.ProofButton.IsVisible);
        Click(studio.ProofButton);
        await Until(() => studio.PrintProof.Source != null);
        var result = (BitmapSource)studio.PrintProof.Source;
        Assert.AreEqual(result.PixelHeight, result.PixelWidth);
        Assert.IsNotNull(studio.InkDetail.Source);
        Assert.IsGreaterThanOrEqualTo(720, ((BitmapSource)studio.InkDetail.Source).PixelWidth);
        Assert.AreEqual(125, studio.ProofScale);
        studio.UpdateLayout();
        Assert.IsGreaterThan(70d, studio.PrintProof.ActualHeight);
        Assert.IsGreaterThan(70d, studio.InkDetail.ActualWidth);
        studio.ProofSize.Value = 145;
        Assert.AreEqual(145, studio.ProofScale);
        studio.Choices.SelectedIndex = 3;
        await Until(() => studio.PrintProof.Source != null && studio.PrintProof.Source != result);
        Assert.AreEqual(FrameInk.Original, studio.Ink);
        var expected = FrameRenderer.Render(photo, style with { Mark = studio.SelectedMark(), MarkScale = 145, MarkInk = studio.Ink });
        static byte[] Pixels(BitmapSource image)
        {
            var bytes = new byte[image.PixelWidth * image.PixelHeight * 4];
            image.CopyPixels(bytes, image.PixelWidth * 4, 0);
            return bytes;
        }
        CollectionAssert.AreEqual(Pixels(expected), Pixels((BitmapSource)studio.PrintProof.Source));
        Click(studio.OverviewButton);
        Assert.IsFalse(studio.ProofButton.IsVisible);
        await Until(() => Cards(studio)[1].IsEnabled);
        Click(Cards(studio)[1]);
        await Until(() => studio.PrintProof.IsVisible && studio.PrintProof.Source != null);
        Assert.AreEqual(145, studio.ProofScale);
        studio.NameInput.Text = "";
        Assert.IsNull(studio.PrintProof.Source);
        Assert.IsNull(studio.InkDetail.Source);
        Assert.IsEmpty(Directory.GetFiles(ws.Root));
    });

    [TestMethod]
    public void ProofSwapsBothPrintsAndEditableSettingsWithoutRenderingAgain() => InStudio(async studio =>
    {
        using var ws = new TestWorkspace();
        var input = FramingTests.Sample(ws);
        studio.SetProof(FramePhoto.Load(input, 500), new FrameStyle(FrameTemplate.Signature, MarkScale: 165));
        File.Delete(input.FullPath);
        var first = new SignatureRecipe("松风", SignatureKind.Seal, 4, 115);
        var second = new SignatureRecipe("Cloud", SignatureKind.Gesture, 11, 75);
        studio.Restore(first);
        Click(studio.ProofButton);
        Assert.IsFalse(studio.PinProof.IsEnabled || studio.SwapProof.IsEnabled);
        await Until(() => studio.PrintProof.Source != null);
        var print = studio.PrintProof.Source;
        var detail = studio.InkDetail.Source;
        Click(studio.PinProof);
        Assert.IsFalse(studio.SwapProof.IsEnabled);
        studio.Restore(second);
        studio.ProofSize.Value = 90;
        studio.ProofInk.SelectedIndex = (int)FrameInk.Vermilion;
        await Until(() => studio.SwapProof.IsEnabled);
        var other = studio.PrintProof.Source;
        Click(studio.SwapProof);
        Assert.AreSame(print, studio.PrintProof.Source);
        Assert.AreSame(detail, studio.InkDetail.Source);
        Assert.AreEqual(first, studio.Recipe);
        Assert.AreEqual(165, studio.ProofScale);
        Assert.AreEqual(FrameInk.Original, studio.Ink);
        Assert.AreEqual(3, studio.Choices.SelectedIndex);
        Assert.IsTrue(studio.ApplyButton.IsEnabled && studio.SaveButton.IsEnabled);
        Click(studio.SwapProof);
        Assert.AreEqual(second, studio.Recipe);
        Assert.AreEqual(90, studio.ProofScale);
        Assert.AreEqual(FrameInk.Vermilion, studio.Ink);
        Assert.AreSame(other, studio.PrintProof.Source);
        await Task.Delay(250);
        Assert.AreSame(other, studio.PrintProof.Source);
        Click(studio.SwapProof);
        studio.Choices.SelectedIndex = 0;
        Assert.AreEqual(FrameInk.Auto, studio.Ink);
        Assert.IsEmpty(Directory.GetFiles(ws.Root));
    });

    [TestMethod]
    public void ProofCanReplacePinnedChoiceAndSurvivesOverviewWithoutStaleSwaps() => InStudio(async studio =>
    {
        using var ws = new TestWorkspace();
        studio.SetProof(FramePhoto.Load(FramingTests.Sample(ws), 480), new FrameStyle(FrameTemplate.Signature));
        studio.NameInput.Text = "Echo";
        Click(studio.ProofButton);
        await Until(() => studio.PinProof.IsEnabled);
        Click(studio.PinProof);
        studio.ProofSize.Value = 130;
        Assert.IsFalse(studio.PinProof.IsEnabled || studio.SwapProof.IsEnabled);
        await Until(() => studio.SwapProof.IsEnabled);
        Click(studio.PinProof);
        var replacement = studio.PrintProof.Source;
        studio.NameInput.Text = "";
        Assert.IsFalse(studio.PinProof.IsEnabled || studio.SwapProof.IsEnabled);
        studio.NameInput.Text = "Tide";
        Click(studio.OverviewButton);
        Assert.IsFalse(studio.SwapProof.IsVisible);
        await Until(() => Cards(studio)[2].IsEnabled);
        Click(Cards(studio)[2]);
        await Until(() => studio.SwapProof.IsEnabled);
        Click(studio.SwapProof);
        Assert.AreSame(replacement, studio.PrintProof.Source);
        Assert.AreEqual("Echo", studio.Recipe.Name);
        Assert.AreEqual(130, studio.ProofScale);
        Click(studio.ProofButton);
        Assert.IsFalse(studio.SwapProof.IsVisible);
        Assert.IsFalse(studio.SwapProof.IsEnabled);
    });

    [TestMethod]
    public void ProofKeepsCustomInkAndNeverPrintsAStaleName() => InStudio(async studio =>
    {
        using var ws = new TestWorkspace();
        var photo = FramePhoto.Load(FramingTests.Sample(ws), 480);
        var style = new FrameStyle(FrameTemplate.Signature, Paper: FramePaper.Charcoal,
            MarkInk: FrameInk.Vermilion, Mark: SignatureArt.Create("Sky", SignatureKind.Gesture, 0, 100));
        studio.SetProof(photo, style);
        studio.Restore(new("Sky", SignatureKind.Gesture, 0, 100));
        Click(studio.ProofButton);
        await Until(() => studio.PrintProof.Source != null);
        Assert.AreEqual(FrameInk.Vermilion, studio.Ink);
        studio.ProofInk.SelectedIndex = (int)FrameInk.Auto;
        studio.NameInput.Text = "Fresh";
        studio.ProofSize.Value = 140;
        studio.WeightSlider.Value = 85;
        Assert.IsNull(studio.PrintProof.Source);
        await Until(() => studio.PrintProof.Source != null);
        Assert.AreEqual(FrameInk.Auto, studio.Ink);
        Assert.AreEqual(new SignatureRecipe("Fresh", SignatureKind.Gesture, 0, 85), studio.Recipe);
        studio.ProofInk.SelectedIndex = (int)FrameInk.Vermilion;
        studio.NameInput.Text = "";
        studio.ProofSize.Value = 85;
        await Task.Delay(200);
        Assert.IsNull(studio.PrintProof.Source);
        Assert.IsNull(studio.InkDetail.Source);
        Assert.Contains("输入名字", studio.ProofPrompt.Text);
        studio.NameInput.Text = "Cloud";
        await Until(() => studio.PrintProof.Source != null);
        Assert.AreEqual(FrameInk.Vermilion, studio.Ink);
        Click(studio.ProofButton);
        Assert.IsTrue(studio.LargePreview.IsVisible);
        Assert.IsNull(studio.PrintProof.Source);
        Assert.IsNull(studio.Mark);
    });

    [TestMethod]
    public void FailedLayoutDoesNotPreventSavingTheSignature() => InStudio(async studio =>
    {
        using var ws = new TestWorkspace();
        var photo = FramePhoto.Load(FramingTests.Sample(ws), 480);
        studio.SetProof(photo, new FrameStyle(FrameTemplate.Signature, Signature: "One\nTwo"));
        studio.NameInput.Text = "Sky";
        Click(studio.ProofButton);
        await Until(() => studio.ProofPrompt.Text.Contains("文字"));
        Assert.IsNull(studio.PrintProof.Source);
        Assert.IsTrue(studio.SaveButton.IsEnabled);
        Assert.IsNotNull(studio.SelectedMark());
        Click(studio.ProofButton);
        Assert.IsTrue(studio.PaperSamples.IsVisible);
    });

    private static Button[] Cards(SignatureWindow studio) =>
        studio.OverviewCards.Children.OfType<Button>().ToArray();

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [DllImport("user32.dll")]
    private static extern bool GetKeyboardState([Out] byte[] state);

    [DllImport("user32.dll")]
    private static extern bool SetKeyboardState(byte[] state);

    // Only the fixture STA's input queue; never send keys or yield with the synthetic state set.
    private static void WithThreadKeys(byte[] state, Action dispatch)
    {
        var saved = new byte[256];
        Assert.IsTrue(GetKeyboardState(saved));
        Assert.IsTrue(SetKeyboardState(state));
        try { dispatch(); }
        finally { Assert.IsTrue(SetKeyboardState(saved)); }
    }

    private static bool KeyDown(UIElement studio, Key key)
    {
        bool handled = false;
        WithThreadKeys(new byte[256], () => handled = RaiseKey(studio, key));
        return handled;
    }

    private static bool RaiseKey(UIElement studio, Key key)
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
