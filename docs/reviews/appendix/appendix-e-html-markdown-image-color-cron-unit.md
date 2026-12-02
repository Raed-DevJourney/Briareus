> **Status of this document.** This is a delegated, read-only sub-review. Its author read the code but did not build, test or run the application.
> Treat every finding here as **reported, not independently verified**, unless it is listed below or in the main report (`../briareus-review.md`).
> Where this document and the main report disagree, the main report reflects what was actually run.
>
> **Checked against the code or by running, after this was written:**
> - **M-B1 and H-B1 were reproduced:** both npm targets ran on two consecutive no-change builds.
> - **M-B2 is wider than stated.** The doubled `native\native` loader path is present in three plugins (Agent Diagnostics, Markdown, MCP Inspector), not one.
> - **Q-I7 rests on a wrong premise.** Disabling the selected tab does not disable its content, so focus is not dropped; the real defect is that the intended lock does nothing. See `../image-studio-review.md`, IS-04.
> - **The statement that Image Studio's SVG logic is correct is incomplete.** Three silent misrenders were reproduced. See `../image-studio-review.md`, IS-02.
> - **X-B2's crash scenario is unverified.** No one has shown which image input produces an unlisted exception type.
> - **X-B1 and R-B1** were confirmed by reading. **U-B1 was reproduced.**
> - The security conclusions for the HTML and Markdown previews were not independently audited. The existing UI tests that exercise preview isolation passed.
> - Nothing else in this document was independently checked.

# Briareus code review: HtmlEditor, Markdown, ImageStudio, ColorStudio, CronSchedule, UnitConverter

**Method.** Read-only. I read every in-scope `.cs`, `.xaml`, `.csproj`, `tool.json`, the Markdown `WebClient\src`, `index.html`, `test`, `package.json`, `build.mjs`, and all listed tests. I did not build, test, run the app, or change any file.

Verification beyond reading:
- **Build output and timestamps:** inspected existing `bin` listings and file times for the two build findings.
- **Reference sources:** fetched Cronie `entry.c` and AvalonEdit `TextEditor.cs` to check behaviour claims.
- **Advisories:** ran a GitHub Advisory lookup on 11 direct dependencies; it returned zero advisories.

Items not confirmed at runtime are marked **(unverified at runtime)**.

---

## Summary

- **Security is strong.** I found no Critical or High security defect. The HTML preview isolation, Markdown sanitisation, SVG hardening and esbuild invocation are all sound.
- **Domain logic is correct.** Colour maths, WCAG contrast, cron semantics (matches Cronie master, including `fri-sun` and the leading-`*` day rule) and all unit factors check out.
- **The main weaknesses are architectural.** The most serious problems are these:

| # | Severity | Finding |
|---|---|---|
| 1 | Medium | Both npm build targets are never up to date. The Markdown bundle is deleted and rebuilt on every `dotnet build`; the HtmlEditor compiler copy re-runs every build. Confirmed by timestamps. |
| 2 | Medium | Close and unsaved-work handling is decentralised. This causes an order-dependent double "discard?" prompt, and Image Studio has no unsaved-work protection at all. |
| 3 | Medium | No MVVM anywhere: zero `ICommand`, `INotifyPropertyChanged` or `DataContext` in the six tools. About 3,150 lines of logic sit in code-behind and are covered only by UI automation that is skipped by default. |
| 4 | Medium | `async void` handlers use allow-list exception filters and the app has no `DispatcherUnhandledException` handler. An unexpected exception type (for example a WIC `OverflowException` from a corrupt image) ends the process. |
| 5 | Medium | Image Studio quality and data loss: unfiltered bilinear downscaling for icons, EXIF orientation ignored, a 4096 px cap on batch input, and Export choosing the format by filter index rather than extension. |
| 6 | Medium | Duplication: WebView2 hosting and hardening is implemented twice and has drifted; the atomic-write helper exists three times in scope (13 times solution-wide). |

XML `///` coverage is effectively 100% of types, methods, properties and events, but it is summary-only: 51 `<param>`, 1 `<returns>` and 0 `<exception>` tags across about 460 methods.

---

## Metrics

### C# files

Doc columns are documented/total. "Large" lists methods over 40 lines.

| File | Lines | Types | Methods | Props | Events | Enum members | Large methods |
|---|---|---|---|---|---|---|---|
| **HtmlEditor** `HtmlEditorView.xaml.cs` | 1020 | 3/3 | 54/54 | 14/14 | – | – | `RenderPreviewAsync` 528–590 (63), `OnWorkspaceLoaded` 86–135 (50), `OnExportClicked` 774–816 (43), `SaveSourceAsync` 731–771 (41) |
| `HtmlEditorDocument.cs` | 375 | 1/1 | 12/12 | – | – | – | – |
| `HtmlSourceEditor.cs` | 319 | 5/5 | 19/19 | 4/4 | – | – | – |
| `HtmlPreviewSession.cs` | 318 | 1/1 | 16/16 | – | 3/3 | – | – |
| `HtmlScriptCompiler.cs` | 247 | 2/2 | 7/7 | – | – | – | `TransformAsync` 81–141 (61), `CompileAsync` 20–78 (59) |
| `HtmlMarkupDiagnostics.cs` | 150 | 1/1 | 5/5 | – | – | – | – |
| `HtmlScriptPreview.cs` | 87 | 1/1 | 4/4 | – | – | – | `InsertScript` 43–86 (44, mostly embedded JS) |
| `HtmlDiagnostic.cs` / `HtmlEditorTool.cs` | 31 / 20 | 3/3, 1/1 | 0, 1/1 | 0, 3/3 | – | 4/4 | – |
| **Markdown** `MarkdownEditorView.xaml.cs` | 459 | 1/1 | 25/25 | 1/1 | – | – | `OnImageSelectionRequested` 120–162 (43), `OnWorkspaceLoaded` 39–79 (41) |
| `MarkdownWebBridge.cs` | 350 | 2/2 | 21/21 | 1/1 | 4/4 | – | `OnWebMessageReceived` 232–274 (43) |
| `MarkdownImages.cs` / `MarkdownFiles.cs` / `MarkdownEditorTool.cs` | 146 / 97 / 20 | 1/1, 2/2, 1/1 | 5/5, 4/4, 1/1 | 0, 0, 3/3 | – | – | – |
| **ImageStudio** `StudioSvg.cs` | 584 | 3/3 | 32/32 | – | – | – | `ReadGradients` 209–264 (56), `DrawElement` 293–338 (46), `ReadTransform` 413–457 (45) |
| `ImageStudioView.xaml.cs` | 469 | 2/2 | 35/35 | 2/2 | – | – | – |
| `ImageStudioView.Operations.cs` | 442 | 4/4 | 27/27 | – | – | – | `OnConvertBatch` 295–360 (66) |
| `RasterStudioDocument.cs` | 346 | 4/4 | 19/19 | 9/9 | – | 5/5 | `ApplyFilter` 145–187 (43) |
| `ImageStudioImaging.cs` / `ImageStudioTool.cs` | 297 / 20 | 4/4, 1/1 | 13/13, 1/1 | 0, 3/3 | – | 7/7 | – |
| **ColorStudio** `ColorStudioView.xaml.cs` | 471 | 3/3 | 35/35 | 4/4 | – | – | `SetActiveColor` 133–181 (49) |
| `ColorPicker.cs` | 393 | 3/3 | 26/26 | 3/3 | 2/2 | **0/3** (`PickerChannel`) | – |
| `ColorInput.cs` | 256 | 1/1 | 13/13 | – | – | – | `TryParse` 12–73 (62) |
| `SrgbColor.cs` | 201 | 1/1 | 21/21 | – | – | – | – |
| `ColorPickerDrawing.cs` | 170 | 3/3 | 10/10 | – | – | **0/3** (`PickerRegion`) | – |
| `ColorAnalysis.cs` / `ColorPalettes.cs` / `ColorStudioTool.cs` | 113 / 94 / 20 | 3/3, 3/3, 1/1 | 7/7, 4/4, 1/1 | 0, 4/4, 3/3 | – | 9/9, 6/6 | – |
| **CronSchedule** `CronScheduleParser.cs` | 202 | 2/2 | 9/9 | – | – | – | – |
| `CronField.cs` | 154 | 2/2 | 7/7 | – | – | – | `AddPart` 56–114 (59) |
| `CronScheduleView.xaml.cs` / `CronScheduleTool.cs` | 149 / 20 | 2/2, 1/1 | 9/9, 1/1 | 0, 3/3 | – | – | – |
| **UnitConverter** `UnitConversion.cs` | 181 | 4/4 | 4/4 | 11/11 | – | 10/10 | `TryConvert` 110–155 (46) |
| `UnitConverterView.xaml.cs` | 141 | 1/1 | 9/9 | – | – | – | – |
| `UnitCatalog.cs` / `UnitConverterTool.cs` | 129 / 20 | 1/1, 1/1 | 2/2, 1/1 | 0, 3/3 | – | – | `CreateCategories` 17–123 (107, data table) |

