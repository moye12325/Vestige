using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Drawing.Imaging;
using VestigeAiLab;

[TestClass]
public class ShootChartTests
{
    private DirectoryInfo root = null!;
    [TestInitialize] public void Init() => root=Directory.CreateTempSubdirectory();
    [TestCleanup] public void Cleanup() => root.Delete(true);

    private void Chart(string name,int width,int height,Func<int,int,Color> color)
    {
        using var image=new Bitmap(width,height,PixelFormat.Format24bppRgb);
        for(int y=0;y<height;y++) for(int x=0;x<width;x++) image.SetPixel(x,y,color(x,y));
        image.Save(Path.Combine(root.FullName,name+".png"),ImageFormat.Png);
    }

    [TestMethod]
    public void OppositeColorShiftsMustNotCancelInReview()
    {
        Chart("mixed",256,128,(x,_)=>x<128 ? Color.FromArgb(160,120,80) : Color.FromArgb(80,120,160));
        var catalog=ShootCatalog.Scan(root.FullName,20,false,default);
        var decision=new ShootDecision([new(1,0,0,20,0,"white",95,"balance")],[],[],[]);
        var draft=decision.Bind(catalog,new(10,[],[],[]));
        var row=ShootPreview.Render(catalog,draft,(_,_,_,bytes)=>{
            using var stream=new MemoryStream(bytes);
            using var pair=new Bitmap(stream);
            int RB(int x) { var c=pair.GetPixel(x,64); return c.R-c.B; }
            Assert.AreEqual(16,RB(320)-RB(64));
            Assert.AreEqual(-16,RB(448)-RB(192));
        },default).Results.Single();
        Assert.AreEqual(0d,row.RedBlueShift);
        Assert.AreEqual(0d,row.NewHigh+row.NewLow);
        Assert.AreEqual(16d,row.RedBlueDriftWarning);
        Assert.IsTrue(row.Risk,"Opposite shifts of 16 codes must trigger inspection even when their signed mean is zero");
    }

    [TestMethod]
    public void GreySeriesNarrowsSpreadWithoutTintClippingOrTextureLoss()
    {
        foreach(int level in new[]{96,120,144})
            Chart($"grey{level}",160,96,(x,y)=>{
                int v=level+((x+y)%2==0 ? 4 : -4);
                return Color.FromArgb(v,v,v);
            });
        var catalog=ShootCatalog.Scan(root.FullName,20,false,default);
        var draft=Shoot.Curate(catalog,new(10,[],[],[]));
        var proof=ShootPreview.Render(catalog,draft,(_,_,_,_)=>{},default);
        var rows=proof.Results;
        Assert.HasCount(3,rows);
        double spread=rows.Max(x=>x.After.Mean)-rows.Min(x=>x.After.Mean);
        Assert.AreEqual(48d,rows.Max(x=>x.Before.Mean)-rows.Min(x=>x.Before.Mean));
        Assert.IsLessThan(48d,spread);
        foreach(var row in rows)
        {
            Assert.AreEqual(0d,row.RedBlueShift);
            Assert.AreEqual(0d,row.NewHigh+row.NewLow);
            Assert.IsGreaterThanOrEqualTo(.8*row.Before.Edge,row.After.Edge);
            Assert.IsLessThanOrEqualTo(row.Before.Noise+1,row.After.Noise);
            Assert.IsNull(row.RedBlueDriftWarning);
            Assert.IsFalse(row.Risk);
        }
        Console.WriteLine($"Grey range 48 -> {spread:F3}; max noise delta {rows.Max(x=>x.After.Noise-x.Before.Noise):F3}; min edge ratio {rows.Min(x=>x.After.Edge/x.Before.Edge):F3}");
    }

    [TestMethod]
    public void HighlightRollOffAndShadowWarningOnSplitChart()
    {
        Chart("split",128,128,(x,y)=>{
            int dark=12+(y%2);
            return x<64 ? Color.FromArgb(236,155,72) : Color.FromArgb(dark,dark,dark);
        });
        var catalog=ShootCatalog.Scan(root.FullName,20,false,default);
        ProofRow Trial(int exposure,int protect)
        {
            var decision=new ShootDecision([new(1,exposure,protect,0,0,"none",90,"exposure")],[],[],[]);
            var draft=decision.Bind(catalog,new(10,[],[],[]));
            return ShootPreview.Render(catalog,draft,(_,_,_,_)=>{},default).Results.Single();
        }
        var bright=Trial(60,0);
        Assert.AreEqual(.5,bright.NewHigh);
        Assert.IsTrue(bright.Risk);
        Assert.AreEqual(0d,Trial(60,60).NewHigh);
        var dark=Trial(-60,0);
        Assert.AreEqual(.5,dark.NewLow);
        Assert.IsTrue(dark.Risk);
        Assert.AreEqual("no-region",dark.Retouch);
    }

    [TestMethod]
    public void WideAndTallChartsKeepEveryPixelAndCaptionInsidePaper()
    {
        foreach(var (w,h) in new[]{(64,1024),(1024,64)})
        foreach(string style in new[]{"white","dark"})
        {
            var pixels=new byte[w*h*3];
            new Random(w).NextBytes(pixels);
            var input=new Raster(w,h,pixels);
            using var photo=input.Bitmap();
            using var frame=input.Frame(style,10);
            Assert.AreEqual(w+16,frame.Width);
            Assert.AreEqual(h+46,frame.Height);
            var paper=frame.GetPixel(0,0);
            int ink=0,covered=0,outside=0;
            for(int y=0;y<frame.Height;y++) for(int x=0;x<frame.Width;x++)
            {
                var c=frame.GetPixel(x,y);
                if(x>=8 && x<w+8 && y>=8 && y<h+8)
                {
                    if(c!=photo.GetPixel(x-8,y-8)) covered++;
                }
                else if(c!=paper)
                {
                    ink++;
                    if(y<h+9 || y>=frame.Height-1 || x==0 || x==frame.Width-1) outside++;
                }
            }
            Assert.AreEqual(0,covered);
            Assert.IsGreaterThan(20,ink);
            Assert.AreEqual(0,outside);
        }
    }
}
