using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Vestige.Tests;

[TestClass]
[DoNotParallelize]
public class LocalizationTests
{
    [STATestMethod]
    public void MainWindowLocalizesMenusAndAccessibleLabelsAtStartup()
    {
        var temp = Directory.CreateTempSubdirectory("Vestige-Menu-");
        try
        {
            foreach (bool english in new[] { true, false })
            {
                Ui.Initialize(english ? LanguagePreference.English : LanguagePreference.Chinese);
                var window = new MainWindow(null, new Library.ReviewStore(Path.Combine(temp.FullName, "review.db")));
                try
                {
                    Assert.AreEqual(english ? "Choose RAW to develop…" : "选择 RAW 调色…", window.OpenRawDevelopButton.Header);
                    Assert.AreEqual(english ? "Import from card…" : "读卡器导入…", window.CardImportButton.Header);
                    Assert.AreEqual(english ? "Choose a photo folder" : "选择照片文件夹",
                        System.Windows.Automation.AutomationProperties.GetName(window.EmptyOpenButton));
                    Assert.AreEqual(english ? "Review rejects" : "复查淘汰项", window.RecycleRejectedButton.Content);
                    Assert.IsNotNull(window.FindName("LanguageMenu"));
                }
                finally { window.Close(); }
            }
        }
        finally
        {
            Ui.Initialize(LanguagePreference.Chinese);
            temp.Delete(true);
        }
    }

    [STATestMethod]
    public void BothEmbeddedGuidesOpenAndContainContextualHelp()
    {
        try
        {
            foreach (var language in new[] { LanguagePreference.English, LanguagePreference.Chinese })
            {
                Ui.Initialize(language);
                var guide = new UserGuide();
                try
                {
                    Assert.IsGreaterThanOrEqualTo(11, guide.Topics.Items.Count);
                    foreach (var chapter in new[] { "自动与手动调色", "装裱与署名" })
                    {
                        guide.Topics.SelectedItem = Ui.Text(chapter);
                        Assert.AreEqual(Ui.Text(chapter), guide.Topics.SelectedItem);
                        Assert.IsGreaterThan(100, guide.Chapter.Text.Length);
                    }
                }
                finally { guide.Close(); }
            }
        }
        finally { Ui.Initialize(LanguagePreference.Chinese); }
    }

    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void WorkspacesUseLocalizedActionsAndEscapeShortcut(bool english)
    {
        using var ws = new TestWorkspace();
        var file = FramingTests.Sample(ws);
        try
        {
            Ui.Initialize(english ? LanguagePreference.English : LanguagePreference.Chinese);
            var editor = new DevelopWindow(file);
            try
            {
                Assert.AreEqual(english ? "Auto" : "自动调色", editor.AutoTone.Content);
                var mode = (System.Windows.Controls.ListBoxItem)editor.CurveChannels.Items[0];
                Assert.AreEqual(english ? "Parametric" : "参数曲线", mode.Content);
                // The five labels must fit above the plot without horizontal scrolling.
                editor.CurveChannels.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
                Assert.IsGreaterThan(0d, editor.CurveChannels.DesiredSize.Width);
                Assert.IsLessThanOrEqualTo(editor.CurvePlot.Width, editor.CurveChannels.DesiredSize.Width);
                Assert.AreEqual(english ? @"Toggle original and edited view (\)" : @"切换原图与调整效果 (\)", editor.Compare.ToolTip);
            }
            finally { editor.Close(); }
            var frame = new FrameWindow([file], presetPath: Path.Combine(ws.Root, "presets.json"),
                taskStore: new Library.PhotoTaskStore(Path.Combine(ws.Root, "tasks")));
            try
            {
                Assert.AreEqual(english ? "Save copy" : "保存副本", frame.SaveOne.Content);
                Assert.AreEqual(english ? "Settings" : "参数", System.Windows.Automation.AutomationProperties.GetName(frame.ParametersInput));
                Assert.AreEqual(System.Windows.TextWrapping.Wrap, frame.ExportNote.TextWrapping);
                StringAssert.Contains(frame.ExportNote.Text, english ? "up to 8" : "最多保留 8 项");
                StringAssert.Contains(frame.ExportNote.Text, english ? "date and time taken" : "拍摄时间");
                StringAssert.Contains(frame.ExportNote.Text, english ? "no GPS coordinates or serial numbers" : "不保留 GPS 位置或序列号");
                frame.TitleInput.Text = "打开文件夹";
                Assert.AreEqual("打开文件夹", frame.TitleInput.Text);
            }
            finally { frame.Close(); }
        }
        finally { Ui.Initialize(LanguagePreference.Chinese); }
    }