**Coverage totals** (types, methods, properties, events):

| Tool | Documented |
|---|---|
| HtmlEditor | 160/160 |
| Markdown | 72/72 |
| ImageStudio | 159/159 |
| ColorStudio | 151/151 (enum members 15/21) |
| CronSchedule | 36/36 |
| UnitConverter | 37/37 |

Private fields are mostly undocumented, which the rule does not require.

**Doc tag depth:**

| Tool | `<summary>` | `<param>` | `<returns>` | `<exception>` |
|---|---|---|---|---|
| HtmlEditor | 156 | 12 | 0 | 0 |
| Markdown | 69 | 5 | 0 | 0 |
| ImageStudio | 165 | 7 | 0 | 0 |
| ColorStudio | 147 | 8 | 0 | 0 |
| CronSchedule | 34 | 14 | 0 | 0 |
| UnitConverter | 43 | 5 | 1 | 0 |

### Markdown web client

| File | Lines | Functions with JSDoc | Large functions |
|---|---|---|---|
| `src\app.js` | 249 | 14/14 | `startWorkspace` 14–234 (221) |
| `src\write-editor.js` | 298 | 17/18 (`dispatchTransaction`) | `createWriteEditor` 16–207 (192) |
| `src\tables.js` | 337 | 21/23 (`setDOMAttr`, `getAttrs`) | `attachTableControls` 195–283 (89) |
| `src\preview.js` | 275 | 9/9 | – |
| `src\images.js` | 263 | 14/14 | `attachImageControls` 139–263 (125) |
| `src\ruler.js` | 207 | 16/16 | `mountWriteRuler` 31–197 (167) |
| `src\fonts.js` | 203 | 11/12 (`toDOM`) | `createFontControls` 79–131 (53) |
| `src\rich-markdown.js` / `markdown-format.js` / `build.mjs` | 133 / 101 / 55 | 7/7, 4/4, 2/2 | – |
| CSS | `styles.css` 332, `ruler.css` 88, `tables.css` 84, `images.css` 46, `fonts.css` 27 | | |
| `index.html` | 115 | | |

JSDoc is one-line summaries only (115/119 functions); there are no `@param` or `@returns` annotations.

### XAML and web UI

"Named" is explicit `AutomationProperties.Name`, plus implicit names from `Content`/`Header`/`LabeledBy`.

| View | Lines | Interactive controls | ToolTip | Named | AutomationId | Access keys | Help |
|---|---|---|---|---|---|---|---|
| `HtmlEditorView.xaml` | 275 | 22 | 21 | 15 + 7 | 19 | 5 | Yes (Expander) |
| `MarkdownEditorView.xaml` (+ WebView2 created in code) | 116 | 5 (+1) | 5 (+1) | 5 (+1) | 5 (+1) | 4 | Yes |
| Markdown `index.html` (static) | 115 | 23 | 23 `title` | 23 | n/a | `aria-keyshortcuts` on 3 | None inside the web surface |
| `ImageStudioView.xaml` | 268 | 53 | 52 | 33 + 20 | **14** | **0** | Yes |
| `ColorStudioView.xaml` | 369 | 33 | 32 | 28 + 5 | 30 | **0** | Yes |
| `CronScheduleView.xaml` | 202 | 15 | 14 | 15 | 14 | 11 | Yes |
| `UnitConverterView.xaml` | 131 | 8 | 8 | 8 | 8 | 7 | Yes |

- The only control without a ToolTip in each view is the `TabControl` container.
- `ComboBoxItem` tooltips: HtmlEditor 5/5, ImageStudio 0/25.
- Markdown controls created in JS (font selects, colour input, reset, Image, image dialog, table dialog, ruler markers, editor) all carry `title` and a label; the Table button gets its title only after the first toolbar update (`tables.js:272–276`).
- Readability: `ImageStudioView.xaml` has 80 lines over 140 characters and 20 lines with three or more elements jammed on one line; `ColorStudioView.xaml` has 60 lines over 140 characters.

### Tests

| File | Test methods |
|---|---|
| `HtmlEditorDocumentTests` | 9 |
| `HtmlMarkupDiagnosticsTests` | 7 |
| `HtmlScriptCompilerTests` | 7 (real esbuild process) |
| `HtmlSourceHighlightingTests` | 1 |
| `MarkdownFilesTests` / `MarkdownImagesTests` | 3 / 2 |
| `ImageStudioTests` | 8 |
| `ColorStudioTests` | 9 |
| `CronScheduleTests` | 12 |
| `UnitConversionTests` | 6 |
| UI: `HtmlEditorWorkflowTests` | 3 |
| UI: `MarkdownWebTests` / `MarkdownTableWebTests` / `MarkdownDesktopTests` | 3 / 1 / 1 |
| UI: `ColorStudioWorkflowTests` / `ConversionScheduleWorkflowTests` | 2 / 2 |
| UI: Image Studio | 1 smoke test, in `ToolSuiteWorkflowTests` |
| JS: `images.test.js` / `rich-markdown.test.js` | 4 / 5 plus 7 parametrised |

---

## Confirmed Bugs

### Cross-tool

**X-B1 · Medium · double "discard changes?" prompt on close (SOLID, tight coupling, UX consistency)**
- **Where:** `src\Briareus.Tools.HtmlEditor\HtmlEditorView.xaml.cs:148–165`; `src\Briareus.Tools.Markdown\MarkdownEditorView.xaml.cs:385–398, 422–427`; `src\Briareus.Desktop\MainWindow.xaml.cs:60–89`.
- **Evidence:** Both views subscribe to `Window.Closing`. Markdown always cancels the first close when its editor is ready (`args.Cancel = true; … Dispatcher.InvokeAsync(ConfirmApplicationCloseAsync)`) and later calls `owner.Close()` again. HtmlEditor has no memory of an approved discard.
- **Reproduce:** Open HTML/CSS Editor first, then Markdown Editor. Edit HTML. Close the window. The HTML prompt appears; answer Yes. Markdown cancels and re-closes, and the HTML prompt appears a second time.
- **Fix:** Add a host-driven contract in `Briareus.Contracts` (for example `Task<bool> CanCloseAsync()` beside `IWorkspaceShutdown`) and have `MainWindow` ask each view once. Remove the `Window.Closing` hooks from the tools.

**X-B2 · Medium · unexpected exception types crash the process (exception handling, async void)**
- **Where:** `ImageStudioView.xaml.cs:76, 94, 303, 399–425, 450–452`; `ImageStudioView.Operations.cs:295, 404`; `HtmlEditorView.xaml.cs:774, 835–856`; `MarkdownEditorView.xaml.cs:94, 117, 120, 217–249`. `src\Briareus.Desktop\App.xaml.cs` has no `DispatcherUnhandledException` handler.
- **Evidence:** The filters are allow-lists, for example `IsWorkspaceError` is `ArgumentException or IOException or … DecoderFallbackException`. Anything else escapes an `async void` handler.
- **Scenario:** WPF maps `WINCODEC_ERR_VALUEOVERFLOW` to `OverflowException`. A crafted image opened in Paint or Batch terminates Briareus, losing unsaved work in every other tool.
- **Fix:** Catch `Exception` except fatal types at each `async void` boundary and report it; add a global dispatcher handler that logs and shows an error.

