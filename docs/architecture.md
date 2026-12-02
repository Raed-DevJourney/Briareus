# Architecture and design decisions

## Microkernel

```text
Briareus.Desktop ──► Briareus.PluginHost ──► Briareus.Contracts
                                                   ▲
                       Briareus.Tools.ApiClient ────┤
                         Briareus.Tools.Base64 ────┤
                        Briareus.Tools.ColorStudio ─┤
                      Briareus.Tools.CronSchedule ──┤
                    Briareus.Tools.Cryptography ────┤
                           Briareus.Tools.DevUi ────┤
                   Briareus.Tools.GuidGenerator ────┤
                        Briareus.Tools.HtmlEditor ──┤
                     Briareus.Tools.ImageStudio ────┤
                        Briareus.Tools.Markdown ────┤
                    Briareus.Tools.McpInspector ────┤
                  Briareus.Tools.NetworkMonitor ────┤
                  Briareus.Tools.UnitConverter ─────┤
                        Briareus.Tools.Jwt ─────────┤
                        Briareus.Tools.XmlSchema ───┤
                       Briareus.Tools.YamlEditor ───┤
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
| `Briareus.Tools.ApiClient` | Owns request editing, explicit API requests, response inspection, and local request storage. |
| `Briareus.Tools.Base64` | Owns local Base64 conversions, bounded file handling, and raster image previews. |
| `Briareus.Tools.ColorStudio` | Owns color selection, sRGB conversion, palette discovery, gradients, and contrast checks. |
| `Briareus.Tools.CronSchedule` | Owns cron schedule construction, validation, and English descriptions. |
| `Briareus.Tools.Cryptography` | Owns local digests, authenticated encryption, and cryptography file workflows. |
| `Briareus.Tools.DevUi` | Owns the WPF connection profiles, test prompts, and private DevUI browser. |
| `Briareus.DevUi.Host` | Runs the Microsoft DevUI web application and connects its agents to a selected provider. |
| `Briareus.Tools.GuidGenerator` | Owns GUID generation, formatting, and text or JSON export. |
| `Briareus.Tools.HtmlEditor` | Owns the HTML/CSS source workspace, local export, and isolated browser preview. |
| `Briareus.Tools.ImageStudio` | Owns the Paint, SVG, Icons, and Batch workspaces and their shared imaging logic. |
| `Briareus.Tools.JsonSchema` | Owns editors, state, file dialogs, contextual help, and accessibility for the JSON workflows. |
| `Briareus.Tools.Jwt` | Owns local token decoding, read-only results, contextual help, and transient editor state. |
| `Briareus.Tools.Markdown` | Owns Markdown file operations, document state, the visual writing surface, source editing, and the local preview. |
| `Briareus.Tools.McpInspector` | Owns explicit MCP server connections, primitive discovery and execution, client simulations, and traffic inspection. |
| `Briareus.Tools.NetworkMonitor` | Owns the registered device inventory, polling, local adapter counters, alerting, and availability history. |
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

## Agent Diagnostics design

The Windows plugin launches a bundled ASP.NET Core companion when the user starts a session. The companion binds a dynamically selected IPv4 loopback port. Startup settings and a random per-session token travel over the process input pipe. The private WebView2 profile sends that token only to the issued loopback origin. The companion validates the host, origin, and token on every UI and API request. Closing the pipe stops the companion. [Microsoft DevUI](https://learn.microsoft.com/en-us/agent-framework/integrations/by-component/ui/devui/) · [WebView2 security](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/security)

The native connection screen uses WPF theme resources. It passes colors and high-contrast updates to the embedded web frontend. The optional local assistants use deterministic processing for sample chat, JSON Schema inference, suggested API checks, and MCP trace summaries. Test prompts and noncredential profiles are user-selected files. A second Foundry Prompt Agent version can be registered in the same session. Test prompts can be copied and run against either version.

Model-backed chat sends messages to the chosen provider. The Foundry adapter restricts endpoints to Azure public-cloud project and agent addresses and supports Entra browser sign-in or an existing Azure CLI sign-in. Foundry controls the configuration of existing agents. API keys remain in the session and leave the desktop process through the private startup pipe. Live cloud access and any Foundry trace inspection depend on the selected endpoint and the user's Azure permissions. [Foundry Agent Service](https://learn.microsoft.com/en-us/agent-framework/integrations/by-component/agent-services/foundry) · [Foundry tracing](https://learn.microsoft.com/en-us/azure/foundry/observability/how-to/trace-agent-setup)

## API Client design

The client snapshots a request on Send. `SocketsHttpHandler` validates server certificates and leaves redirects and persistent cookies disabled. Automated checks evaluate the response to that send. Credentials and resolved variables are session values. Local request drafts store editable source and reject literal credentials in commonly sensitive header and query fields. Postman v2.0 and v2.1 imports read supported request data and preserve folder names for navigation. Imported scripts, authentication, and attachment paths are left behind. [SocketsHttpHandler](https://learn.microsoft.com/en-us/dotnet/api/system.net.http.socketshttphandler) · [Postman collection schemas](https://schema.postman.com/)

The build covers HTTP, GraphQL request bodies, server-sent event inspection, and per-request response checks. GraphQL schema introspection, WebSocket and gRPC workspaces, interactive OAuth, request scripting, collection automation and CI reporting, OpenAPI/HAR import, and a local mock designer sit outside this release.

## Hashing & Encryption design

The hashing engine computes selected algorithms as it streams file chunks. Verification compares decoded digest bytes with a fixed-time operation. Encryption uses the OS-backed random generator for a fresh salt and derives a key for each envelope with Argon2id, PBKDF2, or HKDF for a raw key. AES-GCM and ChaCha20-Poly1305 authenticate the versioned header and each record's index and length. File decryption verifies all records before writing private staged plaintext. A same-directory rename publishes the result after decryption succeeds. [Argon2](https://www.rfc-editor.org/rfc/rfc9106.html) · [HKDF](https://www.rfc-editor.org/rfc/rfc5869.html)

The first file format is a Briareus envelope for authenticated symmetric encryption. Raw ciphertext interchange, AES-CBC compatibility, and public-key or recipient-based encryption sit outside this release.

## Image Studio design

One Image Studio plugin hosts four workspaces over shared imaging logic. Raster work uses bounded Windows Imaging Component decoders and static encoders. SVG is parsed as bounded XML and previewed through native drawings with a supported element set. The icon packager assembles PNG frames in a Windows ICO container. Batch conversion reuses the raster resizing and encoding path. [WPF imaging](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/graphics-multimedia/imaging-overview)

This Windows build focuses on static image workflows, local SVG editing, layered raster painting, and icon packaging. The specification's GPU and cross-platform imaging core, non-destructive adjustment stacks, advanced vector path editing, modern and animated codec coverage, and macOS or Android icon exports sit outside this release.

### Paint workspace

The Paint & Filters workspace separates rules from the screen. `PaintWorkspaceViewModel` holds the tool, brush, layer, zoom, busy and unsaved state and every rule about them. `ImageStudioView` binds its fields to it, forwards pointer and key input, and owns only what is purely visual: the display bitmap, the zoomed size and the pixel grid. Questions to the user go through `IPaintWorkspaceDialogs`, which the view implements with Windows dialogs and tests implement with prepared answers. The SVG, Icon and Batch workspaces still live in the view's code-behind; they are candidates for the same split.

| Decision | Reason |
| --- | --- |
| A stroke is tracked in a coverage map, and each touched pixel is recomputed from the pixel it had before the stroke | Overlapping parts of one stroke cannot build up, so the opacity is applied once to the whole stroke |
| A brush segment is a round-capped line measured by distance; pencil uses clipped Bresenham pixels | Brushes retain smooth edges, while pencil diagonals have no partially covered neighboring pixels |
| Undo stores only the 128 × 128 tiles an edit actually changed, and swaps them with the layer on undo and redo | Each full tile is 64 KiB, below the large-object-heap threshold. A stroke does not copy a 59 MB layer. The history holds 50 steps within 256 MiB; zero-alpha and identical-pixel strokes add no history |
| The view keeps one `WriteableBitmap` and redraws only the changed area, once per frame | Painting stays responsive on a large canvas, because the work follows the size of the change, not of the canvas |
| An image may be 8,192 pixels on a side and 16,777,216 pixels in area | A 5K screenshot (5,120 × 2,880) opens, and every pixel buffer stays within 64 MiB |
| The layers of one painting may use 384 MiB | Eight layers up to about 12.5 million pixels, six on the largest canvas |
| Icon scaling and the smooth sampler run off the screen's thread, and output rows are computed in parallel | Scaling a 4,096 × 4,096 master to seven sizes took seconds on the screen's thread |

Zoom is the number of screen pixels per image pixel, so 100% is exact at any display scaling. Below 200% the canvas is smoothed; from 200% pixels have hard edges, and from 800% a grid outlines them.

## GUID Generator design

The generator uses `Guid.NewGuid` and `Guid.CreateVersion7` from .NET. It holds the current batch in memory and renders the same values when the output format changes. Version 7 sorts by its embedded millisecond timestamp across distinct timestamps. The .NET generator uses random fields within the same millisecond. [UUID specification](https://www.rfc-editor.org/rfc/rfc9562.html) · [.NET version 7 API](https://learn.microsoft.com/en-us/dotnet/api/system.guid.createversion7)

## MCP Inspector design

The native WPF view follows the official Inspector's connection, discovery, invocation, protocol, and console workflows. The plugin owns its SDK and dependencies. The transport delegates negotiation and message handling to the MCP C# SDK. Legacy connections use `initialize` and current connections use `server/discover` and per-request metadata. The primitive layer validates and prepares arguments, follows bounded pagination, and keeps the wire result available alongside a readable content summary. [Official Inspector web reference](https://modelcontextprotocol.io/docs/2026-07-28/tools/inspector/web) · [MCP versioning](https://modelcontextprotocol.io/specification/2026-07-28/basic/versioning) · [MCP C# SDK](https://www.nuget.org/packages/ModelContextProtocol.Core/2.4.0)

The operator chooses the executable or URL and initiates each connection and request. Local processes launch directly, with individual argument values and redirected standard streams. HTTP uses platform TLS validation, disables redirects, and holds authentication settings in memory. Browser OAuth uses the SDK, an approved issuer, and a loopback redirect. Local client simulations include configured roots and deterministic sampling. Form elicitation can ask the operator for JSON and validate the answer before submission. URL elicitation uses decline behavior. [MCP Streamable HTTP](https://modelcontextprotocol.io/specification/2026-07-28/basic/transports/streamable-http) · [MCP authorization](https://modelcontextprotocol.io/specification/2026-07-28/basic/authorization)

The shell accepts an optional workspace shutdown contract. It first runs the existing close checks, then waits within a fixed deadline for the inspector to cancel active work and close its transport. Local servers receive end-of-input with a short exit grace period. Streamable HTTP can terminate an active server session through the SDK.

The bounded trace separates protocol traffic, HTTP metadata, and stdio diagnostics. It correlates request IDs to show elapsed time, annotates invalid envelopes, and redacts known connection secrets and common credential fields before display and export. Imported traces are parsed as offline data. To reissue a recorded request, load it into the composer and review it before sending. The trace records decoded HTTP messages and metadata. It is a diagnostic history rather than a network capture.

Modern subscriptions use the SDK to keep a cancellable stream open for capability and resource updates. Tool schemas populate the SDK's routing metadata for selected calls. Typed extension clients support Tasks and Skills when the server exposes them. MCP App metadata and resources can be inspected, with a static preview isolated from scripting and network requests. Active MCP App hosting, live sampling, the Server Cards and Events extensions, automated enterprise authorization, and a headless conformance runner remain outside this implementation. [MCP C# SDK releases](https://github.com/modelcontextprotocol/csharp-sdk/releases) · [Tasks SDK](https://csharp.sdk.modelcontextprotocol.io/v2/concepts/tasks/tasks.html) · [MCP extension registry](https://modelcontextprotocol.io/extensions/overview)

## Network Monitor design

The standalone WPF plugin starts paused. A cancellable poller checks each enabled registered host with ICMP and one optional TCP connection. When a port is configured, its reachability determines service availability even if the host filters ICMP. Polling uses bounded concurrency and timeouts. Passive discovery refreshes the existing local IPv4 neighbor cache and records new addresses and changed MAC mappings. The cache is a view of recently observed addresses, so its entries need operator review before they are registered for monitoring. [Windows ARP cache](https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/arp) · [.NET ICMP polling](https://learn.microsoft.com/en-us/dotnet/api/system.net.networkinformation.ping.sendpingasync)

The state engine owns time-weighted availability, sustained alert transitions, acknowledgements, parent dependencies, and maintenance windows. It excludes intentionally paused and unobserved time. The versioned local workspace is stored under `%LOCALAPPDATA%\Briareus\NetworkMonitor` and replaced atomically. Retention keeps up to 512 recent checks per device for 14 days, 30 days of hourly rollups, and 365 days of daily rollups. CSV exports include current availability and the two rollup tiers. Local telemetry samples Windows CPU, memory, disk, and adapter counters. Per-adapter pause starts a fresh counter baseline on resume. [Windows CPU counters](https://learn.microsoft.com/en-us/windows/win32/api/processthreadsapi/nf-processthreadsapi-getsystemtimes)

The optional UDP Syslog listener binds one operator-selected interface address. It scopes intake to loopback and literal IPs registered in the monitor, caps message length and queued events, and closes when monitoring stops. Events are displayed as plain text with arrival time and source. UDP source addresses are filter inputs and do not establish authenticated sender identity. [Syslog protocol](https://www.rfc-editor.org/rfc/rfc5424)

The desktop implementation covers device checks, local utilization, in-app alerts, manually assigned topology, CSV, passive neighbor inventory, and Syslog. The specification's remote SNMP counters and traps, flow telemetry, external escalation channels, automatic subnet sweeps, UDP service probes, and PDF reports are extension points.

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

## HTML/CSS Editor design

Separate source tabs, a starter page, and manual Run follow the workflows in OneCompiler and JSFiddle. The optional automatic HTML/CSS preview waits for a pause in typing, following CodePen's editing workflow. The native WPF interface uses Briareus's shared theme, with viewport presets for responsive testing. [OneCompiler HTML editor](https://onecompiler.com/html) · [JSFiddle panels and Run](https://docs.jsfiddle.net/getting-started) · [CodePen automatic previews](https://blog.codepen.io/documentation/auto-updating-previews/)

AvalonEdit supplies the native source controls and renders diagnostics inline. AngleSharp reports HTML parser errors at source locations, parses fragments and complete documents, and inserts the editor's stylesheet. A bundled esbuild executable checks CSS, JavaScript, and TypeScript syntax and emits browser JavaScript for TypeScript. The compiler transforms source supplied via standard input with fixed arguments, a timeout, and no module resolution. Individual saves preserve the editor text. Standalone export embeds the CSS and optionally the selected script. [AvalonEdit](https://github.com/icsharpcode/AvalonEdit) · [AngleSharp](https://www.nuget.org/packages/AngleSharp/1.11.0) · [esbuild transform API](https://esbuild.github.io/api/#transform)

WebView2 serves the application-generated shell from memory and renders author content inside an opaque sandboxed frame. Manual Run can opt in to a single script with a fresh content security policy nonce. A narrow message bridge accepts bounded runtime-error text from the trusted shell. The browser disables native host objects and restricts navigation, external resources, permissions, downloads, and popups. It uses a private controller with its own profile. Document parsing, disk reads, and preview generation are bounded. [WebView2 security guidance](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/security) · [Serving local WebView2 content](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/working-with-local-content)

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
4. Optionally add a `help.md` beside `tool.json`. Briareus shows it as the tool's topic in the guide window. See **Help system design** for the format.
5. To update a tool, close Briareus and replace its DLL. If its dependencies or manifest changed, replace those files as well. Restart to activate the new version. The host executable can stay in place when the contract remains compatible.

```json
{
  "id": "example-tool",
  "assembly": "Example.Tool.dll",
  "entryType": "Example.Tool.ExampleDeveloperTool"
}
```

Use the dynamic resources in `WorkspaceTheme.xaml` for editor surfaces, text, buttons, tabs, borders, and focus states. Include visible workflow help, button and editor tooltips, accessible control names, and durable automation IDs. AvalonEdit supports syntax highlighting for JSON, C#, XML, HTML, and other languages. Markdown file controls stay native WPF, with a local WebView2 surface for ProseMirror and Mermaid. [AvalonEdit](https://github.com/icsharpcode/AvalonEdit) · [WebView2 local content](https://learn.microsoft.com/microsoft-edge/webview2/concepts/working-with-local-content)

## Help system design

**Decision.** The guide opened by **App help** and `F1` is assembled at startup from two sources. The shell owns five general topics, compiled into `Briareus.Desktop` as embedded resources from `Help/Guides/*.md`. Each tool package owns its own guide, a `help.md` file beside its `tool.json`.

**Why the tool owns its guide.** The shell does not know what a tool does, and must not: that is the point of the microkernel. Keeping a guide in the package means it is written, versioned, and shipped with the code it describes, and a tool installed later brings its help with it. The alternative, a help file in the shell for each tool, would have to change whenever a tool changed and could not cover third-party tools.

**Why a file and not a contract member.** A guide is data. Reading a file needs no change to `IDeveloperTool`, so existing tools stay compatible, and a guide can be corrected without rebuilding the tool. `ToolCatalog` reads the file through the same path checks as the manifest, limits it to 512 KB of strict UTF-8, and exposes the text in `ToolCatalog.Guides`. A guide that cannot be read is reported in Plugin diagnostics and the tool still loads. A tool with no guide gets a short topic built from its name and description.

**Why a small Markdown subset.** Guides are plain text that reads well in a repository and in a diff. `HelpMarkdown` accepts one title, two heading levels, paragraphs, bullets, numbered steps, notes, pipe tables, and strong and code emphasis. It has no links, images, or HTML, so a guide from an untrusted package cannot make the application load anything. `HelpDocumentRenderer` turns the parsed blocks into a WPF `FlowDocument` whose colors are theme resource references, so the guide follows the contrast setting like the rest of the shell.

**Resource budgets.** The file reader counts actual bytes in chunks without trusting a reported stream length, and removes only one leading UTF-8 BOM. List continuations use one builder per item, not repeated string concatenation. Before WPF construction, `HelpContentLimits` enforces 2,000 blocks, 200 headings, 16 columns and 500 body rows per table, 500 items per list, 256 runs per text, and 10,000 text elements across a guide. Excessive structure produces an explicit diagnostic note in that tool's guide, without disabling the tool or aborting startup. Ragged table rows are normalized: missing cells are padded, and extra cells are preserved as text in the last column. Inline-code pipes are retained. Invisible directional overrides and control characters are displayed as escaped code points, not executed as text direction controls. Plain text is cached for searching; whitespace-separated search terms must all appear somewhere in the topic.

**Structure.**

| Type | Responsibility |
| --- | --- |
| `ToolGuide` (PluginHost) | Reads and bounds a package's `help.md` |
| `HelpMarkdown` | Parses guide text into blocks. Pure, with no UI types |
| `HelpContentLimits` | Bounds guide structure before native text elements are allocated |
| `HelpGuide` and the block records | The parsed guide, its summary, sections, and text search |
| `HelpLibrary` | Orders the topics and answers lookups and searches |
| `HelpDocumentRenderer` | Lays a guide out as a `FlowDocument` |
| `HelpWindow` | Connects the library and renderer to the controls |

**Behavior.** The window is modeless and independently taskbar-accessible, so it can be layered behind the shell instead of always covering the workspace. The shell explicitly closes it on application exit. One instance is reused and restored if minimized. **App help** opens the overview; `F1` looks up the selected tool separately so a shell-topic ID cannot shadow a plug-in guide. Preview keyboard routing keeps `Ctrl+F` focused on topic search even inside the document. Section selection persists for closed-combo arrow navigation and jumps near the top of the reading pane. An empty search explains how to recover and disables section navigation.

**Guide conventions.** Every bundled tool guide opens with a summary paragraph and has the sections When to use it, Quick start, Limits, Privacy and safety, and Troubleshooting. `HelpGuideTests.EveryBundledToolShipsACompleteGuide` enforces this, and fails on unbalanced emphasis or a malformed table. State only what the tool does: limits in a guide are copied from the constants in the code, and a guide must be updated in the same change as the behavior it describes.

**Packaging.** `BundledTool.targets` copies `help.md` from each tool's project folder into its package, so a tool project needs no build change to gain a guide.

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
