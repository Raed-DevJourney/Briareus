# Briareus

Briareus brings everyday developer tools into one Windows desktop workspace. The sidebar includes tools for APIs, images, cryptography, identifiers, and everyday development tasks.

## Built-in guide

Select **App help** for a complete guide to Briareus and every installed tool, or press **F1** to open the guide for the tool you are using. The guide is searchable, stays open beside your work, and covers each tool's steps, shortcuts, limits, privacy notes, and troubleshooting. Each tool ships its own guide as a `help.md` file in its package. [Help system design](docs/architecture.md#help-system-design)

## Agent Diagnostics

Open Microsoft DevUI inside Briareus. **Local demo** includes a mock chat and assistants for JSON responses and redacted MCP traces. Use **Connection** to configure an OpenAI-compatible model, a Microsoft Foundry model, an existing Prompt Agent, or a deployed Hosted Agent with a Responses endpoint.

Save connection profiles without API keys. Use **Test prompts** to save and reuse an input. For an existing Foundry Prompt Agent, enter two versions to register both in the same session. Chat requests go to the provider you select. The bundled sample assistants run locally. [Try Agent Diagnostics](Samples/AgentDiagnostics/README.md)

## API Client

Set the HTTP method, URL, query parameters, headers, and request body, then choose **Send**. Use GraphQL mode for a query and JSON variables. **Session** holds variables and authentication for the current session. Inspect the response body, headers, size, timing, recent requests, and optional response checks. Save an individual draft as plain JSON or open a request from a Postman v2 collection. [Try the API Client samples](Samples/ApiClient/README.md)

## Hashing & Encryption

Compute multiple digests together for text or selected files. Compare a digest with an expected value or export the results. The encryption workspace uses authenticated AES-GCM or ChaCha20-Poly1305 for text and files. Keep the original passphrase or raw key to open a Briareus encryption envelope later. Processing runs locally. [Try the cryptography samples](Samples/Cryptography/README.md)

## Image Studio

Use **Paint & Filters** for raster layers, drawing, and adjustments. Open **SVG Designer** to edit and preview supported SVG markup or insert a shape. Use **Icon Studio** to package several sizes in one Windows ICO, and **Batch Convert** to resize and convert local images. [Try the Image Studio samples](Samples/ImageStudio/README.md)

## GUID Generator

Generate up to 10,000 random version 4 or timestamp-based version 7 GUIDs. Choose a standard .NET representation, change the letter case, and copy or save the current batch as text or a JSON array. Formatting changes reuse the current identifiers. [Try the GUID samples](Samples/GuidGenerator/README.md)

## Unit Converter

Choose a measurement category and select **From** and **To** units. Type a value to update the result, **Swap units** to reverse direction, or **Copy result** to reuse the number. Separate choices identify US and imperial volumes and decimal and binary data sizes. Temperature values below absolute zero are flagged. The calculations run locally. [Try the Unit Converter samples](Samples/UnitConverter/README.md)

## Cron Schedule

In **Build schedule**, choose a preset and adjust the five Unix cron fields. Copy the generated expression or send it directly to **Explain cron**. Paste an expression there to read its schedule in English and see which field needs correction if validation fails. The tool describes schedules using Unix/Cronie syntax. [Try the cron samples](Samples/CronSchedule/README.md)

## MCP Inspector

Connect to a local stdio executable, a Streamable HTTP endpoint, or a legacy HTTP+SSE endpoint. Review the server's protocol version and capabilities, then list tools, resources, resource templates, or prompts. Select a tool to inspect its schema and run it with JSON arguments. Use **Request** to send a structured JSON-RPC request manually and **Traffic** to inspect timing, notifications, and server diagnostics. Traces can be exported as redacted JSON and reopened for offline review.

The inspector supports both the current per-request metadata protocol and the older initialization handshake. Connect with custom HTTP headers or browser OAuth. Use **Explore** to watch capability and resource changes on current servers and respond to form input when enabled. Use **Extensions** for Tasks, Skills, and static inspection of MCP App resources. [Try the MCP Inspector sample](Samples/McpInspector/README.md)

## Network Monitor

Register your devices and optional TCP services in **Network Monitor**, then start monitoring. Use the dashboard for reachability, latency, jitter, packet loss, availability, and local adapter throughput. The local resource panel includes CPU, memory, and system-drive usage.