### HtmlEditor

**H-B1 · Medium · `PrepareHtmlCompiler` is never up to date (incremental build inputs/outputs)**
- **Where:** `src\Briareus.Tools.HtmlEditor\Briareus.Tools.HtmlEditor.csproj:30–35`; `WebCompiler\prepare-compiler.mjs:10–11`.
- **Evidence:** `copyFile` preserves the source mtime. Current timestamps: `dist\esbuild.exe` 00:01:50.394 and `dist\ESBUILD-LICENSE.md` 00:01:47.998 are both older than the input `node_modules\.package-lock.json` at 00:01:50.655.
- **Impact:** `npm.cmd run prepare:compiler` runs on every build, needs Node every time, and rewrites a binary that tests may be executing.
- **Fix:** Use the MSBuild `<Copy>` task, or `<Touch>` a stamp file in `obj\` and use it as `Outputs`.

**H-B2 · Low · UTF-8 BOM is silently dropped on save (data fidelity)**
- **Where:** `HtmlEditorDocument.cs:172–175` strips it; `:101, 202` always writes without one. `HtmlEditorDocumentTests.cs:161` asserts the BOM-less bytes.
- **Impact:** Opening and saving a BOM file changes its bytes, unlike Markdown (`MarkdownFiles.cs:30, 54`).
- **Fix:** Carry a `HasBom` flag in `SourceBuffer`.

**H-B3 · Low · valid sloppy-mode classic scripts are rejected (domain correctness) (unverified at runtime)**
- **Where:** `HtmlScriptCompiler.cs:63–64` wraps the source as `"{\n" + source + "\n}\nexport {};"`.
- **Why:** `export {}` makes the check input an ES module, so strict mode applies. Scripts using `with (Math) {…}`, legacy octal `010`, or `delete x` would fail the check and Run/Export would be blocked, although they are legal in the classic script that actually runs. This follows from ECMAScript module semantics; I did not execute esbuild.
- **Fix:** Detect `import`/`export` from esbuild's own module-syntax diagnostics instead of forcing module mode, or document that strict mode is required.

**H-B4 · Low · runtime error lines for TypeScript refer to transpiled JavaScript**
- **Where:** `HtmlScriptPreview.cs:62–66`; `HtmlPreviewSession.cs:263–265`. No source map is used.
- **Fix:** Label the location "in generated JavaScript", or emit an inline source map and map back.

**H-B5 · Low · preview initialisation failure is cached for the lifetime of the view**
- **Where:** `HtmlPreviewSession.cs:44` (`initialization ??= …`); `HtmlEditorView.xaml.cs:96–100`.
- **Impact:** After installing the WebView2 Runtime the user must restart Briareus; the message does not say so.
- **Fix:** Reset the session on failure and offer Retry.

### Markdown

**M-B1 · Medium · the web bundle is rebuilt on every build, after deleting `dist` (build fragility)**
- **Where:** `src\Briareus.Tools.Markdown\Briareus.Tools.Markdown.csproj:29–34` (`Outputs="…/dist/index.html"`); `WebClient\build.mjs:8, 25, 29–40`.
- **Evidence:** `dist\index.html` keeps the source file's mtime (2026-12-01 16:59:20) while six inputs are newer (for example `src\fonts.js` 17:12:37). `dist\editor.js` was rewritten at 2026-12-02 11:21:49, during the concurrent build, with no source change.
- **Impact:** Every `dotnet build` runs `rm -r dist` and a full Mermaid bundle. Two concurrent builds of this project race on the same folder, which matches the corruption you warned about. Node is required for every build.
- **Fix:** Use a stamp file under `obj\` as the output. Build into a temporary directory and rename it atomically.

**M-B2 · Low · native loader is packaged twice, once at a wrong path**
- **Where:** `Briareus.Tools.Markdown.csproj:59–62` (`TargetPath="runtimes/%(RecursiveDir)native/…"`).
- **Evidence:** The Desktop output contains `Plugins\markdown-editor\runtimes\win-x64\native\native\WebView2Loader.dll` (also arm64 and x86) beside the correct copies. The HtmlEditor plugin gets the loader correctly with no such include.
- **Fix:** Delete `_MarkdownNativeLoader` and the `WebView2Loader.dll` items.

**M-B3 · Low · Shift+Enter is swallowed inside table cells**
- **Where:** `WebClient\src\tables.js:185–190` returns true for `"Shift-Enter"` inside a table and precedes the editor keymap at `write-editor.js:45–58`.
- **Impact:** Hard breaks in cells are parsed (`markdown-format.js:40–43`) and serialised (`tables.js:127`), but cannot be typed in Write.
- **Fix:** Bind `Shift-Enter` to `insertBreak` in tables, or document that cell breaks need Source.

**M-B4 · Low · mixed line endings are normalised to LF on the first Source edit**
- **Where:** `app.js:103–104, 143–144, 213`.
- **Fix:** Tell the user in the status line, or preserve endings per line.

**M-B5 · Low · close is refused silently while a file operation runs**
- **Where:** `MarkdownEditorView.xaml.cs:392–397`. HtmlEditor shows a message at `:155–158`.
- **Fix:** Set a status message.

### ImageStudio

**I-B1 · Medium · exported file content can mismatch its extension**
- **Where:** `ImageStudioView.xaml.cs:101–107` — `var format = (StudioImageFormat)(picker.FilterIndex - 1);`.
- **Reproduce:** Leave the filter on "PNG image" and type `photo.jpg`. A PNG stream is written into `photo.jpg`.
- **Fix:** Derive the format from `Path.GetExtension`, falling back to the filter.

**I-B2 · Medium · unsaved work is lost without warning (data loss)**
- **Where:** `ImageStudioView.Operations.cs:24–33`; `ImageStudioView.xaml.cs:47, 395–396`.
- **Evidence:** `OnOpenSvg` assigns `SvgCode.Text` with no confirmation and no dirty tracking. `rasterDirty` is checked only for New canvas and Open image. `RequiresShutdown` reports only running work.
- **Impact:** Closing Briareus discards an unexported painting or SVG with no prompt, unlike HtmlEditor and Markdown.
- **Fix:** Track SVG dirtiness and take part in the close contract proposed in X-B1.

**I-B3 · Medium · EXIF orientation is ignored and then discarded**
- **Where:** `ImageStudioImaging.cs:64–96`. The first frame is read and no metadata is consulted or written.
- **Impact:** A portrait phone JPEG with Orientation=6 loads sideways and batch output is permanently sideways.
- **Fix:** Read `/app1/ifd/{ushort=274}` and apply the rotation or flip.

**I-B4 · Low-Medium · SVG natural size ignores `width`/`height` when `viewBox` exists**
- **Where:** `StudioSvg.cs:185–206`.
- **Reproduce:** `<svg width="512" height="512" viewBox="0 0 24 24">` exports a 24×24 PNG (`Operations.cs:88`).
- **Fix:** Use `width`/`height` for the natural size and the viewBox for the transform.

**I-B5 · Low · an invalid or unsupported SVG draft cannot be saved**
- **Where:** `Operations.cs:36–46`. `RefreshSvg()` throws before the dialog opens.
- **Fix:** Save anyway with a warning status.

**I-B6 · Low · DOCTYPE SVGs fail with a developer-oriented message**
- **Where:** `StudioSvg.cs:62–67` (`DtdProcessing.Prohibit`); `ImageStudioView.xaml.cs:450–452` surfaces `XmlException.Message`.
- **Impact:** Many real exported SVGs carry a DOCTYPE. The user sees "For security reasons DTD is prohibited… set the DtdProcessing property…".
- **Fix:** Use `DtdProcessing.Ignore` with `XmlResolver = null`, or map the error to a plain message.

### ColorStudio

**C-B1 · Low · repeated or overridden status is not announced**
- **Where:** `ColorStudioView.xaml.cs:406–422`.
- **Evidence:** A second "Copied to the clipboard." is not re-announced (`if (StatusText.Text != message)`). When the other input is invalid, the copy confirmation is replaced by the validation message.
- **Fix:** Always raise `LiveRegionChanged` for user-initiated actions and keep validation text separate.

### CronSchedule

**R-B1 · Low · duplicate access key Alt+H**
- **Where:** `CronScheduleView.xaml:104` (`_Hour`) and `:118` (`Mont_h`).
- **Fix:** Use `M_onth`.

### UnitConverter

**U-B1 · Low · small results switch to scientific notation**
- **Where:** `UnitConverterView.xaml.cs:110` (`ToString("G29", culture)`).
- **Evidence:** Verified: `0.0000254m.ToString("G29")` gives `2.54E-05`, so 1 in → km shows `2.54E-05`.
- **Fix:** Format with a fixed pattern such as `0.############################`.

