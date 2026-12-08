using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
public sealed class ImageFormatsTests
{
    [TestMethod]
    [DataRow(".jpg")]
    [DataRow(".JPEG")]
    [DataRow(".Png")]
    [DataRow(".bmp")]
    [DataRow(".gif")]
    [DataRow(".tif")]
    [DataRow(".TIFF")]
    public void SupportsDocumentedExtensionsIgnoringCase(string extension)
    {
        Assert.IsTrue(ImageFormats.Supports(extension));
    }

    [TestMethod]
    [DataRow(".arw")]
    [DataRow(".webp")]
    [DataRow(".heic")]
    [DataRow(".txt")]
    [DataRow("")]
    [DataRow("jpg")]
    [DataRow(".jpg.tmp")]
    public void RejectsUnsupportedOrIncompleteExtensions(string extension)
    {
        Assert.IsFalse(ImageFormats.Supports(extension));
    }
}
