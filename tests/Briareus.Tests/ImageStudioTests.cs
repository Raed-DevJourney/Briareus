using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Media;
using System.Xml;
using Briareus.Tools.ImageStudio;
using Xunit;

namespace Briareus.Tests;

/// <summary>Exercises the shared raster, vector, icon, and file-safety workflows.</summary>
public sealed class ImageStudioTests
{
    /// <summary>Paints on a separate layer, replays a stroke, and erases its alpha.</summary>
    [Fact]
    public void Paint_UndoesAndRedoesLayerContent()
    {
        var document = RasterStudioDocument.Create(8, 8);
        var layer = document.AddLayer();
        var point = new Point(3.5, 3.5);
        var offset = (3 * 8 + 3) * 4;
        document.BeginEdit(layer);
        document.DrawSegment(layer, point, point, 3, Colors.Red, 1, erase: false);
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, document.Composite().Pixels[offset..(offset + 4)]);
        Assert.Same(layer, document.Undo());
        Assert.Equal(0, document.Composite().Pixels[offset + 3]);
        Assert.Same(layer, document.Redo());
        Assert.Equal(255, document.Composite().Pixels[offset + 3]);

        document.BeginEdit(layer);
        document.DrawSegment(layer, point, point, 3, Colors.Transparent, 1, erase: true);
        Assert.Equal(0, document.Composite().Pixels[offset + 3]);
    }

    /// <summary>Applies a color adjustment without changing the layer's alpha.</summary>
    [Fact]
    public void Grayscale_PreservesPremultipliedOpacity()
    {
        var document = new RasterStudioDocument(new StudioRaster(1, 1, [0, 0, 127, 127]));
        document.ApplyFilter(document.Layers[0], RasterStudioFilter.Grayscale, 0);

        Assert.Equal(new byte[] { 27, 27, 27, 127 }, document.Composite().Pixels);
        document.Layers[0].Opacity = 128;
        Assert.Equal(new byte[] { 14, 14, 14, 64 }, document.Composite().Pixels);
    }

    /// <summary>Resamples premultiplied colors without a dark transparency fringe.</summary>
    [Fact]
    public void Resize_SmoothAveragesPremultipliedChannels()
    {
        var raster = new StudioRaster(2, 1, [0, 0, 255, 255, 0, 0, 0, 0], 300);
        var output = ImageStudioImaging.Resize(raster, 1, 1, StudioResampling.Smooth);

        Assert.Equal(new byte[] { 0, 0, 128, 128 }, output.Pixels);
        Assert.Equal(300, output.Dpi);
        Assert.Equal((120, 60), ImageStudioImaging.Fit(400, 200, 120, 120));
    }

    /// <summary>Averages every source pixel an output pixel covers, so thin detail fades instead of vanishing or filling.</summary>
    [Theory]
    [InlineData(255, 0, 16)]
    [InlineData(0, 255, 239)]
    public void Resize_SmoothShrinkingAveragesTheWholeCoveredArea(byte stripe, byte background, int expected)
    {
        const int width = 512;
        var pixels = new byte[width * 4];
        for (var x = 0; x < width; x++)
        {
            var value = x % 32 is 15 or 16 ? stripe : background;
            pixels.AsSpan(x * 4, 3).Fill(value);
            pixels[x * 4 + 3] = 255;
        }

        var output = ImageStudioImaging.Resize(new StudioRaster(width, 1, pixels), 16, 1, StudioResampling.Smooth);

        for (var x = 0; x < 16; x++)
        {
            Assert.InRange(output.Pixels[x * 4], expected - 1, expected + 1);
            Assert.Equal(255, output.Pixels[x * 4 + 3]);
        }
    }

    /// <summary>Chooses the encoder from the file name the user typed and falls back to the dialog filter.</summary>
    [Theory]
    [InlineData("photo.JPG", "Png", "Jpeg")]
    [InlineData("photo.jpeg", "Png", "Jpeg")]
    [InlineData("scan.tif", "Png", "Tiff")]
    [InlineData("icon.png", "Jpeg", "Png")]
    [InlineData("notes.backup", "Bmp", "Bmp")]
    [InlineData("untitled", "Gif", "Gif")]
    public void FormatForPath_FollowsTheFileExtension(string path, string filter, string expected) =>
        Assert.Equal(Enum.Parse<StudioImageFormat>(expected),
            ImageStudioImaging.FormatForPath(path, Enum.Parse<StudioImageFormat>(filter)));

    /// <summary>Produces valid Windows icon directory entries and PNG payload offsets.</summary>
    [Fact]
    public void EncodeIcon_WritesMultiResolutionPngs()
    {
        RunOnSta(() =>
        {
            using var memory = new MemoryStream();
            ImageStudioImaging.EncodeIcon(new StudioRaster(1, 1, [11, 22, 33, 255]), [256, 16, 16],
                StudioResampling.Nearest, memory);
            using var reader = new BinaryReader(memory);
            memory.Position = 0;

            Assert.Equal(0, reader.ReadUInt16());
            Assert.Equal(1, reader.ReadUInt16());
            Assert.Equal(2, reader.ReadUInt16());
            Assert.Equal(16, reader.ReadByte());
            Assert.Equal(16, reader.ReadByte());
            memory.Position = 14;
            var firstSize = reader.ReadInt32();
            Assert.Equal(38, reader.ReadInt32());
            Assert.Equal(0, reader.ReadByte());
            Assert.Equal(0, reader.ReadByte());
            memory.Position = 30;
            Assert.True(reader.ReadInt32() > 0);
            Assert.Equal(38 + firstSize, reader.ReadInt32());
            Assert.Equal(new byte[] { 137, 80, 78, 71 }, reader.ReadBytes(4));
        });
    }

    /// <summary>Runs the native static SVG preview and exports correctly bounded pixels.</summary>
    [Fact]
    public void Svg_RendersAndRasterizesLocalMarkup()
    {
        RunOnSta(() =>
        {
            var preview = StudioSvg.Render(StudioSvg.Example);
            var raster = StudioSvg.Rasterize(preview, 64, 32);

            Assert.Equal((32, 32), (raster.Width, raster.Height));
            Assert.Equal(0, raster.Pixels[3]);
            Assert.Equal(255, raster.Pixels[(16 * 32 + 16) * 4 + 3]);
        });
    }

    /// <summary>Applies separate fill and stroke opacity instead of drawing both fully opaque.</summary>
    [Fact]
    public void Svg_AppliesFillAndStrokeOpacity()
    {
        RunOnSta(() =>
        {
            var raster = Rasterize("""
                <svg xmlns="http://www.w3.org/2000/svg" width="40" height="20">
                  <rect width="20" height="20" fill="#ff0000" fill-opacity="0.5" />
                  <line x1="30" y1="0" x2="30" y2="20" stroke="#0000ff" stroke-width="10" style="stroke-opacity:0.25" />
                </svg>
                """);

            Assert.InRange(Alpha(raster, 10, 10), 126, 130);
            Assert.InRange(raster.Pixels[(10 * 40 + 10) * 4 + 2], 126, 130);
            Assert.InRange(Alpha(raster, 30, 10), 62, 66);
        });
    }

    /// <summary>Leaves gaps in a dashed stroke and honors the dash offset.</summary>
    [Fact]
    public void Svg_DrawsDashedStrokes()
    {
        RunOnSta(() =>
        {
            var raster = Rasterize("""
                <svg xmlns="http://www.w3.org/2000/svg" width="100" height="20">
                  <line x1="0" y1="5" x2="100" y2="5" stroke="#000000" stroke-width="4" stroke-dasharray="10 10" />
                  <line x1="0" y1="15" x2="100" y2="15" stroke="#000000" stroke-width="4" stroke-dasharray="10 10" stroke-dashoffset="10" />
                </svg>
                """);

            Assert.Equal(255, Alpha(raster, 5, 5));
            Assert.Equal(0, Alpha(raster, 15, 5));
            Assert.Equal(0, Alpha(raster, 5, 15));
            Assert.Equal(255, Alpha(raster, 15, 15));
        });
    }

    /// <summary>Places a gradient in drawing coordinates when it declares user-space units, with its own transform.</summary>
    [Fact]
    public void Svg_PlacesUserSpaceGradients()
    {
        RunOnSta(() =>
        {
            var raster = Rasterize("""
                <svg xmlns="http://www.w3.org/2000/svg" width="100" height="20">
                  <defs>
                    <linearGradient id="across" gradientUnits="userSpaceOnUse" x1="0" y1="0" x2="100" y2="0">
                      <stop offset="0" stop-color="#000000" /><stop offset="1" stop-color="#ffffff" />
                    </linearGradient>
                    <linearGradient id="moved" gradientUnits="userSpaceOnUse" x1="0" y1="0" x2="50" y2="0" gradientTransform="translate(50 0)">
                      <stop offset="0" stop-color="#000000" /><stop offset="1" stop-color="#ffffff" />
                    </linearGradient>
                  </defs>
                  <rect x="50" y="0" width="50" height="10" fill="url(#across)" />
                  <rect x="50" y="10" width="50" height="10" fill="url(#moved)" />
                </svg>
                """);

            Assert.InRange(raster.Pixels[(5 * 100 + 75) * 4 + 2], 186, 197);
            Assert.InRange(raster.Pixels[(15 * 100 + 75) * 4 + 2], 122, 134);
        });
    }

    /// <summary>Uses the declared width and height as the natural size and scales the view box into it.</summary>
    [Fact]
    public void Svg_UsesDeclaredSizeAndScalesTheViewBox()
    {
        RunOnSta(() =>
        {
            const string shape = """<rect x="12" y="12" width="12" height="12" fill="#000000" />""";
            var preview = StudioSvg.Render($"""<svg xmlns="http://www.w3.org/2000/svg" width="48" height="48" viewBox="0 0 24 24">{shape}</svg>""");
            var raster = StudioSvg.Rasterize(preview, 48, 48);
            var relative = StudioSvg.Render($"""<svg xmlns="http://www.w3.org/2000/svg" width="100%" viewBox="0 0 24 24">{shape}</svg>""");
            var widthOnly = StudioSvg.Render($"""<svg xmlns="http://www.w3.org/2000/svg" width="96" viewBox="0 0 24 12">{shape}</svg>""");

            Assert.Equal((48d, 48d), (preview.Width, preview.Height));
            Assert.Equal(255, Alpha(raster, 36, 36));
            Assert.Equal(0, Alpha(raster, 12, 12));
            Assert.Equal((24d, 24d), (relative.Width, relative.Height));
            Assert.Equal((96d, 48d), (widthOnly.Width, widthOnly.Height));
        });
    }

    /// <summary>Names the attributes and style properties it does not draw instead of ignoring them silently.</summary>
    [Fact]
    public void Svg_ReportsWhatItDoesNotDraw()
    {
        RunOnSta(() =>
        {
            var preview = StudioSvg.Render("""
                <svg xmlns="http://www.w3.org/2000/svg" xmlns:tool="urn:example:tool" width="8" height="8" tool:label="ignored metadata">
                  <rect id="box" class="shape" width="8" height="8" stroke-miterlimit="2" style="fill:#000000; mix-blend-mode:multiply" />
                  <rect width="4" height="4" stroke-miterlimit="3" />
                </svg>
                """);

            Assert.Equal(["stroke-miterlimit", "mix-blend-mode"], preview.Unsupported);
            Assert.Empty(StudioSvg.Render(StudioSvg.Example).Unsupported);
        });
    }

    /// <summary>Rejects active markup and external references before rendering.</summary>
    [Theory]
    [InlineData("""<svg onload="run()" xmlns="http://www.w3.org/2000/svg" />""")]
    [InlineData("""<?xml-stylesheet href="https://example.invalid/style.css"?><svg />""")]
    [InlineData("""<svg><rect width="8" height="8" style="filter:url(https://example.invalid/filter)" /></svg>""")]
    [InlineData("""<svg><image href="https://example.invalid/image.png" /></svg>""")]
    public void Svg_RejectsActiveAndExternalContent(string source) => Assert.Throws<FormatException>(() => StudioSvg.Render(source));

    /// <summary>Rejects DTDs even when the source contains only internal declarations.</summary>
    [Fact]
    public void Svg_RejectsDtds() => Assert.Throws<XmlException>(() => StudioSvg.Render("<!DOCTYPE svg><svg />"));

    /// <summary>Preserves the original file after an interrupted output and removes the partial temporary file.</summary>
    [Fact]
    public void WriteAtomically_PreservesExistingDestinationAfterFailure()
    {
        var scratch = Directory.CreateTempSubdirectory("BriareusImageTest-");
        var destination = Path.Combine(scratch.FullName, "target.png");
        try
        {
            File.WriteAllText(destination, "original");
            Assert.Throws<IOException>(() => ImageStudioImaging.WriteAtomically(destination, overwrite: true, stream =>
            {
                stream.WriteByte(1);
                throw new IOException("simulated codec failure");
            }));
            Assert.Equal("original", File.ReadAllText(destination));
            Assert.Single(scratch.EnumerateFiles());
        }
        finally
        {
            File.Delete(destination);
            scratch.Delete();
        }
    }

    /// <summary>Renders SVG source at its natural size.</summary>
    private static StudioRaster Rasterize(string source)
    {
        var preview = StudioSvg.Render(source);
        return StudioSvg.Rasterize(preview, (int)preview.Width, (int)preview.Height);
    }

    /// <summary>Reads the opacity of one rendered pixel.</summary>
    private static byte Alpha(StudioRaster raster, int x, int y) => raster.Pixels[(y * raster.Width + x) * 4 + 3];

    /// <summary>Runs native drawing and encoders in a Windows single-threaded apartment.</summary>
    private static void RunOnSta(Action action)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception error) { failure = ExceptionDispatchInfo.Capture(error); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(20)), "The Windows image test completed.");
        failure?.Throw();
    }
}