**U-B2 · Low · overflow input gives a misleading error**
- **Where:** `UnitConverterView.xaml.cs:90–96`.
- **Evidence:** `1e40` fails `decimal.TryParse` and reports "Enter a supported number using '.' as the decimal separator".
- **Fix:** Detect a syntactically valid but out-of-range number and report the range.

---

## Security

### HtmlEditor

No exploitable hole found. Verified controls:

- **CSP:** `default-src 'none'; script-src 'none'; style-src 'unsafe-inline' data:; img-src data:; object-src 'none'; base-uri 'none'; form-action 'none'`, plus `frame-src 'none'` (inner) and `about:` (outer) (`HtmlEditorDocument.cs:97–99`). With scripts on, it becomes `script-src 'nonce-…'` plus `webrtc 'block'` (`HtmlScriptPreview.cs:18–20`).
- **Sandbox:** `sandbox=""`, or `allow-scripts` only, so the origin is opaque and there is no `allow-same-origin`, forms, popups or top navigation (`HtmlEditorDocument.cs:114, 130`).
- **Nonce:** 18 bytes from `RandomNumberGenerator`, fresh per render (`HtmlScriptPreview.cs:13–15`).
- **Message relay:** checks `event.source === frame.contentWindow`, `event.origin === 'null'`, kind and type; caps at 12 messages of 500 characters (`:27–37`). The host re-validates `args.Source`, size ≤ 4096, `MaxDepth = 3` and schema (`HtmlPreviewSession.cs:240–270`).
- **Browser lockdown:** host objects, DevTools, context menus, dialogs, accelerators and autofill are off; navigation is allow-listed to the exact shell URL; frame navigation only to `about:srcdoc`/`about:blank`; new windows, external schemes, permissions and downloads are denied; everything else gets 403; the profile is in-private (`HtmlPreviewSession.cs:134–146, 154–181, 185–236, 277–302`).
- **Export escaping:** CSS containing `</style` becomes a base64 `data:` stylesheet (`HtmlEditorDocument.cs:340–347`, tested). The script is never inlined raw (`HtmlScriptPreview.cs:46, 72, 82`), so `</script>` cannot break out.
- **esbuild:** fixed `ArgumentList` with no shell, source on stdin only, 250,000-character cap, one 8-second deadline across both passes, `Kill()` in `finally`, `--log-limit=40`, and a strict stderr regex (`HtmlScriptCompiler.cs:33, 48–49, 85–119, 131–140, 160–174, 238`).

Findings:

- **S-H1 · Low:** The shell CSP is delivered only by `<meta>` (`HtmlEditorDocument.cs:120`), though the host builds the response headers itself (`HtmlPreviewSession.cs:285–286`). Add `Content-Security-Policy` to that header string.
- **S-H2 · Low:** `esbuild.exe` is run from the plugin folder with no hash check and inherits the full environment (`HtmlScriptCompiler.cs:15–17, 85–97`). This is the same trust level as the plugin DLL. Optionally verify a SHA-256 recorded at build time.
- **S-H3 · Info (unverified at runtime):** With Run scripts on, a script could add `<link rel="preconnect">` or `dns-prefetch` elements dynamically. Static hints are stripped (`HtmlEditorDocument.cs:303–313`) but CSP does not govern preconnect. Document this as residual risk or remove such links with a `MutationObserver` in the bootstrap.
- **S-H4 · Info:** The child process is not placed in a job object, so killing Briareus mid-transform could orphan it for up to its own run time.

### Markdown

Verified controls:

- **Page CSP:** `default-src 'none'; script-src 'self'; … connect-src 'none'; frame-src 'none'; worker-src 'none'; base-uri 'none'; form-action 'none'` (`index.html:6`).
- **Raw HTML:** rendered as escaped text (`markdown-format.js:21–23`).
- **DOMPurify:** `USE_PROFILES:{html:true}`, with `img, video, audio, source, link, style, form` and `style, src, srcset, href, target, ping` forbidden (`preview.js:92–97`).
- **Links:** inert `<span>`s in both Write and Preview (`write-editor.js:294–298`, `preview.js:37–41`). New links are limited to http(s), `mailto:` and `#` (`write-editor.js:287–291`).
- **Mermaid:** `securityLevel:'strict'`, `htmlLabels:false`, `maxTextSize`, `maxEdges`; directives and front matter rejected (`preview.js:151, 209–216`). Output is re-sanitised with `foreignObject`, `image`, `a` and animation elements forbidden, then shown as an `<img>` from a blob (`:236–270`).
- **Images:** bounded and header-validated in C# (`MarkdownImages.cs:21–38`) and again in JS (`images.js:9–29`); SVG and external URLs are rejected and shown as text placeholders.
- **Bridge:** exact source URL check, length cap, `MaxDepth = 8`, typed and bounded fields, command allow-list (`MarkdownWebBridge.cs:234–243, 249, 286–287, 294–295`). Host-to-page messages use `PostWebMessageAsJson` with no script interpolation (`:312–316`).
- **Host mapping:** virtual host mapped with `Deny`; all other requests get 403 (`:162, 206–214`).

Findings:

- **S-M1 · Low (duplication and drift):** `MarkdownWebBridge.cs:71–75, 148–174, 198–199` lacks hardening that HtmlEditor has: `AllowSingleSignOnUsingOSPrimaryAccount = false`, `AreBrowserExtensionsEnabled = false`, a `ProfileName`, `IsBuiltInErrorPageEnabled = false`, a `LaunchingExternalUriScheme` handler, and `SavesInProfile = false; Handled = true` on permission denial. Share one hardened host helper.
- **S-M2 · Info (unverified at runtime):** `OnWebResourceRequested` returns 403 for any non-`https://markdown.briareus.invalid` URI, including `data:` and `blob:` (`:208–213`). HtmlEditor explicitly allows `data:` images (`HtmlPreviewSession.cs:293`). If WebView2 ever raises the event for those schemes, embedded images and diagrams would break. Allow `data:image/` and `blob:` for the Image context.
- **S-M3 · Info:** `innerHTML` is used only with static literals (`fonts.js:108`, `images.js:143, 155`, `tables.js:199, 208`). The CSP does not enforce Trusted Types; adding `require-trusted-types-for 'script'` would stop regressions.
- **S-M4 · Info:** The image header parser exists in both C# and JS, and only the JS tests cover JPEG.

### ImageStudio

Verified controls:

- **SVG parsing:** `DtdProcessing.Prohibit`, `XmlResolver = null`, `MaxCharactersInDocument`, at most 1,500 nodes and 24 levels (`StudioSvg.cs:22–24, 62–73, 270`).
- **Active content:** rejects `script`, `foreignObject`, `image`, `use`, `style`, any `href`, `on*`, `xml:base`, non-local `url()` and processing instructions (`:155–182`).
- **Rendering:** native WPF geometry only, so nothing is fetched or executed. Regexes are `NonBacktracking` (`:567–580`).
- **Decoding:** 64 MiB, 4096 px and 16.7 megapixel limits are checked before pixel decode (`ImageStudioImaging.cs:50–61, 67, 90`).
- **ICO writer:** correct `ICONDIR` and `ICONDIRENTRY` layout — 0 for 256, planes 1, 32 bpp, offsets start at `6 + 16n` (`:195–216`, tested).
- **Batch output:** names come from `Path.GetFileNameWithoutExtension` and never overwrite (`Operations.cs:398–399, 416–431`).