Group devices, assign upstream parents, and pause monitoring globally or for specific devices, groups, and adapters. Use maintenance windows to suppress alerts during planned work. Review and acknowledge sustained alerts, inspect retained history, and export CSV. Passive IPv4 discovery reads the Windows neighbor cache. An optional UDP Syslog listener accepts events from registered IP addresses and the local computer. [Try the Network Monitor samples](Samples/NetworkMonitor/README.md)

## Base64 Converter

Use **Text to Base64** to encode UTF-8 text or **Base64 to Text** to decode it. Paste or type your input, then choose **Convert**. **Image to Base64** accepts a raster file or a bitmap from the Windows clipboard. **Base64 to Image** previews supported raster images from plain Base64 or a Base64 image data URL. **File to Base64** accepts any file type and encodes its original bytes.

Copy the result to the Windows clipboard or save it to disk. Large text outputs show a preview while Copy and Save use the full result. Conversion runs locally. The tool accepts up to 16 MiB of source or decoded bytes. [Try the Base64 samples](Samples/Base64Converter/README.md)

## Color Studio

Pick a color visually or enter an opaque CSS color name, HEX, RGB, HSL, HSV, OKLCH, or CMYK value. Copy HEX, RGB, HSL, and OKLCH values for code, or copy the approximate CMYK conversion. Choose a harmony and explore tints, shades, and tones of the current color.

Use **Explore palettes** to shuffle 15 original four-color palettes by theme. Pick a swatch to bring it into the editor, or copy the palette as CSS variables. Enter a second color to preview a CSS gradient and check text contrast against WCAG AA and AAA thresholds. The tool runs locally. [Try the Color Studio samples](Samples/ColorStudio/README.md)

## HTML/CSS Editor

Edit HTML, CSS, JavaScript, and TypeScript in separate tabs with syntax highlighting and line numbers. Underlines mark source problems, and the **Problems** list shows their line and column. Press **Enter** on a problem to jump to it.

**Live preview** updates HTML and CSS after a pause in typing. Use **Fit pane**, **Tablet**, or **Phone** to check responsive layouts. To run a script, enable **Run scripts**, select JavaScript or TypeScript, and choose **Run** or press **Ctrl+Enter**. TypeScript is transpiled locally. The preview reports runtime script errors in the status area and isolates source code from the host app and external page resources.

Open and save individual source files on the active tab, or export a single HTML file with the CSS and the selected script when enabled. The preview accepts HTML fragments and full documents. Use embedded image data URLs for assets in the preview. [Try the editor samples](Samples/HtmlEditor/README.md)

## JSON Schema

| Workflow | What you can do |
| --- | --- |
| JSON → Schema | Open a JSON file or type or paste JSON. The input editor formats valid JSON, locates syntax errors, and updates the read-only schema. Save the JSON and its schema separately. |
| C# → Schema | Write, paste, or open C# in the source editor. Choose a root type, save the read-only schema, and edit or save the generated sample JSON. |
| JSON Schema → C# | Type, paste, or open a JSON Schema. Inspect the read-only C# preview and save it as a `.cs` file. |

Each workflow includes contextual help. Sample inference describes the shape present in the input. Review the generated schema before treating it as an API contract.

The JSON input uses two-space indentation. Turn off **Auto-format** to keep your own layout, or press **Ctrl+Shift+F** to format on demand. If a document has a syntax problem, the editor marks the first error and shows its line and column. Press **F8** or select **Go to error** to jump there.

Select **Generate C#** beside a generated schema to open it directly in **JSON Schema to C#**. Press **Ctrl+Z** in the schema input to restore the previous draft after a transfer.

The C# workspace starts with `Model.cs`. Use **New C# file** to create another draft or **Add C# files** to open existing sources. Switch between files without losing their edits. Use **Ctrl+F** to find text and **F8** or **Shift+F8** to navigate inline errors. The status below the editors reports the current C# error or sample JSON error. **Tab** indents, and **Ctrl+Tab** moves focus out of the editor. Use **Save source** to write a draft to disk.

The [sample catalog](Samples/README.md) provides matching C#, JSON, and JSON Schema files for trying each workflow.

## YAML Editor

