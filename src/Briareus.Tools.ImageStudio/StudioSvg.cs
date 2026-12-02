using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;
using System.Xml.Linq;

namespace Briareus.Tools.ImageStudio;

/// <summary>Represents a native WPF rendering of the supported SVG profile.</summary>
/// <param name="Image">The frozen image for preview.</param>
/// <param name="Width">The natural view width.</param>
/// <param name="Height">The natural view height.</param>
/// <param name="Unsupported">The attribute and style property names found in the source that the preview does not draw.</param>
internal sealed record StudioSvgPreview(DrawingImage Image, double Width, double Height, IReadOnlyList<string> Unsupported);

/// <summary>Renders a bounded, static SVG subset using native drawing primitives.</summary>
internal static partial class StudioSvg
{
    internal const int MaximumCharacters = 262_144;
    private const int MaximumNodes = 1500;
    private const int MaximumDepth = 24;
    private const int MaximumDimension = 16384;
    private const int MaximumReportedNames = 16;
    private const int MaximumStyleLength = 4096;
    private const string OverlongStyle = "style longer than 4,096 characters";
    private const int MaximumDashes = 64;
    private static readonly XNamespace SvgNamespace = "http://www.w3.org/2000/svg";

    /// <summary>The presentation properties the preview draws, as attributes or inside an inline style.</summary>
    private static readonly HashSet<string> DrawnProperties = new(StringComparer.Ordinal)
    {
        "fill", "fill-opacity", "fill-rule", "font-family", "font-size", "font-weight", "opacity", "stop-color", "stop-opacity",
        "stroke", "stroke-dasharray", "stroke-dashoffset", "stroke-linecap", "stroke-linejoin", "stroke-opacity", "stroke-width"
    };

    /// <summary>The remaining attributes the preview reads, plus identifying attributes that do not affect drawing.</summary>
    private static readonly HashSet<string> ReadAttributes = new(StringComparer.Ordinal)
    {
        "class", "cx", "cy", "d", "fx", "fy", "gradientTransform", "gradientUnits", "height", "id", "offset", "points", "r", "rx",
        "ry", "style", "transform", "version", "viewBox", "width", "x", "x1", "x2", "y", "y1", "y2"
    };

    /// <summary>Absolute CSS length units and their size in pixels.</summary>
    private static readonly (string Suffix, double Pixels)[] AbsoluteUnits =
        [("px", 1), ("pt", 96d / 72), ("pc", 16), ("mm", 96 / 25.4), ("cm", 96 / 2.54), ("in", 96)];

    /// <summary>Length units that depend on a surrounding page or font, which a standalone preview does not have.</summary>
    private static readonly string[] RelativeUnits = ["%", "em", "ex", "ch", "rem", "vw", "vh", "vmin", "vmax"];

    internal const string Example = """
        <svg xmlns="http://www.w3.org/2000/svg" width="256" height="256" viewBox="0 0 256 256">
          <defs>
            <linearGradient id="night" x1="0%" y1="0%" x2="100%" y2="100%">
              <stop offset="0%" stop-color="#2a5f61" />
              <stop offset="100%" stop-color="#131e30" />
            </linearGradient>
          </defs>
          <rect x="14" y="14" width="228" height="228" rx="47" fill="url(#night)" />
          <circle cx="128" cy="128" r="69" fill="none" stroke="#88dbc7" stroke-width="4" />
          <path d="M 76,151 L 117,96 L 143,129 L 158,111 L 180,151 Z" fill="#88dbc7" />
          <circle cx="158" cy="91" r="10" fill="#f6ca79" />
        </svg>
        """;

    /// <summary>Reads a UTF-8 SVG file without accepting unbounded source.</summary>
    internal static string ReadSource(string path)
    {
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (input.Length is < 1 or > 1_048_576)
        {
            throw new InvalidDataException("Select an SVG file no larger than 1 MiB.");
        }

        using var reader = new StreamReader(input, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
        var source = reader.ReadToEnd();
        ValidateSourceLength(source);
        return source;
    }

    /// <summary>Parses source and renders selected SVG elements without loading a browser or external resources.</summary>
    internal static StudioSvgPreview Render(string source)
    {
        ValidateSourceLength(source);
        using var input = new StringReader(source);
        using var xml = XmlReader.Create(input, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = MaximumCharacters
        });
        var document = XDocument.Load(xml);
        var root = document.Root ?? throw new FormatException("Enter an SVG root element.");
        if (root.Name.LocalName != "svg" || !SupportsNamespace(root) || root.Descendants().Take(MaximumNodes + 1).Count() > MaximumNodes)
        {
            throw new FormatException("The preview requires an SVG root and supports no more than 1,500 SVG elements.");
        }

        ValidateStaticSource(document, root);
        var viewport = ReadViewport(root);
        var gradients = ReadGradients(root, viewport.ViewBox);
        var surface = new Rect(0, 0, viewport.Width, viewport.Height);
        var drawing = new DrawingGroup { ClipGeometry = new RectangleGeometry(surface) };
        using (var context = drawing.Open())
        {
            context.DrawRectangle(Brushes.Transparent, null, surface);
            context.PushTransform(FitViewBox(viewport));
            DrawChildren(context, root, PaintStyle.Initial, gradients, 0);
            context.Pop();
        }

        drawing.Freeze();
        var image = new DrawingImage(drawing);
        image.Freeze();
        return new StudioSvgPreview(image, viewport.Width, viewport.Height, FindUnsupported(root));
    }