Finding:

- **S-I1 · Low:** `File.Delete(temporary)` in `finally` is unguarded (`ImageStudioImaging.cs:241–247`), so a cleanup failure masks the original error. Guard it as the other two tools do.

### ColorStudio, CronSchedule, UnitConverter

There is no file, network or process surface. All inputs are length-bounded (`ColorInput.cs:9`, `CronScheduleParser.cs:16, 19`, `UnitConverterView.xaml:85`). Clipboard writes catch `ExternalException`. Nothing to report.

---

## Architecture & Design

### Cross-cutting

- **A-X1 · Medium · no MVVM (untestability, tight coupling).** There are zero occurrences of `ICommand`, `INotifyPropertyChanged`, `DataContext` or command bindings in the six tools. State lives in code-behind fields guarded by flags: `workspaceReady`/`applyingSource`/`fileBusy`/`closed` (`HtmlEditorView.xaml.cs:44–49`), `synchronizing`/`viewReady` (`ColorStudioView.xaml.cs:24–25`), `filterBusy`/`synchronizingLayer`/`refreshPaint` (`ImageStudioView.xaml.cs:26–28`), `updatingInputs` (`UnitConverterView.xaml.cs:15`), `applyingPreset` (`CronScheduleView.xaml.cs:25`). Extract view models and bind.
- **A-X2 · Medium · lifecycle is not expressed in the contract.** `IDeveloperTool` (`src\Briareus.Contracts\IDeveloperTool.cs`) has no dispose, activation or can-close notion. ImageStudio uses `IWorkspaceShutdown`; HtmlEditor and Markdown reach up with `Window.GetWindow(this)` and hook `Closing`/`Closed` (`HtmlEditorView.xaml.cs:88–93`, `MarkdownEditorView.xaml.cs:41–48`). This is the root cause of X-B1 and I-B2. The design decision is not documented in `docs\architecture.md`.
- **A-X3 · Medium · duplication.**
  - WebView2 hosting: about 120 parallel lines in `HtmlPreviewSession.cs:122–236, 277–318` and `MarkdownWebBridge.cs:54–81, 148–214`, with the drift listed in S-M1.
  - Atomic temp-then-move write: `HtmlEditorDocument.cs:190–220`, `MarkdownFiles.cs:37–69`, `ImageStudioImaging.cs:220–248`. A grep finds 13 copies in `src`.
  - `SetStatus` plus live-region raising: once per view, six times.
  - The help-icon geometry is pasted into five XAML files; Open, Save and Copy glyphs are also repeated.
  - Two CSS colour parsers with different capabilities: `StudioSvg.ReadColor` (`StudioSvg.cs:113–140`, no `grey`, no `rgb()`) and `ColorInput.TryParse`.
  - Fix: a small shared assembly loaded from the host context, or source-linked files.
- **A-X4 · Low · no logging.** Failures surface only as status text or `Debug.WriteLine` in the shell. For example `HtmlScriptCompiler.cs:74–77` reduces every start failure to "could not run".

### HtmlEditor

- **A-H1 · Medium · God class.** `HtmlEditorView.xaml.cs` is 1,020 lines with 54 methods. It owns the shell lifecycle (86–188), shortcuts (191–213), diagnostics scheduling (258–417), preview orchestration (420–636), viewport scaling (651–696), file commands (699–871), starter content, status, and two nested models (976–1019). Split into `SourceWorkspace`, `DiagnosticsScheduler`, `PreviewCoordinator` and a view model. `SourceBuffer` can move out unchanged.
- **A-H2 · Low · mixed responsibilities in `HtmlEditorDocument`.** It holds starter content (19–92), preview and export composition, and file I/O (149–220). Split out `HtmlSourceFiles`.
- **A-H3 · Low · Law of Demeter.** `source.Editor.Document.UndoStack.MarkAsOriginalFile()` (767, 908, 1015) and `source.Editor.TextArea.Caret.PositionChanged` (69). Wrap these in `SourceBuffer`.
- **A-H4 · Low · view text used as state.** `Status.Text == RenderingPreview` decides whether to announce (613). Keep an explicit phase enum.
- **A-H5 · Low · ownership inversion.** `HtmlPreviewSession` disposes a control it was handed (`:11, 113`).
- **A-H6 · Low · design.** The exported script is an opaque base64 `data:` URL (`HtmlScriptPreview.cs:82`). It is unreadable and is blocked by any `script-src 'self'` policy. Inline it with `</script` and `<!--` escaped.
- **A-H7 · Low · design.** A live re-render silently drops the running script (`HtmlEditorView.xaml.cs:541`) and the status then reads "Preview updated."

### Markdown

- **A-M1 · Medium · performance.** Every document-changing transaction serialises the whole document (`write-editor.js:73–81, 93–96`). Every 110 ms pause posts the whole Markdown to the host (`app.js:153, 162`), which parses and copies it on the UI thread (`MarkdownWebBridge.cs:239–247, 295`). With a 900 KB embedded image that is megabytes per pause. Send only a dirty flag and pull the text through the existing snapshot request.
- **A-M2 · Low · stringly-typed commands.** `"new"`, `"open"`, `"save"`, `"saveAs"` are passed as strings and matched with an awaited case guard (`MarkdownEditorView.xaml.cs:82–91, 187–213`; line 199 reads `case "new" when await ConfirmReplaceAsync():`). Use an enum.
- **A-M3 · Low · no recovery after a renderer crash.** The editor stays disabled until restart (`MarkdownWebBridge.cs:217–229`, `MarkdownEditorView.xaml.cs:175–184`). Offer a reload that re-sends `currentText`.
- **A-M4 · Low · very large closures.** Module state and UI wiring are mixed inside 221-, 192-, 167- and 125-line functions.

### ImageStudio

- **A-I1 · Medium · Swiss-knife view.** One `UserControl` (911 lines across two partials) hosts four unrelated workspaces. `ConvertImages` and `FindAvailableOutput` are private statics inside the view (`Operations.cs:377–431`), so they cannot be unit-tested. Extract `BatchConverter`, `IconPackager` and per-tab controls.
- **A-I2 · Medium · quality.** Downscaling point-samples four neighbours whatever the ratio (`ImageStudioImaging.cs:108–139, 262–280`). A 1024 → 16 px icon aliases badly. SVG is rasterised once at 512 px and then downsampled (`Operations.cs:97, 124`). Use an area filter and rasterise SVG per icon size.
- **A-I3 · Medium · performance.** Each refresh allocates a full composite and a new `BitmapSource` (`ImageStudioView.xaml.cs:376–385`). During a stroke this happens every 40 ms on the UI thread (`:22, 244–250`). Use a `WriteableBitmap` and dirty rectangles.
- **A-I4 · Low · functional limit.** Batch rejects any image over 4096 px per side (`ImageStudioImaging.cs:50, 57`; `Operations.cs:389`), which excludes ordinary camera photos. The limit is not in the README or UI.
- **A-I5 · Low · `ImageStudioImaging` has six responsibilities.** It decodes, resizes, encodes, writes ICO, writes files atomically and maps extensions.
- **A-I6 · Low · misplaced dependency.** The paint brush colour is parsed by `StudioSvg.ReadColor` (`ImageStudioView.xaml.cs:216`).
- **A-I7 · Low · manual UI construction.** `Grid`, `Border` and `Image` are built in C# for icon previews (`Operations.cs:160–206`) instead of an `ItemTemplate`.

### ColorStudio

- **A-C1 · Low.** Clean domain/UI split (`SrgbColor`, `ColorAnalysis`, `ColorInput`, `ColorPalettes`) and a reusable `ColorPicker` control. The view still synchronises about 15 controls by hand.
- **A-C2 · Info.** The domain types are `public` and the project has no `InternalsVisibleTo`, unlike the other tools.