Type, paste, or open a UTF-8 `.yaml` or `.yml` file in **YAML source**. The editor preserves your layout and inserts two spaces when you indent with **Tab**. Validation runs as you edit. Open **Validation** to see each problem and its line and column, then jump back to the source to correct it. Use **Save** or **Save As** to keep your changes.

Validation checks YAML syntax and structure, including duplicate mapping keys and missing aliases. Application-specific configuration rules depend on the service consuming the YAML. [Try the YAML samples](Samples/YamlEditor/README.md)

## XML Schema

Open, type, or paste XML on the left. Inspect and save the read-only XSD inferred from the sample in **Generated XSD**. Use **Validate against XSD** to load or paste an XSD 1.0 schema and check the XML for contract errors with line and column details. Review the inferred schema before using it as a contract. [Try the XML samples](Samples/XmlSchema/README.md)

## JWT Viewer

Paste a compact JWT to inspect its protected header and readable claims locally. The viewer labels the signature as unverified and identifies payloads encrypted as JWE. Try the [synthetic token](Samples/JwtViewer/README.md) to see the layout. [JWT specification](https://www.rfc-editor.org/rfc/rfc7519.html) · [JWT security practices](https://www.rfc-editor.org/rfc/rfc8725.html)

## Markdown Editor

Use **Write** to format text with a toolbar. Briareus creates the Markdown as you work. Use **Source** to edit Markdown directly and **Preview** to read the rendered document, including diagrams in fenced `mermaid` blocks.

- Drag a marker on the ruler or focus it and use the arrow keys to change a document margin.
- Select **Table** to insert a table or edit the one at the caret. Set its row and column counts, overall width, and border thickness. Drag a column boundary to resize it. Clear populated cells before shrinking the table past them.
- Select **Image** to embed a local PNG, JPEG, GIF, or WebP image and set its alternative text. Images travel inside the Markdown file. The preview displays descriptions for external images.
- Use the font family, point size, and color controls to format a selection or the next text you type.

Use **New**, **Open**, **Save**, or **Save as** to work with local UTF-8 `.md` and `.markdown` files. Source remains available for advanced Markdown. Tables use GitHub Flavored Markdown pipe syntax. Briareus saves margins, table dimensions, and font styles as metadata that some other Markdown viewers ignore. Rendering runs locally. [Try a sample document](Samples/MarkdownEditor/README.md)

## Run on Windows

Install the .NET 11 SDK and Node.js 22 or later with npm, then run these commands from the repository root. The first build restores the Markdown editor's locked JavaScript dependencies. [Download .NET 11](https://dotnet.microsoft.com/download/dotnet/11.0) · [Download Node.js](https://nodejs.org/en/download)

```powershell
dotnet build Briareus.slnx
dotnet run --project .\src\Briareus.Desktop --no-build
```

For a distributable folder, publish for Windows and give users the complete output directory. A framework-dependent build requires the .NET 11 Desktop Runtime. Agent Diagnostics also requires the .NET 11 ASP.NET Core Runtime. Markdown Editor and Agent Diagnostics use the Microsoft Edge WebView2 Runtime. [.NET runtimes](https://dotnet.microsoft.com/download/dotnet/11.0) · [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/)

```powershell
dotnet publish .\src\Briareus.Desktop -c Release -r win-x64 --self-contained false -o .\artifacts\Briareus
```

## Verify changes

```powershell
dotnet test .\tests\Briareus.Tests
$env:BRIAREUS_DESKTOP_EXE = (Resolve-Path .\src\Briareus.Desktop\bin\Debug\net11.0-windows\Briareus.Desktop.exe).Path
dotnet test .\tests\Briareus.UiTests
```

The first suite checks schema validity, C# model generation, plugin loading, and local file operations. The second uses FlaUI for the desktop shell and Playwright with installed Microsoft Edge for the packaged Markdown writing and preview surfaces. Run it in an unlocked Windows desktop session after building the app.

Without `BRIAREUS_DESKTOP_EXE` the second suite skips every test and still reports success. On a build that is expected to cover the UI, also set `BRIAREUS_REQUIRE_UI_TESTS` to `1` so that a missing executable fails the run instead:

```powershell
$env:BRIAREUS_REQUIRE_UI_TESTS = "1"
```

See [Architecture and plugin packaging](docs/architecture.md) for project responsibilities, the trust model, and instructions for adding or updating a tool.
