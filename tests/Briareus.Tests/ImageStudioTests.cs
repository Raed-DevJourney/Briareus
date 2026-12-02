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

        Stroke(document, layer, new BrushSettings(3, Colors.Red, 1, Erase: false), point);
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, document.Composite().Pixels[offset..(offset + 4)]);
        Assert.Same(layer, document.Undo()!.Layer);
        Assert.Equal(0, document.Composite().Pixels[offset + 3]);
        Assert.Same(layer, document.Redo()!.Layer);
        Assert.Equal(255, document.Composite().Pixels[offset + 3]);

        Stroke(document, layer, new BrushSettings(3, Colors.Transparent, 1, Erase: true), point);
        Assert.Equal(0, document.Composite().Pixels[offset + 3]);
    }

    /// <summary>Applies the opacity once to a whole stroke, however much its dabs overlap.</summary>
    [Fact]
    public void Paint_AppliesOpacityToTheWholeStrokeNotToEachDab()
    {
        var document = RasterStudioDocument.Create(200, 60);
        var layer = document.Layers[0];
        var brush = new BrushSettings(20, Colors.Red, 0.5, Erase: false);

        Stroke(document, layer, brush, new Point(20, 30), new Point(100, 30), new Point(180, 30));

        Assert.InRange(Alpha(document.Composite(), 100, 30), 126, 130);
        Assert.InRange(Alpha(document.Composite(), 60, 30), 126, 130);

        // A second stroke is a second coat, so it does build on the first.
        Stroke(document, layer, brush, new Point(100, 10), new Point(100, 50));
        Assert.InRange(Alpha(document.Composite(), 100, 30), 189, 193);
    }

    /// <summary>Draws diagonal pencil pixels at stroke opacity without partially colored neighbors.</summary>
    [Fact]
    public void Pencil_DrawsDiscreteDiagonalPixelsWithStrokeLevelOpacity()
    {
        var document = RasterStudioDocument.Create(16, 16);
        var layer = document.Layers[0];
        var brush = new BrushSettings(1, Colors.Red, 0.5, Erase: false, PixelAligned: true);
        Stroke(document, layer, brush, new Point(2.5, 2.5), new Point(12.5, 12.5), new Point(2.5, 2.5));
        var raster = document.Composite();

        for (var y = 0; y < 16; y++)
        {
            for (var x = 0; x < 16; x++)
            {
                Assert.Equal(x == y && x is >= 2 and <= 12 ? 128 : 0, Alpha(raster, x, y));
            }
        }

        document.Undo();
        Assert.All(document.Composite().Pixels, value => Assert.Equal(0, value));
        document.Redo();
        Assert.Equal(raster.Pixels, document.Composite().Pixels);
    }

    /// <summary>Clips captured pencil movement at the image edge instead of painting beyond or iterating outside it.</summary>
    [Fact]
    public void Pencil_ClipsOffCanvasSegments()
    {
        var document = RasterStudioDocument.Create(8, 8);
        Stroke(document, document.Layers[0], new BrushSettings(1, Colors.Blue, 1, false, PixelAligned: true),
            new Point(-1_000_000, 3.5), new Point(1_000_000, 3.5));

        var raster = document.Composite();
        for (var x = 0; x < 8; x++)
        {
            Assert.Equal(255, Alpha(raster, x, 3));
            Assert.Equal(0, Alpha(raster, x, 2));
        }
    }

    /// <summary>Leaves history empty when a zero-alpha stroke or repainting an identical opaque pixel does nothing.</summary>
    [Fact]
    public void Paint_NoOpDoesNotCreateUndoEntries()
    {
        var document = RasterStudioDocument.Create(8, 8);
        var layer = document.Layers[0];
        Stroke(document, layer, new BrushSettings(4, Colors.Transparent, 1, false), new Point(3, 3));
        Assert.False(document.CanUndo);

        var brush = new BrushSettings(1, Colors.Red, 1, false, PixelAligned: true);
        Stroke(document, layer, brush, new Point(3.5, 3.5));
        Stroke(document, layer, brush, new Point(3.5, 3.5));
        document.Undo();
        Assert.False(document.CanUndo);
        Assert.Equal(0, Alpha(document.Composite(), 3, 3));
    }

    /// <summary>Reports the area a stroke changed, restores exactly that area on undo, and leaves the rest untouched.</summary>
    [Fact]
    public void Paint_ReportsAndRestoresOnlyTheChangedArea()
    {
        var document = RasterStudioDocument.Create(1000, 700);
        var layer = document.Layers[0];
        document.BeginStroke(layer, new BrushSettings(10, Colors.Blue, 1, Erase: false));
        var changed = document.DrawStroke(new Point(300, 300), new Point(340, 300));
        document.EndStroke();

        Assert.True(changed.Width is >= 50 and <= 56 && changed.Height is >= 10 and <= 14, $"Changed area was {changed}.");
        Assert.True(changed.X is >= 292 and <= 296 && changed.Y is >= 292 and <= 296, $"Changed area was {changed}.");
        Assert.Equal(255, Alpha(document.Composite(), 320, 300));

        var undone = document.Undo()!;

        Assert.True(undone.Region.Width <= 512 && undone.Region.Height <= 256, $"Undo restored {undone.Region}.");
        Assert.All(document.Composite().Pixels, value => Assert.Equal(0, value));
        Assert.False(document.CanUndo);
        Assert.True(document.CanRedo);
    }

    /// <summary>Composites any part of the canvas to the same pixels as the whole composite.</summary>
    [Fact]
    public void CompositeRegion_MatchesTheSamePartOfTheWholeComposite()
    {
        var document = RasterStudioDocument.Create(300, 280);
        Stroke(document, document.Layers[0], new BrushSettings(60, Colors.Green, 1, Erase: false), new Point(100, 100), new Point(250, 200));
        var upper = document.AddLayer();
        Stroke(document, upper, new BrushSettings(40, Color.FromArgb(128, 255, 0, 0), 0.8, Erase: false), new Point(250, 100), new Point(100, 200));
        upper.Opacity = 180;
        var whole = document.Composite();
        var region = new Int32Rect(90, 70, 130, 150);
        var part = new byte[region.Width * region.Height * 4];

        document.CompositeRegion(region, part, region.Width * 4);

        for (var row = 0; row < region.Height; row++)
        {
            var expected = whole.Pixels.AsSpan(((region.Y + row) * 300 + region.X) * 4, region.Width * 4);
            Assert.True(expected.SequenceEqual(part.AsSpan(row * region.Width * 4, region.Width * 4)), $"Row {row} differs.");
        }
    }

    /// <summary>Reads the visible color under a point with its transparency, for the eyedropper.</summary>
    [Fact]
    public void SampleColor_ReadsTheVisibleColor()
    {
        var document = RasterStudioDocument.Create(20, 20);
        Stroke(document, document.Layers[0], new BrushSettings(8, Color.FromRgb(10, 200, 30), 1, Erase: false), new Point(10, 10));
        var upper = document.AddLayer();
        upper.Visible = false;
        Stroke(document, upper, new BrushSettings(8, Colors.White, 1, Erase: false), new Point(10, 10));

        Assert.Equal(Color.FromArgb(255, 10, 200, 30), document.SampleColor(10, 10));
        Assert.Equal(0, document.SampleColor(0, 0).A);
    }

    /// <summary>Accepts a 5K screenshot and keeps undo within its memory budget on a large canvas.</summary>
    [Fact]
    public void LargeCanvas_OpensAndKeepsManyUndoSteps()
    {
        var document = RasterStudioDocument.Create(5120, 2880);
        var layer = document.Layers[0];

        for (var step = 0; step < 30; step++)
        {
            Stroke(document, layer, new BrushSettings(30, Colors.Red, 1, Erase: false), new Point(100 + step * 150, 500), new Point(160 + step * 150, 560));
        }

        var undone = 0;
        while (document.Undo() is not null)
        {
            undone++;
        }

        Assert.Equal(30, undone);
        Assert.Throws<ArgumentException>(() => RasterStudioDocument.Create(8192, 8192));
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

    /// <summary>Reports an inline style that is too long to be read, instead of silently ignoring every property in it.</summary>
    [Fact]
    public void Svg_ReportsAnInlineStyleThatIsTooLongToRead()
    {
        RunOnSta(() =>
        {
            var padding = string.Concat(Enumerable.Repeat("fill:#000000;", 400));
            var preview = StudioSvg.Render($"""<svg xmlns="http://www.w3.org/2000/svg" width="8" height="8"><rect width="8" height="8" style="{padding}" /></svg>""");

            var reported = Assert.Single(preview.Unsupported);
            Assert.Contains("style", reported);
            Assert.Contains("4,096", reported);
        });
    }

    /// <summary>Reads length units whatever their letter case, as SVG allows.</summary>
    [Fact]
    public void Svg_ReadsUnitsInAnyLetterCase()
    {
        RunOnSta(() =>
        {
            var preview = StudioSvg.Render("""<svg xmlns="http://www.w3.org/2000/svg" width="1IN" height="72PT" />""");

            Assert.Equal((96, 96), (preview.Width, preview.Height));
        });
    }

    /// <summary>Measures a percentage radius of a drawing-space radial gradient against the normalized diagonal.</summary>
    [Fact]
    public void Svg_RadialPercentageRadiusUsesTheNormalizedDiagonal()
    {
        RunOnSta(() =>
        {
            // The diagonal of 200 × 100 normalizes to 158.1, so r="50%" is 79.1: at 60 from the center 24% remains.
            var raster = Rasterize("""
                <svg xmlns="http://www.w3.org/2000/svg" width="200" height="100">
                  <defs>
                    <radialGradient id="glow" gradientUnits="userSpaceOnUse" cx="100" cy="50" r="50%">
                      <stop offset="0" stop-color="#000000" /><stop offset="1" stop-color="#000000" stop-opacity="0" />
                    </radialGradient>
                  </defs>
                  <rect width="200" height="100" fill="url(#glow)" />
                </svg>
                """);

            Assert.InRange(Alpha(raster, 160, 50), 54, 70);
        });
    }

    /// <summary>Keeps an export within the image limits and says when it had to be smaller than requested.</summary>
    [Fact]
    public void Svg_ExportSizeStaysWithinTheImageLimits()
    {
        Assert.Equal((512, 256, false), StudioSvg.ExportSize(256, 128, 2));

        var (width, height, reduced) = StudioSvg.ExportSize(3000, 3000, 4);
        Assert.True(reduced);
        Assert.Equal((4096, 4096), (width, height));

        var wide = StudioSvg.ExportSize(5000, 100, 4);
        Assert.True(wide.Reduced);
        Assert.Equal((8192, 163), (wide.Width, wide.Height));
        ImageStudioImaging.ValidateSize(wide.Width, wide.Height);
    }

    /// <summary>Checks the rounded integer area, including a source just below the limit that rounds above it.</summary>
    [Theory]
    [InlineData(4096.2, 4095.6, 1)]
    [InlineData(8191.9, 2048.1, 1)]
    [InlineData(3000.1, 3000.1, 4)]
    public void Svg_FractionalExportDimensionsStayWithinLimits(double width, double height, int scale)
    {
        var size = StudioSvg.ExportSize(width, height, scale);

        Assert.True(size.Reduced);
        Assert.InRange((long)size.Width * size.Height, 1, 16_777_216);
        ImageStudioImaging.ValidateSize(size.Width, size.Height);
    }

    /// <summary>The exported raster matches the promised size, not a second aspect-ratio fit of already-rounded bounds.</summary>
    [Fact]
    public void Svg_RasterizesTheExactRoundedExportSize() => RunOnSta(() =>
    {
        var preview = StudioSvg.Render("""<svg width="5000" height="100"><rect width="5000" height="100" /></svg>""");
        var size = StudioSvg.ExportSize(preview.Width, preview.Height, 4);

        var raster = StudioSvg.RasterizeExact(preview, size.Width, size.Height);

        Assert.Equal((8192, 163), (raster.Width, raster.Height));
    });
    /// <summary>Names the unsaved work that closing would lose, so the prompt is asked every time it applies.</summary>
    [Theory]
    [InlineData(false, false, null)]
    [InlineData(true, false, "the painting that has not been exported")]
    [InlineData(false, true, "the SVG source that has not been saved")]
    public void CloseGuard_NamesTheUnsavedWork(bool paintingChanged, bool svgChanged, string? expected) =>
        Assert.Equal(expected, ImageStudioView.DescribeUnsavedWork(paintingChanged, svgChanged));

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

    /// <summary>Paints one stroke through the given points and finishes it.</summary>
    private static void Stroke(RasterStudioDocument document, RasterStudioLayer layer, BrushSettings brush, params Point[] points)
    {
        document.BeginStroke(layer, brush);
        document.DrawStroke(points[0], points[0]);
        for (var index = 1; index < points.Length; index++)
        {
            document.DrawStroke(points[index - 1], points[index]);
        }

        document.EndStroke();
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