### CronSchedule and UnitConverter

Both are appropriately small and layered; the parser and engine are pure static functions.

- **A-U1 · Info.** `UnitDefinition`, `UnitCategory` and `UnitConversion` are `public` despite `InternalsVisibleTo`.
- **A-U2 · Info.** `CopyButton.IsEnabled` is used as the "result valid" state (`UnitConverterView.xaml.cs:50`).

---

## Code Quality & .NET Practices

### HtmlEditor

- **Q-H1 · Low · CancellationToken flow.** `ReadSourceAsync` and `WriteSourceAsync` take no token (`HtmlEditorDocument.cs:149, 190`). `InitializeAsync` takes none. Export compiles with `CancellationToken.None` (`HtmlEditorView.xaml.cs:802`).
- **Q-H2 · Low · inconsistent exception policy.** Preview catches everything except `OutOfMemoryException` (`:575`). File and export paths use a six-type allow-list (`:847–848`). See X-B2.
- **Q-H3 · Low · static event subscription pattern.** `SystemParameters.StaticPropertyChanged` is subscribed in `Loaded` and removed in `Unloaded` (`HtmlSourceEditor.cs:173, 180`; also `ColorPicker.cs:326–329`). WPF can raise `Loaded` twice without `Unloaded`. Unsubscribe before subscribing, or use a weak event manager.
- **Q-H4 · Low · diagnostics are not anchored.** Spans are stored as raw offsets (`HtmlSourceEditor.cs:110–121`), so squiggles sit on the wrong text until the 300 ms re-check. Use `TextAnchor` or `TextSegmentCollection`.
- **Q-H5 · Low · magic indices tied to XAML order.** `sources[SourceTabs.SelectedIndex]`, `ScriptLanguage.SelectedIndex == 1`, and the `Viewport.SelectedIndex` switch (`HtmlEditorView.xaml.cs:80, 83, 677–682`).
- **Q-H6 · Low · hard-coded token colours.** They appear twice: in the XSHD XML (`HtmlSourceEditor.cs:24–29, 55`) and in `GetTokenColor` (244–254). The XML values are dead because the colorizer overrides them.
- **Q-H7 · Info · redundant code.** `SourceAutomationPeer` re-implements `IValueProvider`, which the AvalonEdit base peer already provides; it adds only a read-only guard (`:194–212`).
- **Q-H8 · Info.** Pens are created per `Draw` and not frozen (`:276–277`).
- **Q-H9 · Low · build portability.** `prepare-compiler.mjs:3–7` picks the binary by Node's `process.arch`, not the target RID. Publishing `win-x86` or `win-arm64` from an x64 machine ships an x64 `esbuild.exe`.
- **Q-H10 · Info.** The Problems list `ItemsSource` is replaced on every refresh (`:372–379`), which drops selection and focus while the user navigates it.

**Verified sound:** each `CancellationTokenSource` is nulled in `finally` before its `using` disposes it (`:310–337, 537–589`), so there is no cancel-after-dispose. Revision checks (`:360, 606–607`) correctly discard stale results.

### Markdown

- **Q-M1 · Low.** The exception allow-list omits `NotSupportedException`, which HtmlEditor includes (`MarkdownEditorView.xaml.cs:237–238`).
- **Q-M2 · Low.** A dark colour is hard-coded in C#: `Color.FromArgb(0x12, 0x19, 0x22)` (`MarkdownWebBridge.cs:30, 97`).
- **Q-M3 · Low · dead conditions.** A non-Windows npm branch and `IsCrossTargetingBuild` checks exist in a single-target `net11.0-windows` project (`Briareus.Tools.Markdown.csproj:10–11, 30, 37`). HtmlEditor hard-codes `npm.cmd`, so the two are inconsistent.
- **Q-M4 · Info · leftovers.** `.rich-image` in `styles.css:248` is unused. `renderVersions` in `preview.js:13, 75–76` duplicates `previewRevision` in `app.js:29`.
- **Q-M5 · Info · packaging.** Both WebView2 plugins ship `Microsoft.Web.WebView2.WinForms.dll` and three XML doc files, about 820 KB each.

### ImageStudio

- **Q-I1 · Medium · blocking work on the UI thread.** File I/O, decoding, encoding and rasterising run synchronously in `OnOpenSvg`, `OnSaveSvg`, `OnExportSvgRaster`, `OnOpenIconMaster` (up to 64 MiB), `OnSaveIcon` and `RefreshIconVariants` (`Operations.cs:24–46, 79–92, 114–148, 160–179`). The paint path already uses `Task.Run`.
- **Q-I2 · Low.** `BatchOptions.ResizeMode` is an `int` with magic values 0, 1, 2 (`Operations.cs:390–395, 434`). `(StudioImageFormat)BatchFormat.SelectedIndex` and `(RasterStudioFilter)FilterSelector.SelectedIndex` depend on XAML order (`:370`; `ImageStudioView.xaml.cs:312`).
- **Q-I3 · Low.** `Path.GetDirectoryName(fullDestination)!` suppresses a possible null (`ImageStudioImaging.cs:224`).
- **Q-I4 · Low.** Brush opacity is applied per dab with 0.4-radius spacing (`RasterStudioDocument.cs:128, 264–285`), so 50% builds to about 97% along a stroke. The tooltip says "Opacity of each brush dab", so this is documented but surprising.
- **Q-I5 · Info.** `Resize` returns the same instance when the size is unchanged, sharing the mutable `Pixels` array (`ImageStudioImaging.cs:112–115`).
- **Q-I6 · Info.** `new SolidColorBrush(background)` is not frozen (`Operations.cs:197`).
- **Q-I7 · Low.** `PaintTab.IsEnabled = false/true` around work drops keyboard focus (`ImageStudioView.xaml.cs:408, 421`).

### ColorStudio

- **Q-C1 · Low.** `ColorInput` `MaxLength` is 128 in XAML but the parser cap is 96 (`ColorStudioView.xaml:171`; `ColorInput.cs:9`).
- **Q-C2 · Info.** `ColorPickerDrawing.Draw` takes 11 parameters (`:65–66`). `boundary` and `focusPen` are unfrozen per render (`:73–74`).
- **Q-C3 · Info.** `#RRGGBBFF` is rejected while `rgb(… / 1)` is accepted. Out-of-gamut OKLCH gives the generic "invalid" message.

### CronSchedule

- **Q-R1 · Low.** `MaximumFieldLength = 203` is an unexplained magic number (`CronScheduleParser.cs:19`).
- **Q-R2 · Info.** Cronie's `~` random range is unsupported, and no warning is given when a step exceeds the range; Cronie prints one.

### UnitConverter

- **Q-U1 · Info.** If a scale were zero or negative, the `while` loop in `ApplyScale` would run until `decimal` overflow, which is then caught (`UnitConversion.cs:166–170`). Add a guard or assertion.
- **Q-U2 · Info.** Copy and Swap use the culture-formatted string (`:52, 64, 110`), so a comma decimal lands in code. Consider an invariant copy option.

---

## Documentation & Naming

### Cross-cutting

- **D-X1 · Medium.** `///` coverage is complete but shallow. For example `ReadSourceAsync`, `CompileAsync` and `TryParse` document no parameters, return value or thrown exceptions. Six enum members are undocumented: `ColorPicker.cs:348–353` and `ColorPickerDrawing.cs:7–12`.
- **D-X2 · Low · README gaps.** `README.md:119` lists only Markdown Editor and Agent Diagnostics as needing the WebView2 Runtime; the HTML/CSS Editor needs it too. `README.md:112` says the first build restores "the Markdown editor's" npm packages, but HtmlEditor's `WebCompiler` also needs Node. `npm test` is not mentioned under "Verify changes".
- **D-X3 · Low · architecture doc gaps.** The six design sections are concise, cite sources and match the code. Missing: the close/unsaved-changes design, the JS module map and message schema, the 4096 px and 4 MP limits, and the rule that inline `<script>` and `on*` attributes never run in the preview.
- **D-X4 · Low · inconsistent tooltip punctuation.** Markdown, Cron and Unit tooltips end with a period; HtmlEditor, ImageStudio and ColorStudio do not.

