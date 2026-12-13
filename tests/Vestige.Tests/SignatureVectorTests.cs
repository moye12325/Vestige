using System.Globalization;
using System.Xml.Linq;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public class SignatureVectorTests
{
    [TestMethod]
    [DataRow("Luna & Fern")]
    [DataRow("山川")]
    public void ExportContainsOnlyOutlinesWithSameCanvasAsPng(string name)
    {
        using var ws = new TestWorkspace();
        using var culture = new CultureScope("fr-FR");
        XNamespace svg = "http://www.w3.org/2000/svg";
        foreach (var kind in Enum.GetValues<SignatureKind>())
        foreach (int variant in kind == SignatureKind.Gesture ? Enumerable.Range(0, 14) : new[] { 0, 1, 2, 6 })
        {
            var file = Path.Combine(ws.Root, $"{kind}-{variant}.svg");
            var recipe = new SignatureRecipe(name, kind, variant, 130);
            SignatureArt.SaveVector(file, recipe);
            var mark = SignatureArt.Create(name, kind, variant, 130);
            var xml = XElement.Load(file);
            Assert.AreEqual(svg + "svg", xml.Name);
            Assert.AreEqual($"0 0 {mark.PixelWidth} {mark.PixelHeight}", (string?)xml.Attribute("viewBox"));
            Assert.IsTrue(xml.Elements().Any());
            foreach (var path in xml.Descendants())
            {
                Assert.AreEqual(svg + "path", path.Name);
                Assert.IsNotNull(path.Attribute("fill"));
                string data = path.Attribute("d")!.Value;
                Assert.IsTrue(data.StartsWith('M') && data.Contains('Z'));
                Assert.IsFalse(System.Windows.Media.Geometry.Parse(data).Bounds.IsEmpty);
            }
            Assert.DoesNotContain(name, File.ReadAllText(file));
        }
    }

    [TestMethod]
    public void NeverOverwriteFilesOrSaveVectorDataAsPng()
    {
        using var ws = new TestWorkspace();
        var file = ws.CreateFile("ink.SVG");
        var recipe = new SignatureRecipe("April", SignatureKind.Gesture, 3, 115);
        Assert.Throws<IOException>(() => SignatureArt.SaveVector(file, recipe));
        Assert.Throws<InvalidDataException>(() => SignatureArt.SaveVector(Path.ChangeExtension(file, ".png"), recipe));
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, File.ReadAllBytes(file));
        CollectionAssert.AreEqual(new[] { file }, Directory.GetFiles(ws.Root));
    }

    private sealed class CultureScope : IDisposable
    {
        private readonly CultureInfo previous = CultureInfo.CurrentCulture;
        public CultureScope(string name) => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);
        public void Dispose() => CultureInfo.CurrentCulture = previous;
    }
}
