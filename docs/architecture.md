# Architecture and design decisions

## Microkernel

```text
Briareus.Desktop ──► Briareus.PluginHost ──► Briareus.Contracts
                                                   ▲
                         Briareus.Tools.Base64 ────┤
                        Briareus.Tools.ColorStudio ─┤
                      Briareus.Tools.CronSchedule ──┤
                  Briareus.Tools.UnitConverter ─────┤
                        Briareus.Tools.XmlSchema ───┤
                       Briareus.Tools.YamlEditor ───┤
                        Briareus.Tools.Markdown ────┤
                        Briareus.Tools.Jwt ─────────┤
                                                   │
                        Briareus.Tools.JsonSchema ─┘
                                  │
                                  ▼
                        Briareus.JsonSchema.Core
```

| Project | Responsibility |
| --- | --- |
| `Briareus.Desktop` | Owns the WPF shell, navigation, diagnostics, and shared theme. |
| `Briareus.PluginHost` | Finds local packages, validates manifests, and loads the tool and its private dependencies. |
| `Briareus.Contracts` | Defines `IDeveloperTool`, the shared interface for registering a tool and supplying its WPF view. |
| `Briareus.Tools.Base64` | Owns local Base64 conversions, bounded file handling, and raster image previews. |
| `Briareus.Tools.ColorStudio` | Owns color selection, sRGB conversion, palette discovery, gradients, and contrast checks. |
| `Briareus.Tools.JsonSchema` | Owns editors, state, file dialogs, contextual help, and accessibility for the JSON workflows. |
| `Briareus.Tools.Jwt` | Owns local token decoding, read-only results, contextual help, and transient editor state. |
| `Briareus.Tools.Markdown` | Owns Markdown file operations, document state, the visual writing surface, source editing, and the local preview. |
| `Briareus.Tools.CronSchedule` | Owns cron schedule construction, validation, and English descriptions. |
| `Briareus.Tools.UnitConverter` | Owns the measurement unit catalog, local conversions, input validation, and result copying. |
| `Briareus.Tools.XmlSchema` | Owns local XML editing, XSD inference and export, XSD validation, and source diagnostics. |
| `Briareus.Tools.YamlEditor` | Owns local YAML editing and storage, source diagnostics, and YAML stream validation. |
| `Briareus.JsonSchema.Core` | Implements file-independent JSON inference, static C# inspection, and C# generation. |