### HtmlEditor

- The tool is "HTML/CSS Editor" in `HtmlEditorTool.cs:13` but "HTML and CSS Editor" in the heading (`HtmlEditorView.xaml:63`). The description at `:16` omits JavaScript and TypeScript.
- `ct` versus `cancellationToken` (`HtmlScriptCompiler.cs:20, 82`).
- The `Timeout` field shadows `System.Threading.Timeout` (`:13`).
- `IsPreviewHint` also matches `meta refresh` (`HtmlEditorDocument.cs:303`).
- AutomationId `HtmlEditorAutoPreview` belongs to the control named `LivePreview` (`HtmlEditorView.xaml:229–231`).
- `HtmlSource` is both a style key and an `x:Name` (`:34, 137`).
- One XAML line is 546 characters (`:81`).

### Markdown

Names are clear. See A-M2 for the string commands.

### ImageStudio

- The tab is "Icon Studio" but the buttons and help say "Send to Icons".
- The Expander's automation name is "Image Studio help" while the label is "Workflow help" (`ImageStudioView.xaml:82–85`).
- XAML readability is the worst of the six (see Metrics).

### ColorStudio

- `NormalizeHue` is reused to normalise a gradient angle (`ColorAnalysis.cs:104`).
- The slider label is "Value", its automation name is "Value or brightness", and the picker says "Brightness" (`ColorStudioView.xaml:146, 150`).
- AutomationId `ColorStudioValue` belongs to `BrightnessSlider`.

### CronSchedule and UnitConverter

Good. The "Weight" category uses `UnitKind.Mass` and "Distance" uses `Length`; this is acceptable.

---

## UI/UX & Accessibility

### Cross-cutting

- **UX-X1 · Medium.** Access keys are inconsistent: ImageStudio and ColorStudio have none, HtmlEditor and Markdown have them on file buttons only, Cron and Unit have full `Label Target` coverage.
- **UX-X2 · Low.** Status de-duplication suppresses announcements. `if (Status.Text == message) return;` means a repeated "Saved index.html." or "Copied…" is never re-announced (`HtmlEditorView.xaml.cs:951`, `MarkdownEditorView.xaml.cs:370`, `ColorStudioView.xaml.cs:416`, `UnitConverterView.xaml.cs:135`, `CronScheduleView.xaml.cs:138`).
- **UX-X3 · Low.** Error state is shown mainly by `ErrorBrush`, which maps to plain text colour in high contrast (`ThemeAccessibility.cs`). Messages usually carry the meaning in words. Prefix them with "Error:" or an icon.
- **UX-X4 · Info.** The app is dark-only with a high-contrast mapping. All six XAML files use `DynamicResource` brushes. The exceptions are the ImageStudio checkerboard (`ImageStudioView.xaml:65–66`), the icon preview backgrounds (intentional), the syntax colours, and the web CSS palette.

### HtmlEditor

- **UX-H1 · Medium.** Inline `<script>` and `onclick=` in the HTML tab never run, even with Run scripts on, because of the nonce policy (`HtmlWorkflowTests:136` confirms it is intended). No diagnostic or status says so; the help says only "The preview uses classic browser scripts". Add a warning diagnostic for `<script>` and `on*` attributes, and relay `securitypolicyviolation`.
- **UX-H2 · Medium.** The Problems panel appears and disappears with no announcement. `DiagnosticHeading` is not a live region and the status is not updated (`HtmlEditorView.xaml:174–176`; `.xaml.cs:372–379`). Announce "N problems".
- **UX-H3 · Low.** There is no Save As (`HtmlEditorView.xaml:85–116`). Once a tab has a path, Save always overwrites it.
- **UX-H4 · Low.** The Viewport and Script language combos have no visible label (`:233–254`). The two check boxes have no access keys.
- **UX-H5 · Low.** Error and warning squiggles differ only by colour (`HtmlSourceEditor.cs:276–277`) and are identical in high contrast. The Problems text compensates.
- **UX-H6 · Info.** `Ctrl+Tab` is repurposed as the editor escape. It is documented in the tooltip and help.

### Markdown

Native shell:
- **UX-M1 · Low.** The help text omits shortcuts: the ruler arrow keys with Shift, Home and End; Ctrl+B/I/K; and table Tab navigation. These appear only in `title` tooltips.

Web UI:
- **UX-M2 · Medium.** Mermaid diagrams become an `<img>` whose `alt` is the title or "Mermaid diagram" (`preview.js:247–250`), so the diagram text is unavailable to screen readers. Add the source or a text outline in `<details>`, or use `aria-describedby`.
- **UX-M3 · Low.** Link destinations are exposed only as a `title` on a non-focusable span (`preview.js:37–41`), so keyboard and screen-reader users cannot read them.
- **UX-M4 · Low.** The format bar is a plain `role="group"` with more than 20 tab stops before the editor (`index.html:33`). Use `role="toolbar"` with roving tabindex.
- **UX-M5 · Low.** Ruler markers are 24×22 px, under the 24×24 minimum (`ruler.css:52–58`). Values are announced in "pixels" although the ruler is labelled in inches (`ruler.js:36, 192`).
- **UX-M6 · Info.** The mode tabs follow the ARIA tab pattern correctly, with roving tabindex and arrow, Home and End keys (`app.js:48–85`).

### ImageStudio

- **UX-I1 · Medium.** The paint canvas is mouse-only and not focusable (`ImageStudioView.xaml:129–131`). There is no keyboard way to draw.
- **UX-I2 · Medium.** Eleven text boxes have no visible label, only a tooltip and automation name: canvas width and height, brush colour, filter strength, icon sizes, and batch width, height, quality and DPI (`:96–97, 117, 125, 194, 226–233`). The DPI box is empty with no hint at all.
- **UX-I3 · Low.** Irrelevant fields stay enabled: brightness when another filter is chosen, JPEG quality for PNG, width and height for "Original size".
- **UX-I4 · Low.** 39 of 53 controls lack an AutomationId. None of the 25 `ComboBoxItem`s has a tooltip. The Brush opacity slider has no value read-out (`:121`).
- **UX-I5 · Low.** The queue cannot remove a single item, and its empty state lives only in a tooltip (`:248`).
- **UX-I6 · Low.** The canvas tooltip pops up over the painting area while drawing (`:129`).

### ColorStudio

- **UX-C1 · Low.** Clicking a swatch moves focus to the colour input (`ColorStudioView.xaml.cs:268–275`), so keyboard users lose their place in the swatch list.
- **UX-C2 · Low.** The help Expander tooltip promises shortcuts, but the help text contains none; the H, S and V keys and arrows are missing (`ColorStudioView.xaml:90–96`).
- **UX-C3 · Low.** Contrast results are not a live region (`:349–352`).
- **UX-C4 · Info.** The picker treats arrows per selected channel rather than as 2-D movement in the field. This is documented in its help text.

### CronSchedule

- **UX-R1 · Low.** `BuildExplanation` is marked `LiveSetting="Polite"` but no `LiveRegionChanged` event is raised for it (`CronScheduleView.xaml:140–141`; `.xaml.cs:80`).
- **UX-R2 · Low.** The offending field is named in text ("Field 3 · Day of month: …") but the field itself is not highlighted.
- **UX-R3 · Low.** `UniformGrid Columns="5"` does not wrap at narrow widths (`:95`).
- **UX-R4 · Info.** Lists are always joined with "or" ("At 09:00 or 17:00"), which reads oddly for a schedule (`CronScheduleParser.cs:189–198`).

### UnitConverter

This is the cleanest view: every input has a `Label` with an access key, a tooltip, an AutomationId, a live status and specific errors. Only U-B1 and U-B2 apply.

---

## Testing

### Cross-cutting

