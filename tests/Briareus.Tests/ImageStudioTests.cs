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
    public void Resize_BilinearAveragesPremultipliedChannels()
    {
        var raster = new StudioRaster(2, 1, [0, 0, 255, 255, 0, 0, 0, 0], 300);
        var output = ImageStudioImaging.Resize(raster, 1, 1, StudioResampling.Bilinear);

        Assert.Equal(new byte[] { 0, 0, 128, 128 }, output.Pixels);
        Assert.Equal(300, output.Dpi);
        Assert.Equal((120, 60), ImageStudioImaging.Fit(400, 200, 120, 120));
    }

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