Each tool has a separate assembly load context. The host shares its contract assembly with each tool to preserve type identity. The Desktop project uses build-only references and packages each bundled tool in its own `Plugins` subdirectory. The running host finds the bundled tools through the manifest mechanism used for additional tools. [.NET plugin architecture](https://learn.microsoft.com/en-us/dotnet/core/tutorials/creating-app-with-plugin-support)

The shell opens JSON Schema on launch when that tool is installed. With another set of packages, it opens the first available tool.

## Unit Converter design

The standalone WPF plugin uses an in-process conversion engine with a documented catalog of measurement units. The engine checks that both units belong to the same category, applies scale factors and temperature offsets, and returns a validation message for results outside its numeric range. Unit symbols identify US and imperial volume measures and distinguish powers of 1,000 and 1,024 for data sizes. Input, conversion, and clipboard output are local. [BIPM SI Brochure](https://www.bipm.org/en/publications/si-brochure) · [NIST unit conversion factors](https://www.nist.gov/pml/special-publication-811/nist-guide-si-appendix-b-conversion-factors) · [NIST binary prefixes](https://pml.nist.gov/cuu/Units/binary.html)

## Cron Schedule design

The WPF plugin uses one local parser for the schedule builder and English explanation. It validates the five Unix/Cronie fields and reads supported `@` aliases. It applies Cronie's date and weekday matching rules and distinguishes an every-field step from an elapsed interval. It processes expressions only as schedule text. The scheduler on the target machine controls time zones, daylight-saving behavior, and execution. [Cronie crontab manual](https://github.com/cronie-crond/cronie/blob/master/man/crontab.5) · [Cronie day matching](https://github.com/cronie-crond/cronie/blob/master/src/cron.c)

## YAML Editor design

The WPF plugin uses AvalonEdit for editing and highlighting. Source remains as the user entered it, including comments, whitespace, and line breaks. The editor inserts two spaces for a Tab keystroke. A debounced parse updates the validation summary and the separate Validation tab, and each diagnostic points back to the source. The status uses words alongside icons and themed selection cues.

The validator consumes YamlDotNet parser events, bounds the input, and checks document-scoped anchor references and duplicate mapping keys with YAML 1.2 Core semantics. It keeps aliases as references and treats application tags as data. Application-level validation belongs to the consumer of the file. [YAML 1.2.2 specification](https://yaml.org/spec/1.2.2/) · [YamlDotNet](https://www.nuget.org/packages/YamlDotNet/18.1.0)

## XML Schema design

The XML workspace uses .NET XML readers and `XmlSchemaInference`. Inference treats the current document as an example. Multiple namespaces can yield separate read-only schemas. Validation compiles the supplied XSD 1.0 set and resolves imports by namespace from the files explicitly loaded in the workspace. Include and redefine require a combined schema. XML and XSD parsing happen locally with bounded input, DTD processing prohibited, and automatic external resource retrieval disabled. [XmlSchemaInference](https://learn.microsoft.com/dotnet/api/System.Xml.Schema.XmlSchemaInference.InferSchema) · [XmlReader settings](https://learn.microsoft.com/dotnet/fundamentals/runtime-libraries/system-xml-xmlreadersettings)

## Base64 Converter design

The plugin separates byte and UTF-8 conversion from image handling and WPF controls. It uses the standard padded Base64 alphabet and accepts line-wrapped input. Text decoding validates UTF-8. The tool keeps source and output in memory and writes only to files the user selects. The input limit is 16 MiB of bytes. Large results use a bounded on-screen preview and retain the full value for clipboard and file export.

Image conversion recognizes supported raster formats from their bytes. The preview uses the first frame and enforces image dimensions and pixel limits. Images loaded from a file retain their original bytes for export. Clipboard bitmaps are encoded as PNG. Base64 image data URLs are handled locally. Base64 encodes data and provides no confidentiality.

## Color Studio design

| Workflow | Reference |
| --- | --- |
| Enter a color code, compare representations, and create two-color gradients. | [ColorHexa examples](https://www.colorhexa.com/examples) · [ColorHexa gradient generator](https://www.colorhexa.com/color-gradient) |
| Discover four-color palettes by theme and shuffle to another combination. | [Color Hunt Random](https://colorhunt.co/palettes/random) · [Color Hunt pastel discovery](https://colorhunt.co/palettes/pastel%2Brandom) |
| Pick a hue and create related palettes such as complementary, analogous, or triadic. | [Canva Color Wheel](https://www.canva.com/colors/color-wheel/) |
| Pick colors visually, copy code formats, and inspect tints, shades, and tones. | [HTML Color Codes Color Picker](https://htmlcolorcodes.com/color-picker/) |

Color Studio uses an opaque sRGB value for each swatch and keeps color mathematics separate from the WPF controls. Conversion output uses invariant formatting for pasting into code. CMYK values use an approximate conversion for reference. The contrast checker measures the selected pair using relative luminance and reports WCAG text thresholds. [CSS Color Module Level 4](https://www.w3.org/TR/css-color/) · [WCAG minimum contrast](https://www.w3.org/WAI/WCAG22/Understanding/contrast-minimum.html) · [WCAG enhanced contrast](https://www.w3.org/WAI/WCAG22/Understanding/contrast-enhanced.html)

The packaged palette collection is authored for Briareus. Shuffling and all calculations run in the plugin. The original WPF interface uses the shared theme, a graphical picker, and keyboard-accessible color inputs. CSS is exported through the clipboard on request.

## Startup and Windows identity

The WPF startup window renders before the shell discovers plugins and closes when the shell is shown. The main window starts maximized with the standard Windows caption controls. The artwork depicts a different developer-tool pennant in each hand, with JSON and schema prominent. Windows High Contrast hides the large illustration and uses the system palette for the text. The shell header and startup window share a compact version of the flag artwork. The native `.ico` packages 15 sizes from 16 to 256 pixels for the executable and shell window. [WPF application management](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/app-development/application-management-overview) · [Windows icon construction](https://learn.microsoft.com/en-us/windows/apps/design/iconography/app-icon-construction)

The shell supplies themed vector glyphs for navigation and Help. Bundled tools have dedicated glyphs, and newly registered tools use the default tool glyph. A WPF adorner draws the dark workspace's pointer glow and click ripple without intercepting input. Windows High Contrast hides the glow, and turning off animation effects suppresses the ripple. [WPF adorners](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/controls/adorners)

<details>
<summary>Splash artwork prompt used with built-in ImageGen</summary>

Use case: stylized-concept. Asset: premium landscape startup splash artwork for Briareus, a Windows developer toolbox. Create a dignified cinematic fine-art illustration of Briareus, the Hundred-Handed One from Greek mythology, from the waist up. He is an ancient obsidian-and-bronze sculpture brought to life. In silhouette many real sculptural arms and clearly readable open hands fan out in layers behind his shoulders in a symmetrical sunburst of branching forms, with fainter concentric lines carrying the motif outward. Include one frontal face and balanced limbs, several distinct foreground hands and numerous shadowed arm layers evoking a hundred hands. Calm inventor and maker energy, no violence, no weapons. Palette: ink black, deep slate navy, patinated bronze, restrained luminous sea-glass mint/teal rim lighting. High contrast with finely textured surfaces and lots of dark negative space. Position the entire Titan and radiating hands on the RIGHT 60 percent of a wide landscape 16:10 composition, hero center at about 73 percent horizontal and 47 percent vertical, filling the right side. Keep the LEFT 40 percent a nearly black matte navy gradient with no objects and no bright details, for real WPF typography later. The transition should feel natural. Frame-filling continuous artwork, art only. No text, no letters, no graphics, no UI controls, no logos, no watermark, no borders. Sophisticated balanced high-end desktop product artwork, sculptural depth, cinematic light, controlled fine detail.

</details>

<details>
<summary>Final developer-tool flag prompts used with built-in ImageGen</summary>

Precisely EDIT this square Windows app icon of the bronze six-armed Titan Briareus. Preserve its centered recognizable statue face, sculpted beard, drapery, six hands, teal lighting, dark navy rounded-square tile and transparent corners. Only replace what the hands hold: replace the six solid metal tool signs with SIX SHORT CLOTH FLAGS, each on a clearly visible short dark bronze flagpole gripped by its corresponding hand. Each flag has a clearly readable small fabric wave, not a metal plate or card, a recognizable crisp pennant shape, bold contrasting symbol, and no words or national or company flag designs. Preserve the exact six developer-tool symbols and placements: upper left `{ }` mint JSON braces on forest green cloth; middle left a three-node branching schema tree on bronze-charcoal cloth; lower left a light validation check mark on muted teal cloth; upper right the terminal `>_` on inky navy cloth; middle right the code `</>` on warm dark plum cloth; lower right a `+` and `−` in contrasting halves on moss and muted burgundy cloth. All six flags have their own clearly gripped poles, flags stay inside the tile and clear of the Titan face. Keep the face dominant, sculptural teal / bronze palette, and strong readable silhouette when very small. No extra hands, no bare hands, no plain flags, no watermark; fully transparent outside the tile.

Precisely EDIT this wide 16:10 Briareus startup artwork. Preserve the exact identity, head, arms, outfit, statue texture, bronze and teal palette, pose, dramatic lighting, and ten visibly positioned hands. Keep the LEFT 36 percent nearly black and clear for separately rendered actual title text. Change only the items held by every hand: replace all ten rigid technology plates with beautiful short CLOTH FLAGS (pennants, banners, and swallowtails) on short ornate bronze flagstaffs, with each hand securely gripping its individual staff. Each flag must be distinct and carry exactly one bold developer-tool symbol. Preserve existing assignment and make the two foreground flags most prominent: lower foreground left large gold `{ }` JSON braces on rich teal; lower foreground right a bright branching schema tree on navy; ascending left background a `+` and `−` diff flag, a `>_` terminal flag, a `</>` code flag, and a checkmark validation flag; ascending right background a text indent lines flag, a stacked-file flag, a search magnifier flag, and a pair of curved conversion arrows flag. The flags clearly have gently flowing cloth, varied muted teal, petrol, navy, charcoal, warm brass embroidery and a little soft burgundy, and clearly readable outlined symbols. Keep all flags near the original tool positions and the left title-safe space dark. Do not add extra hands or objects. No plain or national flags, no lettering/words, no title, no logos, no watermark.

</details>

## Install or update a tool

1. Build a Windows class library against `Briareus.Contracts`. Implement `IDeveloperTool` in a public nongeneric class with a public parameterless constructor. Keep `Id` stable across releases and use `EnableDynamicLoading` for the tool project. Set `Private="false"` and `ExcludeAssets="runtime"` on the contract reference so its assembly stays with the host.
2. Put the DLL, its `.deps.json`, and its private runtime dependencies in a dedicated folder. Add a `tool.json` with the stable ID, the relative DLL filename, and the fully qualified entry type.
3. Close Briareus and put the folder directly under `Plugins` beside the executable or `%LOCALAPPDATA%\Briareus\Plugins`. Restart Briareus. If two packages declare the same ID, the application directory takes precedence over the per-user directory and Briareus reports the duplicate.
4. To update a tool, close Briareus and replace its DLL. If its dependencies or manifest changed, replace those files as well. Restart to activate the new version. The host executable can stay in place when the contract remains compatible.

```json
{
  "id": "example-tool",
  "assembly": "Example.Tool.dll",
  "entryType": "Example.Tool.ExampleDeveloperTool"
}
```

Use the dynamic resources in `WorkspaceTheme.xaml` for editor surfaces, text, buttons, tabs, borders, and focus states. Include visible workflow help, button and editor tooltips, accessible control names, and durable automation IDs. AvalonEdit supports syntax highlighting for JSON, C#, XML, HTML, and other languages. Markdown file controls stay native WPF, with a local WebView2 surface for ProseMirror and Mermaid. [AvalonEdit](https://github.com/icsharpcode/AvalonEdit) · [WebView2 local content](https://learn.microsoft.com/microsoft-edge/webview2/concepts/working-with-local-content)

## Trust and file handling

Installing a local plugin grants it the app's Windows process permissions. Install DLLs from sources you trust. Package validation checks paths and entry points, and the load context isolates dependency resolution. Process isolation would be required to run untrusted plugin binaries safely. [Microsoft .NET plugin guidance](https://learn.microsoft.com/en-us/dotnet/core/tutorials/creating-app-with-plugin-support)

JSON and JSON Schema are parsed as data. C# source is parsed and inspected with Roslyn. The app does not run the submitted source, resolve a supplied project, or load custom runtime code from it. Schema references are resolved within the input document, and the tool does not fetch external schemas. [JSON Schema draft 2020-12](https://json-schema.org/draft/2020-12)

The JWT Viewer decodes compact tokens in memory with a 128 Ki-character input limit and bounded JSON depth. Decoded content is untrusted. A JWS shows the protected header and claims with signature status, and a JWE shows its protected header with an encrypted-claims notice. The viewer uses no network calls or signing keys, and clears the input, editor history, and displayed data when the user clears the token or changes tools. [JWT specification](https://www.rfc-editor.org/rfc/rfc7519.html) · [JWT security practices](https://www.rfc-editor.org/rfc/rfc8725.html)

## Markdown editor design

- The native plugin owns local file commands and draft state. The saved file is UTF-8 Markdown. A clean open and save preserves the source text and UTF-8 BOM choice. New and Open prompt when changes are unsaved.
- The Write surface uses ProseMirror to read and serialize Markdown. Source keeps the original text until the user edits it. Write directs users to Source when converting an unsupported construct into its editor model could change its meaning. Preview remains available for those files. [ProseMirror Markdown support](https://github.com/ProseMirror/prosemirror-markdown)
- Visual tables use ProseMirror's table extension and GitHub Flavored Markdown pipe tables. Briareus uses reserved comments for table dimensions, borders, and document margins, and typed spans for font features. The tokenizer recognizes those records explicitly. Preview builds presentation styles from validated numbers, font names, and colors after sanitizing the document. [ProseMirror tables](https://github.com/ProseMirror/prosemirror-tables) · [GitHub Flavored Markdown](https://github.github.com/gfm/)
- The native image picker reads bounded local raster files. Write stores each image in its Markdown link as an image-only data URL and includes the author's alternative text. The editor validates the file format before rendering and keeps document links inactive.
- WebView2 loads packaged assets through a private local origin. The restricted message protocol exchanges text, document revisions, and file-command identifiers. The native process controls filesystem access. Preview treats raw HTML as text and renders sanitized Mermaid output with strict settings. External navigation and document resource requests stay blocked. [WebView2 security guidance](https://learn.microsoft.com/microsoft-edge/webview2/concepts/security) · [Mermaid security configuration](https://mermaid.js.org/config/schema-docs/config.html)
- The JavaScript sources and npm lockfile travel with the repository. The build publishes the browser assets and WebView2 loader with the Markdown plugin. The plugin uses the standard WPF WebView2 control and the solution's existing Windows target. The installed app renders from the local package without Node.js or a CDN. [WebView2 in WPF](https://learn.microsoft.com/microsoft-edge/webview2/platforms/wpf)

## Conversion semantics

- The JSON input editor validates and formats the same document used for schema inference. Formatting changes only whitespace between tokens and preserves string escapes, number spellings, and member order. Syntax errors point into the original editor text, including positions after Unicode characters or at end of input. Invalid drafts stay available for correction.
- JSON inference combines all observed array items. It marks a property as required when it occurs in every sampled object of the same shape. Empty arrays provide no evidence for an item type.
- **Generate C#** transfers the current inferred schema as one undoable change in the **JSON Schema to C#** input. Opening, pasting, and transferring a schema all use the same code generator and read-only preview.
- The C# editor keeps an AvalonEdit document and undo history for each opened source. It checks an immutable workspace snapshot after typing pauses. Roslyn reports syntax and declaration errors with positions in the physical source file. Briareus uses the resolved model types from the same snapshot for schema generation. Editing a buffer supersedes previous diagnostics and disables export until the new schema is ready. [AvalonEdit](https://github.com/icsharpcode/AvalonEdit) · [Roslyn syntax diagnostics](https://learn.microsoft.com/en-us/dotnet/api/microsoft.codeanalysis.syntaxtree.getdiagnostics)
- C# errors retain inline markers. The footer shows one current diagnostic across C# source and sample JSON. Status areas preserve line breaks, wrap long messages, and scroll when the text exceeds the available height. F8 cycles through C# errors and opens the corresponding source file when a location is available.
- C# inspection uses .NET framework metadata and the selected source files. It accounts for nullability, local DTOs, partial declarations, common `System.Text.Json` attributes such as `JsonPropertyName`, `JsonIgnore`, `JsonInclude`, and `JsonRequired`, and common data annotations such as `Range` and `StringLength`. Add the source for referenced types. Project settings, third-party dependencies, and behavior implemented by custom converters are outside this workflow. The editable sample is a starting point when building real test data.
- Code generation supports object models, arrays, local references, nullable types, and string enums. Shapes with no single CLR representation can use `JsonElement`. The generated models preserve JSON property names for `System.Text.Json`. Validate the original schema separately when the application needs to enforce schema constraints.

## Development workflow

Use `main` as the trunk and keep topic branches short-lived. Deliver one story at a time. Review code and run the relevant unit, integration, and desktop automation tests before merging. Use an interactive Windows session to check keyboard navigation, file dialogs, visual layout, and how failure messages appear. Record changes to the tool contract and architecture here as they are made. Remove the run's temporary build and test files after validating the published deliverables.