- **T-X1 · Medium.** All in-scope UI tests use `[DesktopFact]`, which skips unless `BRIAREUS_DESKTOP_EXE` is set (`DesktopFactAttribute.cs:12–18`). This includes Playwright tests that never launch the desktop (`HtmlEditorWorkflowTests.cs:80–139`, `MarkdownWebTests`, `MarkdownTableWebTests`). A default `dotnet test` exercises none of them.
- **T-X2 · Medium.** The JS unit tests are not wired into `dotnet test`, the csproj or the README.
- **T-X3 · Medium.** Code-behind logic has no tests: the HtmlEditor debounce, revision and cancel orchestration; file-busy handling; the Markdown dirty and close state machine; batch conversion; export format mapping.
- **T-X4 · Low.** Naming style differs between files (`CompileAsync_ValidJavaScriptPreservesOriginalSource` versus `ParsesSupportedOpaqueValues`). Some tests assert many behaviours at once (`HtmlEditorDocumentTests.cs:15–43` has about 20 asserts; `ColorStudioWorkflowTests.cs:14–55` covers six behaviours).
- **Flakiness.** There are no sleeps. FlaUI `Retry` and Playwright auto-waiting are used throughout. `HtmlScriptCompilerTests` spawns the real compiler under an 8-second deadline and could time out on a loaded agent.

### HtmlEditor

Well covered: composition, sandbox, CSP, export escaping, limits, UTF-8 I/O, parser positions past 65,535 lines, compiler diagnostics and UTF-16 column mapping.

Gaps:
- `CreatePreview` with a script (nonce, `allow-scripts`, `webrtc`, relay) is tested only in the skipped Playwright test.
- Compiler timeout and kill, missing binary, warnings, and surrogate-pair columns.
- `HtmlPreviewSession` request, navigation and message filtering.
- Open, Save, Export and the unsaved prompt through the UI. Both desktop tests end by killing the app (`discardUnsavedChanges: true`).
- Viewport presets, Enter navigation in Problems, and the Ctrl+Tab escape.

### Markdown

Well covered: BOM and line-ending round trip, failed-save safety, image bounds, the Write→Source→Preview round trip, tables, fonts, ruler, Mermaid rendering, and "no external requests".

Gaps:
- `MarkdownWebBridge` message validation. `AcceptEditorMessage` is testable if extracted.
- JPEG, VP8 and VP8X in the C# image tests.
- JS: `ruler.js`, `fonts.js`, `readTableMetadata` and the newline logic in `app.js`.
- Negative sanitisation cases: `<img onerror>`, `javascript:` links, `%%{init}`.
- One desktop smoke test only. No file round trip or image insert inside WebView2.

### ImageStudio

Covered: paint with undo and redo, grayscale, a bilinear 2→1 case, the ICO header, SVG render and rasterise, SVG rejection, and atomic write.

Gaps:
- `Load` (formats, limits) and `Encode` per format, including JPEG flattening.
- Invert, Sepia, Brightness and Blur.
- Layer and history limits.
- SVG transforms, gradients, text, polylines and viewBox.
- `ReadColor`, batch conversion and the export format mapping.
- UI: one tab-switching smoke test only.

### ColorStudio

Strong: 22 accepted and 19 rejected inputs, canonical formats, round trips, harmonies, variations, WCAG thresholds, gradient, and two UI workflows.

Gaps: Monochromatic harmony; a sampled or exhaustive round trip for HSL and OKLCH text; picker keyboard keys.

### CronSchedule

Strong: 12 methods and about 50 cases, including the leading-wildcard day rule, both Sunday values, aliases, 18 error cases and impossible dates.

Gaps: no explicit `5-0` case; the builder preset flow has only a light UI test.

### UnitConverter

Strong: 27 reference conversions, absolute zero on three scales, overflow, underflow and intermediate-overflow recovery.

Gaps: view-level culture parsing and the result formatting in U-B1.

---

## Strengths

- **HtmlEditor.** Layered preview isolation: nonce CSP, opaque sandbox, WebView2 allow-listing, bounded relay. Correct stale-result handling. Export cannot be broken by `</style>` or `</script>`. Diagnostics map correctly past AngleSharp's 16-bit coordinates (`HtmlMarkupDiagnostics.cs:53–73`). The editor has a documented keyboard escape.
- **Markdown.** Semantic round-trip gate: Write is offered only if parse → serialise → re-tokenise signatures match (`rich-markdown.js:47–61`). Defence in depth on preview: escape, DOMPurify, Mermaid strict, SVG as image. Exact text and BOM preservation, snapshot-before-save, pinned dependencies with `npm ci --ignore-scripts`, and generated third-party notices.
- **ImageStudio.** A hardened, browser-free SVG renderer. Correct premultiplied-alpha maths in resize, composite and filters. Bounded undo memory. A correct ICO writer. Cancellable batch with per-file error isolation and no overwrites.
- **ColorStudio.** Correct sRGB, HSL, HSV, OKLCH and CMYK maths and WCAG formulas, with an unrounded pass/fail and a truncated display (`ColorStudioView.xaml.cs:296–304`). A CSS-accurate gradient preview. An accessible custom picker with keyboard channels, Value pattern, ItemStatus and theme-aware focus drawing. Invariant formatting throughout.
- **CronSchedule.** Matches Cronie master, including `high_ = 7` for a DoW range ending in 0 and the leading-`*` AND rule. Field-specific errors, an impossible-date warning, and an honest "within each hour" wording for steps.
- **UnitConverter.** Exact `decimal` factors, rational scaling with overflow recovery, underflow detection, absolute-zero checks, and binary versus decimal data units.
- **All six.** Every view has a "Workflow help" Expander, a level-1 heading, a polite live status region and near-complete tooltips. Disabled buttons still show tooltips through the shared theme (`WorkspaceTheme.xaml:59`). No binaries are committed (`dist/` and `node_modules/` are ignored). The advisory lookup found no known vulnerabilities in the 11 direct dependencies.

---

## Top 10 prioritised recommendations

1. **Fix both npm build targets** (M-B1, H-B1). Use stamp-file outputs under `obj\`, build the Markdown bundle into a temporary folder and swap it in atomically, and use an MSBuild `<Copy>` for esbuild. Remove the stray native-loader items (M-B2).
2. **Add a host-owned close contract** (`CanCloseAsync` plus dispose) to `Briareus.Contracts` and remove the `Window.Closing` hooks from HtmlEditor and Markdown. This fixes X-B1 and lets Image Studio protect unsaved work (I-B2).
3. **Stop process-killing exceptions** (X-B2). Catch all non-fatal exceptions at every `async void` boundary, add a global `DispatcherUnhandledException` handler, and add logging.
4. **Introduce view models**, starting with HtmlEditor (split the 1,020-line view) and Image Studio (extract `BatchConverter` and `IconPackager`), then unit-test the logic that is now only in code-behind.
5. **Share one hardened WebView2 host and one atomic-file helper** across the plugins, and bring Markdown up to the HtmlEditor baseline (S-M1, A-X3).
6. **Fix Image Studio correctness:** format from extension (I-B1), EXIF orientation (I-B3), area-filtered downscaling and per-size SVG rasterisation (A-I2), SVG natural size (I-B4), and move file and codec work off the UI thread (Q-I1).
7. **Stop full-document traffic per keystroke in Markdown** (A-M1). Post a dirty flag and pull text on demand.
8. **Close the accessibility gaps:** visible labels and access keys in Image Studio and Color Studio; a keyboard alternative for the paint canvas; Problems-count and contrast announcements; a text alternative for Mermaid diagrams; always announce user-initiated status; fix the duplicate Alt+H.
9. **Make the tests run:** split Playwright-only tests from `[DesktopFact]`, run `npm test` from the test project or a documented step, and add the missing cases listed under Testing.
10. **Tighten documentation:** add `<param>`, `<returns>` and `<exception>` to the public and internal APIs, document the six missing enum members, correct the README's WebView2 and Node statements, and record the lifecycle design, the image limits and the preview's inline-script behaviour in `docs\architecture.md` and the HtmlEditor help text.