    [TestMethod]
    public void FrameMetadataSentencesFollowTheInterfaceLanguage()
    {
        try
        {
            Ui.Initialize(LanguagePreference.English);
            Assert.AreEqual("Sample values · Settings. Manual entries apply to the batch. Originals are unchanged. Select camera settings or enter them manually.",
                FrameWindow.MetadataHint(["参数"], true));
            Assert.AreEqual("Read EXIF from each photo. Manual entries apply to the batch. Originals are unchanged.",
                FrameWindow.MetadataHint([], false));
            Ui.Initialize(LanguagePreference.Chinese);
            Assert.AreEqual("示例值 · 参数。手填内容整批共用，不修改原片。请勾选拍摄参数，或直接手填。",
                FrameWindow.MetadataHint(["参数"], true));
        }
        finally { Ui.Initialize(LanguagePreference.Chinese); }
    }

    [TestMethod]
    public async Task ResumeChineseTaskInEnglishWithoutChangingEventKeysOrFileNames()
    {
        using var ws = new TestWorkspace();
        const string operation = "批量调色同步";
        var file = FramingTests.Sample(ws, "打开文件夹.jpg");
        string digest = await Library.PhotoTaskFingerprint.ComputeAsync(file.FullPath, default);
        var store = new Library.PhotoTaskStore(Path.Combine(ws.Root, "tasks"));
        var archive = new Library.DevelopArchive(ws.DatabasePath);
        var settings = new Imaging.DevelopSettings(Exposure: 25);
        string payload = JsonSerializer.Serialize(new
        {
            Sync = true,
            Groups = (int)Imaging.SyncGroup.Tones,
            Settings = Convert.ToBase64String(Imaging.DevelopRecipe.Encode(settings))
        });
        store.Save(new("test", operation, null, payload, DateTimeOffset.Now, DateTimeOffset.Now,
            [new(file.Name, file.FullPath, file.Length, file.ModifiedTicks, "pending", SourceDigest: digest)]));
        try
        {
            Ui.Initialize(LanguagePreference.English);
            var task = store.LoadPending().Single();
            var progress = new List<Library.TaskProgress>();
            var batch = await Library.PhotoTaskRecovery.ResumeAsync(task, store, progress.Add, default,
                new Library.ProcessedLibrary(Path.Combine(ws.Root, "output.db")), archive);
            Assert.AreEqual(1, batch.Succeeded);
            Assert.IsEmpty(store.LoadPending());
            Assert.AreEqual(operation, progress[1].Operation);
            Assert.AreEqual("项目已完成", progress[1].Phase);
            Assert.AreEqual(1, progress[1].CurrentNumber);
            StringAssert.Contains(batch.Rows.Single(), file.Name);
            StringAssert.Contains(batch.GetSummary(task.Operation, false).Describe(), "Batch edit sync");
            string output = Imaging.FrameExport.Destination(file, ws.Root);
            Ui.Initialize(LanguagePreference.Chinese);
            Assert.AreEqual(output, Imaging.FrameExport.Destination(file, ws.Root));
            Assert.AreEqual(settings, archive.Load(Library.DevelopArchive.Key(file.FullPath, digest))!.State.Current);
            StringAssert.Contains(batch.GetSummary(task.Operation, false).Describe(), operation);
        }
        finally { Ui.Initialize(LanguagePreference.Chinese); }
    }

    [TestMethod]
    public void SystemUsesWindowsDisplayLanguageUnlessOverridden()
    {
        Assert.IsFalse(LanguagePreference.System.UsesEnglish(new CultureInfo("zh-CN")));
        Assert.IsFalse(LanguagePreference.System.UsesEnglish(new CultureInfo("zh-TW")));
        Assert.IsTrue(LanguagePreference.System.UsesEnglish(new CultureInfo("en-GB")));
        Assert.IsTrue(LanguagePreference.System.UsesEnglish(new CultureInfo("de-DE")));
        Assert.IsTrue(LanguagePreference.English.UsesEnglish(new CultureInfo("zh-CN")));
        Assert.IsFalse(LanguagePreference.Chinese.UsesEnglish(new CultureInfo("en-US")));
    }

