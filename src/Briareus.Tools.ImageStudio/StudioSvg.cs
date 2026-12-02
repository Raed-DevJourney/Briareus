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
internal sealed record StudioSvgPreview(DrawingImage Image, double Width, double Height);

/// <summary>Renders a bounded, static SVG subset using native drawing primitives.</summary>
internal static partial class StudioSvg
{
    internal const int MaximumCharacters = 262_144;
    private const int MaximumNodes = 1500;
    private const int MaximumDepth = 24;
    private static readonly XNamespace SvgNamespace = "http://www.w3.org/2000/svg";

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
        var bounds = ReadViewBox(root);
        var gradients = ReadGradients(root);
        var drawing = new DrawingGroup { ClipGeometry = new RectangleGeometry(new Rect(0, 0, bounds.Width, bounds.Height)) };
        using (var context = drawing.Open())
        {
            context.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, bounds.Width, bounds.Height));
            context.PushTransform(new TranslateTransform(-bounds.X, -bounds.Y));
            DrawChildren(context, root, new PaintStyle("black", "none", 1), gradients, 0);
            context.Pop();
        }

        drawing.Freeze();
        var image = new DrawingImage(drawing);
        image.Freeze();
        return new StudioSvgPreview(image, bounds.Width, bounds.Height);
    }

    /// <summary>Rasterizes the local drawing to a transparent bitmap contained in the selected size.</summary>
    internal static StudioRaster Rasterize(StudioSvgPreview preview, int boundsWidth, int boundsHeight)
    {
        ImageStudioImaging.ValidateSize(boundsWidth, boundsHeight);
        var scale = Math.Min(boundsWidth / preview.Width, boundsHeight / preview.Height);
        var width = Math.Max(1, (int)Math.Round(preview.Width * scale));
        var height = Math.Max(1, (int)Math.Round(preview.Height * scale));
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

    /// <summary>Reads the view box or uses the document width and height.</summary>
    private static Rect ReadViewBox(XElement root)
    {
        if (root.Attribute("viewBox")?.Value is { } value)
        {
            var items = ReadNumbers(value);
            if (items.Length != 4 || items[2] is <= 0 or > 16384 || items[3] is <= 0 or > 16384)
            {
                throw new FormatException("The viewBox needs four numbers. Its width and height must be from 1 to 16,384.");
            }

            return new Rect(items[0], items[1], items[2], items[3]);
        }

        var width = Length(root, "width", 256);
        var height = Length(root, "height", 256);
        if (width is <= 0 or > 16384 || height is <= 0 or > 16384)
        {
            throw new FormatException("SVG dimensions must be larger than zero and no more than 16,384.");
        }

        return new Rect(0, 0, width, height);
    }

    /// <summary>Collects gradients referenced by local fragment identifiers.</summary>
    private static Dictionary<string, Brush> ReadGradients(XElement root)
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
                    "linearGradient" => new LinearGradientBrush
                    {
                        StartPoint = new Point(Fraction(element, "x1", 0), Fraction(element, "y1", 0)),
                        EndPoint = new Point(Fraction(element, "x2", 1), Fraction(element, "y2", 0))
                    },
                    "radialGradient" => new RadialGradientBrush
                    {
                        Center = new Point(Fraction(element, "cx", 0.5), Fraction(element, "cy", 0.5)),
                        GradientOrigin = new Point(Fraction(element, "fx", Fraction(element, "cx", 0.5)),
                            Fraction(element, "fy", Fraction(element, "cy", 0.5))),
                        RadiusX = Fraction(element, "r", 0.5),
                        RadiusY = Fraction(element, "r", 0.5)
                    },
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
        var fill = ReadBrush(style.Fill, gradients);
        var stroke = ReadBrush(style.Stroke, gradients);
        var pen = stroke is not null && style.StrokeWidth > 0 ? new Pen(stroke, style.StrokeWidth) : null;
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
    private static PaintStyle ReadPaintStyle(XElement element, PaintStyle inherited) => new(
        StyleProperty(element, "fill") ?? inherited.Fill,
        StyleProperty(element, "stroke") ?? inherited.Stroke,
        StyleProperty(element, "stroke-width") is { } width ? Math.Clamp(ParseLength(width), 0, 1024) : inherited.StrokeWidth);

    /// <summary>Resolves an inline style property or its presentation attribute.</summary>
    private static string? StyleProperty(XElement element, string name)
    {
        if (element.Attribute("style")?.Value is { Length: <= 4096 } style)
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

    /// <summary>Reads a solid color or resolves a local gradient from its ID.</summary>
    private static Brush? ReadBrush(string value, IReadOnlyDictionary<string, Brush> gradients)
    {
        if (value == "none")
        {
            return null;
        }

        if (value.StartsWith("url(", StringComparison.OrdinalIgnoreCase))
        {
            if (value.StartsWith("url(#", StringComparison.Ordinal) && value.EndsWith(')') &&
                gradients.TryGetValue(value[5..^1], out var local))
            {
                return local;
            }

            throw new FormatException("Gradient references must point to a gradient within this SVG.");
        }

        return new SolidColorBrush(ReadColor(value));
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
        return value.EndsWith("px", StringComparison.Ordinal) ? Number(value[..^2]) : Number(value);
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

    /// <summary>Describes inherited SVG fill and stroke.</summary>
    private sealed record PaintStyle(string Fill, string Stroke, double StrokeWidth);
}