    /// <summary>Rasterizes the local drawing to a transparent bitmap contained in the selected size.</summary>
    internal static StudioRaster Rasterize(StudioSvgPreview preview, int boundsWidth, int boundsHeight)
    {
        ImageStudioImaging.ValidateSize(boundsWidth, boundsHeight);
        var scale = Math.Min(boundsWidth / preview.Width, boundsHeight / preview.Height);
        var width = Math.Max(1, (int)Math.Round(preview.Width * scale));
        var height = Math.Max(1, (int)Math.Round(preview.Height * scale));
        return RasterizeExact(preview, width, height);
    }

    /// <summary>Rasterizes at the already validated export size without re-fitting and shrinking a rounded dimension.</summary>
    internal static StudioRaster RasterizeExact(StudioSvgPreview preview, int width, int height)
    {
        ImageStudioImaging.ValidateSize(width, height);
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawImage(preview.Image, new Rect(0, 0, width, height));
        }

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return ImageStudioImaging.ReadBitmap(bitmap);
    }

    /// <summary>Returns the pixel size of an export at a multiple of the natural size, reduced to the image limits.</summary>
    /// <param name="width">The natural width of the drawing.</param>
    /// <param name="height">The natural height of the drawing.</param>
    /// <param name="scale">The requested multiple of the natural size.</param>
    /// <returns>The size to rasterize at, and whether it is smaller than what was requested.</returns>
    internal static (int Width, int Height, bool Reduced) ExportSize(double width, double height, int scale)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0 ||
            width > MaximumDimension || height > MaximumDimension || scale is < 1 or > 4)
        {
            throw new ArgumentException("Use positive SVG dimensions up to 16,384 and an export scale from 1 to 4.");
        }

        var wantedWidth = Math.Ceiling(width * scale);
        var wantedHeight = Math.Ceiling(height * scale);
        var allowed = Math.Min(
            Math.Min(ImageStudioImaging.MaximumDimension / wantedWidth, ImageStudioImaging.MaximumDimension / wantedHeight),
            Math.Sqrt(ImageStudioImaging.MaximumPixels / (wantedWidth * wantedHeight)));
        var reduced = allowed < 1;
        var outputWidth = Math.Max(1, (int)(reduced ? Math.Floor(wantedWidth * allowed) : wantedWidth));
        var outputHeight = Math.Max(1, (int)(reduced ? Math.Floor(wantedHeight * allowed) : wantedHeight));
        ImageStudioImaging.ValidateSize(outputWidth, outputHeight);
        return (outputWidth, outputHeight, reduced);
    }

    /// <summary>Creates a safe solid brush color for raster and vector authoring.</summary>
    internal static Color ReadColor(string value)
    {
        value = value.Trim();
        if (value.Length is 4 or 5 or 7 or 9 && value[0] == '#' &&
            value.AsSpan(1).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0)
        {
            return value.Length switch
            {
                4 => Color.FromRgb(ReadNibble(value[1]), ReadNibble(value[2]), ReadNibble(value[3])),
                5 => Color.FromArgb(ReadNibble(value[4]), ReadNibble(value[1]), ReadNibble(value[2]), ReadNibble(value[3])),
                7 => Color.FromRgb(ReadHexByte(value.AsSpan(1, 2)), ReadHexByte(value.AsSpan(3, 2)), ReadHexByte(value.AsSpan(5, 2))),
                _ => Color.FromArgb(ReadHexByte(value.AsSpan(7, 2)), ReadHexByte(value.AsSpan(1, 2)),
                    ReadHexByte(value.AsSpan(3, 2)), ReadHexByte(value.AsSpan(5, 2)))
            };
        }

        if (value.Length is > 0 and <= 24 && value.All(char.IsAsciiLetter) &&
            Enum.TryParse<System.Drawing.KnownColor>(value, ignoreCase: true, out var name))
        {
            var color = System.Drawing.Color.FromKnownColor(name);
            if (!color.IsEmpty && !color.IsSystemColor)
            {
                return Color.FromArgb(color.A, color.R, color.G, color.B);
            }
        }

        throw new FormatException("Use a supported color name or a hex color such as #60C9B6.");
    }

    /// <summary>Checks the source length before parsing or exporting it.</summary>
    private static void ValidateSourceLength(string source)
    {
        if (source.Length is < 1 or > MaximumCharacters)
        {
            throw new FormatException("Enter SVG source between 1 and 262,144 characters.");
        }
    }

    /// <summary>Returns whether the element belongs to the SVG namespace.</summary>
    private static bool SupportsNamespace(XElement element) => element.Name.Namespace == SvgNamespace || element.Name.Namespace == XNamespace.None;

    /// <summary>Rejects active constructs and references outside the current SVG before rendering or saving.</summary>
    private static void ValidateStaticSource(XDocument document, XElement root)
    {
        if (document.DescendantNodes().Any(node => node is XProcessingInstruction))
        {
            throw new FormatException("SVG processing instructions are unavailable in the static editor.");
        }

        foreach (var element in root.DescendantsAndSelf())
        {
            if (!SupportsNamespace(element) || element.Name.LocalName is "script" or "foreignObject" or "image" or "use" or "style")
            {
                throw new FormatException("The SVG preview accepts static shapes, text, and local gradients.");
            }

            foreach (var attribute in element.Attributes().Where(attribute => !attribute.IsNamespaceDeclaration))
            {
                var value = attribute.Value;
                if (attribute.Name.LocalName.Equals("href", StringComparison.OrdinalIgnoreCase) ||
                    attribute.Name.LocalName.StartsWith("on", StringComparison.OrdinalIgnoreCase) ||
                    attribute.Name == XNamespace.Xml + "base" ||
                    PossibleCssLink().IsMatch(LocalCssLink().Replace(value, string.Empty)) ||
                    (attribute.Name.LocalName == "style" && (value.Contains('\\') || value.Contains('@'))))
                {
                    throw new FormatException("SVG paint and resource references must stay within the current static document.");
                }
            }
        }
    }

    /// <summary>Reads the natural size from width and height, and the drawn region from the view box.</summary>
    /// <remarks>
    /// A declared width or height sets the natural size and the view box is scaled into it. A missing or relative
    /// dimension follows the view box, keeping its proportions. Without a view box the drawn region is the natural size.
    /// </remarks>
    private static Viewport ReadViewport(XElement root)
    {
        var declaredWidth = AbsoluteLength(root, "width");
        var declaredHeight = AbsoluteLength(root, "height");
        if (!IsDimension(declaredWidth ?? 1) || !IsDimension(declaredHeight ?? 1))
        {
            throw new FormatException("SVG dimensions must be larger than zero and no more than 16,384.");
        }

        Rect viewBox;
        if (root.Attribute("viewBox")?.Value is { } value)
        {
            var items = ReadNumbers(value);
            if (items.Length != 4 || !IsDimension(items[2]) || !IsDimension(items[3]))
            {
                throw new FormatException("The viewBox needs four numbers. Its width and height must be from 1 to 16,384.");
            }

            viewBox = new Rect(items[0], items[1], items[2], items[3]);
        }
        else
        {
            viewBox = new Rect(0, 0, declaredWidth ?? 256, declaredHeight ?? 256);
        }

        var width = declaredWidth ?? (declaredHeight is { } knownHeight ? knownHeight * viewBox.Width / viewBox.Height : viewBox.Width);
        var height = declaredHeight ?? (declaredWidth is { } knownWidth ? knownWidth * viewBox.Height / viewBox.Width : viewBox.Height);
        if (!IsDimension(width) || !IsDimension(height))
        {
            throw new FormatException("SVG dimensions must be larger than zero and no more than 16,384.");
        }

        return new Viewport(viewBox, width, height);
    }

    /// <summary>Checks that a size is positive and within the supported drawing surface.</summary>
    private static bool IsDimension(double value) => value is > 0 and <= MaximumDimension;

    /// <summary>Reads a length in pixels, or null when it is absent or depends on a surrounding page or font.</summary>
    private static double? AbsoluteLength(XElement element, string name)
    {
        if (element.Attribute(name)?.Value.Trim() is not { Length: > 0 } value)
        {
            return null;
        }

        if (RelativeUnits.Any(unit => value.EndsWith(unit, StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        foreach (var (suffix, pixels) in AbsoluteUnits)
        {
            if (value.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return Number(value[..^suffix.Length]) * pixels;
            }
        }

        return Number(value);
    }

    /// <summary>Scales the view box uniformly into the natural size and centers it, as SVG does by default.</summary>
    private static Transform FitViewBox(Viewport viewport)
    {
        var box = viewport.ViewBox;
        var scale = Math.Min(viewport.Width / box.Width, viewport.Height / box.Height);
        var matrix = Matrix.Identity;
        matrix.Translate(-box.X, -box.Y);
        matrix.Scale(scale, scale);
        matrix.Translate((viewport.Width - box.Width * scale) / 2, (viewport.Height - box.Height * scale) / 2);
        return new MatrixTransform(matrix);
    }

    /// <summary>Lists the attributes and inline style properties in the source that the preview does not draw.</summary>
    /// <remarks>
    /// Attributes in another namespace, and data and accessibility attributes, describe the document and are not
    /// reported. The list is capped so that an unusual file cannot flood the status line.
    /// </remarks>
    private static IReadOnlyList<string> FindUnsupported(XElement root)
    {
        var names = new List<string>();
        foreach (var attribute in root.DescendantsAndSelf().SelectMany(element => element.Attributes()))
        {
            if (attribute.IsNamespaceDeclaration || attribute.Name.Namespace != XNamespace.None)
            {
                continue;
            }

            var name = attribute.Name.LocalName;
            if (name == "style" && attribute.Value.Length > MaximumStyleLength)
            {
                // Nothing in an over-long style is applied, so it is reported once as a whole.
                if (!names.Contains(OverlongStyle) && names.Count < MaximumReportedNames)
                {
                    names.Add(OverlongStyle);
                }

                continue;
            }

            var candidates = name == "style" ? ReadStylePropertyNames(attribute.Value) : [name];
            foreach (var candidate in candidates.Where(candidate => !IsDrawn(candidate, attribute) && !names.Contains(candidate)))
            {
                if (names.Count == MaximumReportedNames)
                {
                    return names;
                }

                names.Add(candidate);
            }
        }

        return names;
    }

    /// <summary>Returns whether the preview honors a named attribute or style property.</summary>
    private static bool IsDrawn(string name, XAttribute attribute)
    {
        if (name == "preserveAspectRatio")
        {
            return attribute.Value.Trim() is "xMidYMid" or "xMidYMid meet";
        }

        var isStyleProperty = attribute.Name.LocalName == "style";
        return DrawnProperties.Contains(name)
            || !isStyleProperty && (ReadAttributes.Contains(name)
                || name.StartsWith("data-", StringComparison.Ordinal)
                || name.StartsWith("aria-", StringComparison.Ordinal)
                || name == "role");
    }

    /// <summary>Reads the property names declared in an inline style.</summary>
    private static IEnumerable<string> ReadStylePropertyNames(string style) => style
        .Split(';', StringSplitOptions.RemoveEmptyEntries)
        .Select(property => property.IndexOf(':') is var colon and > 0 ? property[..colon].Trim() : string.Empty)
        .Where(name => name.Length > 0);

    /// <summary>Collects gradients referenced by local fragment identifiers.</summary>
    private static Dictionary<string, Brush> ReadGradients(XElement root, Rect viewBox)
    {
        var gradients = new Dictionary<string, Brush>(StringComparer.Ordinal);
        foreach (var definitions in root.Elements().Where(child => child.Name.LocalName == "defs" && SupportsNamespace(child)))
        {
            foreach (var element in definitions.Elements())
            {
                if (!SupportsNamespace(element))
                {
                    throw new FormatException("Definitions must use the SVG namespace.");
                }

                var id = element.Attribute("id")?.Value ?? string.Empty;
                if (id.Length is < 1 or > 96 || gradients.Count >= 64 || gradients.ContainsKey(id))
                {
                    throw new FormatException("Use up to 64 gradients with unique local IDs.");
                }

                GradientBrush gradient = element.Name.LocalName switch
                {
                    "linearGradient" => CreateLinearGradient(element, viewBox),
                    "radialGradient" => CreateRadialGradient(element, viewBox),
                    _ => throw new FormatException($"The preview does not support the {element.Name.LocalName} definition.")
                };

                foreach (var stop in element.Elements())
                {
                    if (stop.Name.LocalName != "stop" || !SupportsNamespace(stop) || gradient.GradientStops.Count >= 64)
                    {
                        throw new FormatException("A gradient may contain up to 64 SVG stop elements.");
                    }

                    var color = ReadColor(StyleProperty(stop, "stop-color") ?? "black");
                    var alpha = ReadOpacity(StyleProperty(stop, "stop-opacity"));
                    color.A = (byte)Math.Round(color.A * alpha);
                    gradient.GradientStops.Add(new GradientStop(color, Math.Clamp(Fraction(stop, "offset", 0), 0, 1)));
                }

                gradient.Freeze();
                gradients.Add(id, gradient);
            }
        }

        return gradients;
    }

    /// <summary>Creates a linear gradient positioned by fractions of the shape or by drawing coordinates.</summary>
    private static LinearGradientBrush CreateLinearGradient(XElement element, Rect viewBox)
    {
        var (horizontal, vertical) = ReadGradientAxes(element, viewBox);
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(GradientCoordinate(element, "x1", 0, horizontal), GradientCoordinate(element, "y1", 0, vertical)),
            EndPoint = new Point(GradientCoordinate(element, "x2", 1, horizontal), GradientCoordinate(element, "y2", 0, vertical))
        };

        PlaceGradient(brush, element, usesDrawingCoordinates: horizontal is not null);
        return brush;
    }

    /// <summary>Creates a radial gradient positioned by fractions of the shape or by drawing coordinates.</summary>
    private static RadialGradientBrush CreateRadialGradient(XElement element, Rect viewBox)
    {
        var (horizontal, vertical) = ReadGradientAxes(element, viewBox);
        var centerX = GradientCoordinate(element, "cx", 0.5, horizontal);
        var centerY = GradientCoordinate(element, "cy", 0.5, vertical);
        // SVG measures a percentage radius in drawing space against the diagonal divided by the square root of two.
        GradientAxis? diagonal = horizontal is null
            ? null
            : new GradientAxis(0, Math.Sqrt((viewBox.Width * viewBox.Width + viewBox.Height * viewBox.Height) / 2));
        var radius = GradientCoordinate(element, "r", 0.5, diagonal);
        var brush = new RadialGradientBrush
        {
            Center = new Point(centerX, centerY),
            GradientOrigin = new Point(
                element.Attribute("fx") is null ? centerX : GradientCoordinate(element, "fx", 0.5, horizontal),
                element.Attribute("fy") is null ? centerY : GradientCoordinate(element, "fy", 0.5, vertical)),
            RadiusX = radius,
            RadiusY = radius
        };

        PlaceGradient(brush, element, usesDrawingCoordinates: horizontal is not null);
        return brush;
    }

    /// <summary>Reads the gradient units, returning the drawing extents for user-space gradients and null for shape-relative ones.</summary>
    private static (GradientAxis? Horizontal, GradientAxis? Vertical) ReadGradientAxes(XElement element, Rect viewBox) =>
        element.Attribute("gradientUnits")?.Value.Trim() switch
        {
            null or "objectBoundingBox" => (null, null),
            "userSpaceOnUse" => (new GradientAxis(viewBox.X, viewBox.Width), new GradientAxis(viewBox.Y, viewBox.Height)),
            _ => throw new FormatException("Use objectBoundingBox or userSpaceOnUse for gradientUnits.")
        };

    /// <summary>Reads one gradient coordinate as a fraction of the shape, or in drawing units along the given axis.</summary>
    private static double GradientCoordinate(XElement element, string name, double fallback, GradientAxis? axis)
    {
        var value = element.Attribute(name)?.Value.Trim();
        if (axis is not { } drawing)
        {
            return value is null ? fallback : ParseFraction(value);
        }

        if (value is null)
        {
            return drawing.Origin + fallback * drawing.Extent;
        }

        return value.EndsWith('%') ? drawing.Origin + Number(value[..^1]) / 100 * drawing.Extent : ParseLength(value);
    }

    /// <summary>Applies the coordinate system and the gradient's own transform to a new brush.</summary>
    private static void PlaceGradient(GradientBrush brush, XElement element, bool usesDrawingCoordinates)
    {
        brush.MappingMode = usesDrawingCoordinates ? BrushMappingMode.Absolute : BrushMappingMode.RelativeToBoundingBox;
        if (element.Attribute("gradientTransform")?.Value is not { } value)
        {
            return;
        }

        var transform = ReadTransform(value);
        if (usesDrawingCoordinates)
        {
            brush.Transform = transform;
        }
        else
        {
            brush.RelativeTransform = transform;
        }
    }

    /// <summary>Draws ordered children with inherited paint and bounded nesting.</summary>
    private static void DrawChildren(DrawingContext context, XElement container, PaintStyle parent,
        IReadOnlyDictionary<string, Brush> gradients, int depth)
    {
        if (depth >= MaximumDepth)
        {
            throw new FormatException("The SVG contains more than 24 nested groups.");
        }

        var style = ReadPaintStyle(container, parent);
        context.PushOpacity(ReadOpacity(StyleProperty(container, "opacity")));
        context.PushTransform(ReadTransform(container.Attribute("transform")?.Value));
        try
        {
            foreach (var element in container.Elements())
            {
                DrawElement(context, element, style, gradients, depth + 1);
            }
        }
        finally
        {
            context.Pop();
            context.Pop();
        }
    }

    /// <summary>Draws one primitive or descends into an SVG group.</summary>
    private static void DrawElement(DrawingContext context, XElement element, PaintStyle parent,
        IReadOnlyDictionary<string, Brush> gradients, int depth)
    {
        var tag = element.Name.LocalName;
        if (tag is "title" or "desc" or "defs")
        {
            return;
        }

        if (tag == "g")
        {
            DrawChildren(context, element, parent, gradients, depth);
            return;
        }

        var style = ReadPaintStyle(element, parent);
        var fill = ReadBrush(style.Fill, style.FillOpacity, gradients);
        var pen = CreatePen(style, gradients);
        var geometry = tag switch
        {
            "rect" => ReadRectangle(element),
            "circle" => new EllipseGeometry(new Point(Length(element, "cx"), Length(element, "cy")),
                Math.Max(0, Length(element, "r")), Math.Max(0, Length(element, "r"))),
            "ellipse" => new EllipseGeometry(new Point(Length(element, "cx"), Length(element, "cy")),
                Math.Max(0, Length(element, "rx")), Math.Max(0, Length(element, "ry"))),
            "line" => new LineGeometry(new Point(Length(element, "x1"), Length(element, "y1")),
                new Point(Length(element, "x2"), Length(element, "y2"))),
            "path" => ReadPath(element),
            "polygon" or "polyline" => ReadPolyline(element, closed: tag == "polygon"),
            "text" => ReadText(element),
            _ => throw new FormatException($"The preview does not support the {tag} element.")
        };

        context.PushOpacity(ReadOpacity(StyleProperty(element, "opacity")));
        context.PushTransform(ReadTransform(element.Attribute("transform")?.Value));
        try
        {
            context.DrawGeometry(tag == "line" ? null : fill, pen, geometry);
        }
        finally
        {
            context.Pop();
            context.Pop();
        }
    }

    /// <summary>Reads a rounded rectangle bounded by the element's dimensions.</summary>
    private static Geometry ReadRectangle(XElement element)
    {
        var width = Math.Max(0, Length(element, "width"));
        var height = Math.Max(0, Length(element, "height"));
        var rx = Length(element, "rx", Length(element, "ry"));
        var ry = Length(element, "ry", rx);
        return new RectangleGeometry(new Rect(Length(element, "x"), Length(element, "y"), width, height),
            Math.Clamp(rx, 0, width / 2), Math.Clamp(ry, 0, height / 2));
    }

    /// <summary>Parses SVG-compatible path command data as local WPF geometry.</summary>
    private static Geometry ReadPath(XElement element)
    {
        var path = element.Attribute("d")?.Value;
        if (string.IsNullOrWhiteSpace(path))
        {
            return Geometry.Empty;
        }

        if (path.Length > 16_384 || NumberToken().Matches(path).Any(match => Math.Abs(Number(match.Value)) > 100_000))
        {
            throw new FormatException("Use a path with no more than 16,384 characters and coordinates within ±100,000.");
        }

        var rule = StyleProperty(element, "fill-rule") == "evenodd" ? "F0 " : "F1 ";
        return Geometry.Parse(rule + path);
    }

    /// <summary>Builds a polygon or polyline from finite coordinate pairs.</summary>
    private static Geometry ReadPolyline(XElement element, bool closed)
    {
        var values = ReadNumbers(element.Attribute("points")?.Value ?? string.Empty);
        if (values.Length % 2 != 0 || values.Length > 4096)
        {
            throw new FormatException("Use up to 2,048 coordinate pairs for a polygon or polyline.");
        }

        var geometry = new StreamGeometry { FillRule = StyleProperty(element, "fill-rule") == "evenodd" ? FillRule.EvenOdd : FillRule.Nonzero };
        if (values.Length > 1)
        {
            using var context = geometry.Open();
            context.BeginFigure(new Point(values[0], values[1]), isFilled: true, isClosed: closed);
            for (var index = 2; index < values.Length; index += 2)
            {
                context.LineTo(new Point(values[index], values[index + 1]), isStroked: true, isSmoothJoin: false);
            }
        }

        return geometry;
    }

    /// <summary>Converts bounded text using a locally installed font name.</summary>
    private static Geometry ReadText(XElement element)
    {
        var text = element.Value;
        var fontName = StyleProperty(element, "font-family")?.Trim();
        if (text.Length > 1_024 || element.HasElements || fontName is { Length: > 80 })
        {
            throw new FormatException("SVG text can contain up to 1,024 characters without nested spans.");
        }

        var family = fontName is not null && fontName.All(character => char.IsAsciiLetterOrDigit(character) || character is ' ' or '-')
            ? new FontFamily(fontName) : new FontFamily("Segoe UI");
        var size = StyleProperty(element, "font-size") is { } fontSize ? ParseLength(fontSize) : 16;
        var typeface = new Typeface(family, FontStyles.Normal,
            StyleProperty(element, "font-weight") is "bold" or "700" ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
        var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface,
            Math.Clamp(size, 1, 4096), Brushes.Black, 1);
        return formatted.BuildGeometry(new Point(Length(element, "x"), Length(element, "y") - formatted.Baseline));
    }

    /// <summary>Creates the supported local transform list in SVG compositing order.</summary>
    private static Transform ReadTransform(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return Transform.Identity;
        }

        var matrix = Matrix.Identity;
        var position = 0;
        var matches = TransformToken().Matches(value);
        if (matches.Count is < 1 or > 32)
        {
            throw new FormatException("Use up to 32 SVG transforms.");
        }

        foreach (Match match in matches)
        {
            if (value.AsSpan(position, match.Index - position).IndexOfAnyExcept(" ,\r\n\t") >= 0)
            {
                throw new FormatException("Some SVG transform syntax could not be read.");
            }

            var values = ReadNumbers(match.Groups[2].Value);
            var transform = Matrix.Identity;
            switch (match.Groups[1].Value, values.Length)
            {
                case ("matrix", 6): transform = new Matrix(values[0], values[1], values[2], values[3], values[4], values[5]); break;
                case ("translate", 1): case ("translate", 2): transform.Translate(values[0], values.Length == 2 ? values[1] : 0); break;
                case ("scale", 1): case ("scale", 2): transform.Scale(values[0], values.Length == 2 ? values[1] : values[0]); break;
                case ("rotate", 1): transform.Rotate(values[0]); break;
                case ("rotate", 3): transform.RotateAt(values[0], values[1], values[2]); break;
                default: throw new FormatException("Use matrix, translate, scale, or rotate with valid SVG arguments.");
            }

            matrix.Prepend(transform);
            position = match.Index + match.Length;
        }

        if (value.AsSpan(position).IndexOfAnyExcept(" ,\r\n\t") >= 0 || !double.IsFinite(matrix.M11) || !double.IsFinite(matrix.M22))
        {
            throw new FormatException("Some SVG transform syntax could not be read.");
        }

        return new MatrixTransform(matrix);
    }

    /// <summary>Reads inherited paint parameters from inline properties and attributes.</summary>
    private static PaintStyle ReadPaintStyle(XElement element, PaintStyle inherited) => inherited with
    {
        Fill = StyleProperty(element, "fill") ?? inherited.Fill,
        Stroke = StyleProperty(element, "stroke") ?? inherited.Stroke,
        StrokeWidth = StyleProperty(element, "stroke-width") is { } width ? Math.Clamp(ParseLength(width), 0, 1024) : inherited.StrokeWidth,
        FillOpacity = StyleProperty(element, "fill-opacity") is { } fillOpacity ? ReadOpacity(fillOpacity) : inherited.FillOpacity,
        StrokeOpacity = StyleProperty(element, "stroke-opacity") is { } strokeOpacity ? ReadOpacity(strokeOpacity) : inherited.StrokeOpacity,
        LineCap = StyleProperty(element, "stroke-linecap") is { } cap ? ReadLineCap(cap) : inherited.LineCap,
        LineJoin = StyleProperty(element, "stroke-linejoin") is { } join ? ReadLineJoin(join) : inherited.LineJoin,
        Dashes = StyleProperty(element, "stroke-dasharray") is { } dashes ? ReadDashes(dashes) : inherited.Dashes,
        DashOffset = StyleProperty(element, "stroke-dashoffset") is { } offset ? ParseLength(offset) : inherited.DashOffset
    };

    /// <summary>Maps the SVG shape of open line ends to its drawing equivalent.</summary>
    private static PenLineCap ReadLineCap(string value) => value switch
    {
        "butt" => PenLineCap.Flat,
        "round" => PenLineCap.Round,
        "square" => PenLineCap.Square,
        _ => throw new FormatException("Use butt, round, or square for stroke-linecap.")
    };

    /// <summary>Maps the SVG shape of stroke corners to its drawing equivalent.</summary>
    private static PenLineJoin ReadLineJoin(string value) => value switch
    {
        "miter" => PenLineJoin.Miter,
        "round" => PenLineJoin.Round,
        "bevel" => PenLineJoin.Bevel,
        _ => throw new FormatException("Use miter, round, or bevel for stroke-linejoin.")
    };

    /// <summary>Reads alternating dash and gap lengths; an empty result draws a solid stroke.</summary>
    private static IReadOnlyList<double> ReadDashes(string value)
    {
        if (value == "none")
        {
            return [];
        }

        var lengths = ReadNumbers(value);
        if (lengths.Length > MaximumDashes || lengths.Any(length => length < 0))
        {
            throw new FormatException("Use up to 64 dash lengths of zero or more for stroke-dasharray.");
        }

        return lengths.Any(length => length > 0) ? lengths : [];
    }

    /// <summary>Creates the outline pen for a shape, or null when the shape has no visible stroke.</summary>
    private static Pen? CreatePen(PaintStyle style, IReadOnlyDictionary<string, Brush> gradients)
    {
        if (style.StrokeWidth <= 0 || ReadBrush(style.Stroke, style.StrokeOpacity, gradients) is not { } stroke)
        {
            return null;
        }

        var pen = new Pen(stroke, style.StrokeWidth)
        {
            StartLineCap = style.LineCap,
            EndLineCap = style.LineCap,
            DashCap = style.LineCap,
            LineJoin = style.LineJoin
        };

        if (style.Dashes.Count > 0)
        {
            // SVG measures dashes in drawing units; the pen measures them in multiples of its own thickness.
            pen.DashStyle = new DashStyle(style.Dashes.Select(length => length / style.StrokeWidth), style.DashOffset / style.StrokeWidth);
        }

        return pen;
    }

    /// <summary>Resolves an inline style property or its presentation attribute.</summary>
    private static string? StyleProperty(XElement element, string name)
    {
        if (element.Attribute("style")?.Value is { Length: <= MaximumStyleLength } style)
        {
            foreach (var property in style.Split(';', StringSplitOptions.RemoveEmptyEntries).Reverse())
            {
                var colon = property.IndexOf(':');
                if (colon > 0 && property[..colon].Trim() == name)
                {
                    return property[(colon + 1)..].Trim();
                }
            }
        }

        return element.Attribute(name)?.Value.Trim();
    }

    /// <summary>Reads a solid color or resolves a local gradient from its ID, at the given paint opacity.</summary>
    private static Brush? ReadBrush(string value, double opacity, IReadOnlyDictionary<string, Brush> gradients)
    {
        if (value == "none")
        {
            return null;
        }

        if (!value.StartsWith("url(", StringComparison.OrdinalIgnoreCase))
        {
            return new SolidColorBrush(ReadColor(value)) { Opacity = opacity };
        }

        if (!value.StartsWith("url(#", StringComparison.Ordinal) || !value.EndsWith(')') ||
            !gradients.TryGetValue(value[5..^1], out var gradient))
        {
            throw new FormatException("Gradient references must point to a gradient within this SVG.");
        }

        if (opacity >= 1)
        {
            return gradient;
        }

        var translucent = gradient.Clone();
        translucent.Opacity = opacity;
        translucent.Freeze();
        return translucent;
    }

    /// <summary>Parses an opacity attribute with its standard default.</summary>
    private static double ReadOpacity(string? value) => value is null ? 1 : Math.Clamp(ParseFraction(value), 0, 1);

    /// <summary>Parses a decimal or percentage gradient attribute.</summary>
    private static double Fraction(XElement element, string name, double fallback) =>
        element.Attribute(name)?.Value is { } value ? ParseFraction(value.Trim()) : fallback;

    /// <summary>Parses a decimal or percentage value as a fraction.</summary>
    private static double ParseFraction(string value) => value.EndsWith('%') ? Number(value[..^1]) / 100 : Number(value);

    /// <summary>Parses a scalar pixel-length attribute.</summary>
    private static double Length(XElement element, string name, double fallback = 0) =>
        element.Attribute(name)?.Value is { } value ? ParseLength(value) : fallback;

    /// <summary>Parses a number optionally followed by the SVG pixel suffix.</summary>
    private static double ParseLength(string value)
    {
        value = value.Trim();
        return value.EndsWith("px", StringComparison.OrdinalIgnoreCase) ? Number(value[..^2]) : Number(value);
    }

    /// <summary>Parses a bounded coordinate sequence with SVG separators.</summary>
    private static double[] ReadNumbers(string value)
    {
        if (value.Length > 32_768)
        {
            throw new FormatException("This SVG coordinate list is too long.");
        }

        var position = 0;
        var result = new List<double>();
        foreach (Match match in NumberToken().Matches(value))
        {
            if (value.AsSpan(position, match.Index - position).IndexOfAnyExcept(" ,\r\n\t") >= 0)
            {
                throw new FormatException("Expected a space- or comma-separated SVG coordinate list.");
            }

            result.Add(Number(match.Value));
            position = match.Index + match.Length;
        }

        if (value.AsSpan(position).IndexOfAnyExcept(" ,\r\n\t") >= 0)
        {
            throw new FormatException("Expected a space- or comma-separated SVG coordinate list.");
        }

        return result.ToArray();
    }

    /// <summary>Parses a finite SVG number in invariant culture.</summary>
    private static double Number(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && Math.Abs(number) <= 100_000
            ? number : throw new FormatException("Use finite SVG values within ±100,000.");

    /// <summary>Expands a CSS short-form hex channel.</summary>
    private static byte ReadNibble(char value) => (byte)(17 * Convert.ToInt32(value.ToString(), 16));

    /// <summary>Reads a CSS long-form hex channel.</summary>
    private static byte ReadHexByte(ReadOnlySpan<char> value) => byte.Parse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    /// <summary>Matches one signed finite-number token.</summary>
    [GeneratedRegex(@"[+-]?(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex NumberToken();

    /// <summary>Matches a simple transformation call.</summary>
    [GeneratedRegex(@"([a-z]+)\(([^()]*)\)", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex TransformToken();

    /// <summary>Recognizes CSS URL references to in-document fragment identifiers.</summary>
    [GeneratedRegex(@"url\(\s*#[a-z0-9_.:-]+\s*\)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex LocalCssLink();

    /// <summary>Finds unresolved CSS URL function syntax.</summary>
    [GeneratedRegex(@"url\s*\(", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex PossibleCssLink();

    /// <summary>Describes the fill and stroke properties that SVG elements inherit from their ancestors.</summary>
    /// <param name="Fill">The fill paint: a color, a local gradient reference, or none.</param>
    /// <param name="Stroke">The stroke paint: a color, a local gradient reference, or none.</param>
    /// <param name="StrokeWidth">The stroke thickness in drawing units.</param>
    /// <param name="FillOpacity">The opacity of the fill alone, from 0 to 1.</param>
    /// <param name="StrokeOpacity">The opacity of the stroke alone, from 0 to 1.</param>
    /// <param name="LineCap">The shape of open stroke ends and of each dash.</param>
    /// <param name="LineJoin">The shape of stroke corners.</param>
    /// <param name="Dashes">Alternating dash and gap lengths in drawing units, or empty for a solid stroke.</param>
    /// <param name="DashOffset">The distance into the dash pattern at which the stroke starts.</param>
    private sealed record PaintStyle(string Fill, string Stroke, double StrokeWidth, double FillOpacity, double StrokeOpacity,
        PenLineCap LineCap, PenLineJoin LineJoin, IReadOnlyList<double> Dashes, double DashOffset)
    {
        /// <summary>Gets the SVG initial values: black fill, no stroke, and solid mitered lines with flat ends.</summary>
        internal static PaintStyle Initial { get; } = new("black", "none", 1, 1, 1, PenLineCap.Flat, PenLineJoin.Miter, [], 0);
    }

    /// <summary>Describes the drawn region of the SVG and the natural size it is scaled into.</summary>
    /// <param name="ViewBox">The region of drawing coordinates that is shown.</param>
    /// <param name="Width">The natural width in pixels.</param>
    /// <param name="Height">The natural height in pixels.</param>
    private readonly record struct Viewport(Rect ViewBox, double Width, double Height);

    /// <summary>Describes one axis of the drawing region for gradients that use drawing coordinates.</summary>
    /// <param name="Origin">The coordinate at which the axis starts.</param>
    /// <param name="Extent">The length of the axis.</param>
    private readonly record struct GradientAxis(double Origin, double Extent);
}