    [TestMethod]
    public void PreferenceSurvivesRestartAndIgnoresUnknownOrOversizedValues()
    {
        var temp = Directory.CreateTempSubdirectory("Vestige-Language-");
        try
        {
            var settings = new LanguageSettings(temp.FullName);
            Assert.AreEqual(LanguagePreference.System, settings.Read());
            foreach (var choice in new[] { LanguagePreference.English, LanguagePreference.Chinese, LanguagePreference.System })
            {
                settings.Save(choice);
                Assert.AreEqual(choice, new LanguageSettings(temp.FullName).Read());
            }
            var file = temp.GetFiles().Single();
            foreach (var invalid in new[] { "unknown", "2", "en" + new string(' ', 128) })
            {
                File.WriteAllText(file.FullName, invalid);
                Assert.AreEqual(LanguagePreference.System, settings.Read());
            }
        }
        finally { temp.Delete(true); }
    }

    [TestMethod]
    public void EnglishCommandsMatchRecoveryAndDistinguishCurveFromFrameSettings()
    {
        var english = new UiStrings(true);
        string recovery = english.Text("批量任务恢复");
        Assert.AreEqual("Resume batch tasks", recovery);
        Assert.AreEqual(recovery + "…", english.Text("恢复批量任务…"));
        Assert.AreEqual(recovery + " · Vestige", english.Text("恢复批量任务 · Vestige"));
        StringAssert.StartsWith(english.Text("已取消 · 已保存 0 张，未创建导出任务。"), english.Text("已取消 · "));
        Assert.AreEqual("Parametric", english.Text("参数曲线"));
        Assert.AreEqual("Settings", english.Text("参数"));

        using var guide = new StreamReader(typeof(Ui).Assembly.GetManifestResourceStream("Vestige.UserGuide.en.md")!);
        string text = guide.ReadToEnd();
        StringAssert.Contains(text, "File → " + english.Text("恢复批量任务…"));
        StringAssert.Contains(text, "File → " + english.Text("选择 RAW 调色…"));
        StringAssert.Contains(text, english.Text("参数曲线"));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void MissingAndAmbiguousRawErrorsUseTheFullLocalizedMenuCommand(bool english)
    {
        using var ws = new TestWorkspace();
        var jpeg = new Library.PhotoFile("photo.jpg", ws.CreateFile("photo.jpg"), 3, 0);
        try
        {
            Ui.Initialize(english ? LanguagePreference.English : LanguagePreference.Chinese);
            string command = english ? "File → Choose RAW to develop…" : "文件 → 选择 RAW 调色…";
            var missing = Assert.Throws<FileNotFoundException>(() => Library.PhotoSelection.RawForDevelop(jpeg));
            StringAssert.Contains(missing.Message, command);
            ws.CreateFile("photo.NEF");
            ws.CreateFile("photo.CR3");
            var ambiguous = Assert.Throws<InvalidDataException>(() => Library.PhotoSelection.RawForDevelop(jpeg));
            StringAssert.Contains(ambiguous.Message, command);
        }
        finally { Ui.Initialize(LanguagePreference.Chinese); }
    }

    [TestMethod]
    public void OnlyTemplatesAreTranslatedNotUserData()
    {
        var english = new UiStrings(true);
        var chinese = new UiStrings(false);
        Assert.AreEqual("Open folder", english.Text("打开文件夹"));
        Assert.AreEqual("打开文件夹", chinese.Text("打开文件夹"));
        Assert.AreEqual("新控件", english.Text("新控件"));
        const string name = "打开文件夹 {0}.jpg";
        Assert.AreEqual("Focus: " + name, english.Format($"焦点：{name}"));
        Assert.AreEqual("焦点：" + name, chinese.Format($"焦点：{name}"));
        Assert.AreEqual("未译：" + name, english.Format($"未译：{name}"));
    }

    [TestMethod]
    public void AllEnglishEntriesAreUniqueAndPreserveEveryFormatSpecifier()
    {
        static string[] Placeholders(string text) => Regex.Matches(text, @"\{\d+[^}]*\}")
            .Select(match => match.Value).Order(StringComparer.Ordinal).ToArray();
        using var stream = typeof(Ui).Assembly.GetManifestResourceStream("Vestige.English.json")!;
        using var catalog = JsonDocument.Parse(stream);
        var seen = new HashSet<string>();
        foreach (var entry in catalog.RootElement.EnumerateObject())
        {
            Assert.IsTrue(seen.Add(entry.Name), entry.Name);
            string translated = entry.Value.GetString()!;
            Assert.IsFalse(string.IsNullOrWhiteSpace(translated), entry.Name);
            CollectionAssert.AreEqual(Placeholders(entry.Name), Placeholders(translated), entry.Name);
            Assert.AreEqual(CompositeFormat.Parse(entry.Name).MinimumArgumentCount,
                CompositeFormat.Parse(translated).MinimumArgumentCount, entry.Name);
        }
    }
}
