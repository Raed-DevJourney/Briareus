# Briareus — code, UI and test review

Reviewed on 2026-12-02 against the working tree, which had 81 uncommitted entries at the start (seven of the seventeen tools are untracked, and an eighth is staged but not committed).

> **Status: the review is complete, and the fixes you chose have been applied.**
> After the review you chose to fix the reproduced defects and the UI test helper (section 12, steps 1 and 2). Those are done. Section 14 lists every change, what proves it, what I found on the way, and what is still open. Steps 3 to 6 have not been started.
>
> The work is in two commits (section 14.5). Commit `b93c796` is the tree as it stood before any fix. The commit after it holds the fixes and these reports.
>
> Sections 1 to 13 are the review as written before any fix, so their counts and descriptions are the state I found. A finding that has since been fixed carries a **Fixed** note.

## 1. Summary

Briareus builds cleanly and its 502 unit and integration tests pass. The plug-in host and most of the non-UI logic are careful, bounded and well commented. The problems cluster in four places.

- **Defects found by running the code.** Thirteen were reproduced, plus a group in Image Studio. The most serious:
  - The MCP Inspector's static App preview never renders. It cancels its own navigation every time.
  - JSON Schema to C# generates a model that rejects JSON the schema allows, when a nullable definition is referenced twice.
  - XML Schema cannot infer or validate any document that uses `xml:lang` or `xml:space`.
  - Image Studio aliases badly when shrinking images, and its SVG preview silently misdraws common SVG.
- **The UI test suite is not trustworthy on this machine.** Two of its 34 tests fail every time because a test helper looks for file dialogs in the wrong place. Three other tests each failed once in three runs, and I did not find out why.
- **Structure.** Every tool keeps its workflow logic in code-behind. There are no view models anywhere, so most behaviour is reachable only through UI automation. The same infrastructure (atomic file writes, status lines, editors, WebView2 hosting) is re-implemented tool by tool and has drifted.
- **No safety net.** There is no last-chance exception handler, and no shared contract for closing a tool with unsaved work. Each tool handles both in its own way, or not at all.

How much weight each finding carries depends on how it was established. Section 2 explains the labels, and they matter.

## 2. How to read this report

Every finding carries one of three labels.

| Label | Meaning |
| --- | --- |
| **Reproduced** | I ran the project's own code, or the built application, and observed the behaviour. |
| **Read** | I read the cited lines myself and the behaviour follows from them. I did not run it. |
| **Reported** | It comes from a read-only sub-review I delegated (appendices A to E). I have not checked it. |

Sections 4 to 8 contain only Reproduced and Read findings, apart from a few items explicitly marked Reported. The appendices are almost entirely Reported.

### 2.1 How reliable the Reported findings are

The codebase is about 39,000 lines, so I delegated five read-only reviews of the tool plug-ins and then checked 44 of their claims myself.

| Outcome | Count |
| --- | --- |
| Held as stated | 35 |
| Only partly confirmed | 2 |
| Wrong, overstated, understated or incomplete | 7 |

The seven that needed correcting:

| Claim | What I found |
| --- | --- |
| Network Monitor alerts stop working under load (rated High) | The mechanism is real, but it cannot occur at the default 60-second interval with the 64-device cap. Rated Medium. |
| JSON generator "can take seconds to tens of seconds" | Measured at most 1.6 s, at the extreme the tool permits. |
| XML Schema Ctrl+S "saves the wrong document" (a bug) | Deliberate, per the code comment. A usability concern. |
| The file-dialog test helper is "the likeliest source of flakiness" | Not flakiness. It fails every time on this machine, for a specific reason (R-04). |
| A redundant loader copy is shipped by the Markdown plug-in | Three plug-ins ship it. |
| Image Studio "drops keyboard focus" when it disables its tab | The tab's content is never disabled. The real defect is that the intended lock does nothing. |
| Image Studio's SVG logic is correct | Three silent misrenders were reproduced. |

The pattern: the sub-reviews are dependable about what the code says, and less dependable about runtime behaviour and severity. Treat Reported findings as good leads, not established facts.

## 3. What was run

Environment: Windows 10.0.26300, .NET SDK 11.0.100, Node 26.14.0, WebView2 Runtime 158.0.4370.45.

### 3.1 Build and automated tests

| Step | Result |
| --- | --- |
| `dotnet build Briareus.slnx` | Succeeded, 0 warnings, 0 errors |
| `Briareus.Tests` | 490 passed, 0 failed |
| `Briareus.DevUi.Host.Tests` | 12 passed, 0 failed |
| `Briareus.UiTests` (FlaUI and Playwright), full suite | 31 passed, 3 failed |
| JavaScript tests in the Markdown web client | **Not run** |

### 3.2 UI test reruns

The three failures were all in `JsonSchemaWorkflowTests`, so I reran that class twice more and one test alone three times.

| Test | Run 1 | Run 2 | Run 3 | Alone, three times |
| --- | --- | --- | --- | --- |
| `JsonToSchema_GeneratesAndExports` | Failed at the file dialog | Failed earlier, a control was not found | Failed at the file dialog | — |
| `CSharpWorkflows_ImportAndExport` | Failed at the file dialog | Failed at the file dialog | Failed at the file dialog | Failed at the file dialog, 3 of 3 |
| `SchemaToCSharp_ConvertsPastedAndInferredSchemas` | Failed, a control was not found | Passed | Passed | — |
| `CSharpEditor_ShowsTheFullMultilineDiagnostic` | Passed | Failed, a wait timed out | Passed | — |
| The other five tests in the class | Passed | Passed | Passed | — |

- The two file-dialog tests failed all eight times they reached the dialog step. That is explained in R-04.
- The other three failures each happened once. I do not know the cause. Runs 1 and 2 overlapped with other work of mine on the machine and run 3 overlapped with less, which fits timing sensitivity under load, but three runs cannot establish that.
- The 25 tests outside this class were run once and passed.

### 3.3 Probes

All probes ran from throw-away projects outside the repository, calling the built assemblies.

| Probe | What it exercised |
| --- | --- |
| Image Studio | 30 checks against the plug-in's imaging, SVG and paint code, on Debug and Release builds |
| MCP preview | The real `McpStaticAppPreview`, with the same two calls the view makes |
| Encoders | The display JSON formatter, the JWT viewer's encoder configuration, GUID formatting |
| JSON and XML | The real `JsonSchemaOperations` and `XmlSchemaOperations`, including compiling and running generated C# |
| File dialog | FlaUI.UIA3 5.0.0, the library and version the tests use, against the running app |
| Direct drive | The running app through UI Automation, three rounds |
| No-change rebuild | The Markdown and HTML editor projects, built twice each with no source changes |

### 3.4 Looking at the UI

I captured and inspected the default view of all seventeen tools, plus all four Image Studio tabs. Section 8.1 states the limits of that.

### 3.5 Side effects of this review

- Build output under `bin`, `obj` and the two `dist` folders was rewritten by the builds, and the builds wrote three npm log files under `artifacts\npm-cache\_logs`. All of these are ignored by Git.
- Checked at the end: no file under `src` or `tests`, outside build output, has a modification time later than the start of this review's work.
- One probe created an application profile folder, `%LOCALAPPDATA%\Briareus\WebView2\McpPreview`, which did not exist before. I removed it.
- Your saved Network Monitor workspace was not modified. Its timestamp predates everything I ran.
- About a hundred `briareus-*` folders in `%TEMP%` predate this review. I left them alone.

## 4. Defects reproduced by running

| ID | Tool | Severity | What happens | Now |
| --- | --- | --- | --- | --- |
| R-01 | MCP Inspector | High | The static App preview never renders | Fixed |
| R-02 | JSON Schema | Medium | Generated C# rejects schema-valid JSON | Fixed |
| R-03 | XML Schema | Medium | `xml:lang` and `xml:space` break inference and validation | Fixed |
| R-04 | UI tests | Medium | The file-dialog helper never finds the dialog on this machine | Fixed |
| R-05 | Build | Medium | Both npm steps re-run on every build | Open |
| R-06 | MCP Inspector, API Client | Medium | JSON is displayed with `\uXXXX` escapes | Fixed |
| R-07 | JWT Viewer | Medium | Right-to-left and zero-width characters pass through raw | Fixed |
| R-08 | GUID Generator | Low | Uppercase hex-field format produces `0X` prefixes | Fixed |
| R-09 | Unit Converter | Low | Small results switch to scientific notation | Notation fixed; precision unchanged |
| R-10 | JSON Schema | Low | Deeply nested mixed arrays fail with a raw framework message | Open |
| R-11 | XML Schema | Low | Inferred types over-fit the sample | Open |
| R-12 | Packaging | Low | Three plug-ins ship a redundant loader copy | Open |
| R-13 | JSON Schema | Low | Generation time grows with the square of the definition count | Open |
| R-14 | Image Studio | High to Low | A group of defects, in a separate report | Six correctness items fixed; the rest open |

The "Now" column was added after the fixes. Section 14 has the detail.

### R-01 — The MCP static App preview never renders

- **Where:** `McpStaticAppPreview.cs:78–82`, called from `McpExtensionsView.xaml.cs:206–230`.
- **Cause:** the preview calls `NavigateToString`, then cancels any navigation whose address is not `about:blank`. WebView2 reports that navigation as a `data:text/html;…` address.
- **Observed:** `NavigationStarting` reported a `data:` address with cancel set. `NavigationCompleted` reported `success=False, status=OperationCanceled`. The captured preview is blank.
- **In the app:** the view does not check the outcome and reports "Static preview is isolated from the MCP server and local files." The pane stays empty.
- **Scope of the reproduction:** I ran the class with the same two calls the view makes. I did not drive the Extensions tab against a live MCP server.
- **Fix:** serve the document at a private address through `WebResourceRequested`, as the HTML editor already does, and check `NavigationCompleted`. Add a test that the preview renders.
- **Fixed** (section 14.2). I kept `NavigateToString` and corrected the guard instead, which is a smaller change than the one suggested here. The preview now also waits for the browser and reports a failure instead of claiming success.

### R-02 — Generated C# rejects JSON the schema allows

- **Where:** `Briareus.JsonSchema.Core\CSharpModelGenerator.cs`.
- **Input:** a schema with two required properties that both reference one definition of type `["string", "null"]` with an enum.
- **Observed:** the generator emits `public required S? A` and `public required S B`. Compiled and run, `{"a":"x","b":"y"}` deserialises, and `{"a":null,"b":null}` throws `JsonException` at `$.b`.
- **Object definitions:** the same inconsistency appears for `["object", "null"]`. There it is only a wrong annotation, since a class reference can still hold null.
- **Cause (Reported, appendix D):** the non-nullable type is cached on first use and the nullable marker is added only by the first caller.
- **Fix:** decide nullability per reference. Add a compile-and-round-trip test.
- **Fixed** (section 14.2). The cause reported in appendix D was correct. The fix also covers a nullable object that refers to itself.

### R-03 — XML Schema fails on `xml:lang` and `xml:space`

- **Where:** `Briareus.Tools.XmlSchema\XmlSchemaOperations.cs`, `Infer` and `Validate`.
- **Observed, inference:** `<a xml:lang="en"><b>5</b></a>` returns no schema and the diagnostic "The 'http://www.w3.org/XML/1998/namespace:lang' attribute is not declared." The same input with a plain `lang` attribute works.
- **Observed, validation:** an XSD that imports the XML namespace and uses `ref="xml:lang"` fails with the same message.
- **Fix:** bundle the standard XML-namespace schema and add it to the schema set on both paths.
- **Fixed** (section 14.2), on both paths. Two related gaps turned up and are still open (section 14.3).

### R-04 — The UI test helper cannot find file dialogs

- **Where:** `tests\Briareus.UiTests\JsonSchemaWorkflowTests.cs:398–424`, `ChooseFile`.
- **Cause:** the helper searches the desktop's direct children for the dialog. On this machine the dialog is exposed beneath the application's main window.
- **Observed with the tests' own library:** in two of two rounds the helper's query found nothing in 15 seconds. Searching under the main window, or using `ModalWindows`, found the dialog, with its file-name field and buttons reachable.
- **The product is fine:** driving the app directly, the dialog opened within two seconds in three of three rounds.
- **Reach:** these are the only two tests in the suite that drive a native file dialog, so Open and Save are not covered end to end here.
- **Limits:** this may differ on other Windows builds, so the tests may pass elsewhere. I showed that the alternative lookup finds the dialog, not that the whole flow passes with it.
- **Fix:** look for the dialog under the main window as well. Rerun both tests to confirm.
- **Fixed** (section 14.2). Both tests now pass through seven real file dialogs, which closes the limit stated above.

### R-05 — Both npm steps run on every build

- **Where:** `Briareus.Tools.Markdown.csproj:29–34` with `WebClient\build.mjs`; `Briareus.Tools.HtmlEditor.csproj:30–35`.
- **Observed:** with no source changes, two consecutive builds of each project ran npm both times. Markdown re-ran its full bundle (7 to 8 seconds). The HTML editor re-ran its compiler copy (4 seconds).
- **Cause:** each target's declared output keeps an old timestamp, because the file is copied with its original modified time. The build never sees it as current.
- **Consequences:** Node is needed for every build, where the README says the first. The Markdown script also deletes and recreates its output folder each time.
- **Fix:** use a stamp file under `obj\` as the declared output.

### R-06 — Display JSON is escaped

- **Where:** `McpInspectorActions.cs:53` and `:306`.
- **Observed:** `{"text":"it's <b>bold</b> & café 日本語 +1"}` is shown as `it\u0027s \u003Cb\u003E… caf\u00E9 \u65E5\u672C\u8A9E \u002B1`.
- **Reach:** every result, definition and server-information pane in the MCP Inspector goes through this formatter.
- **API Client (Read):** `ApiResponseInspector.cs:13` has the same configuration, and Format is on by default.
- **Fix:** use the relaxed JSON encoder for text shown in a WPF text box. The trace export in the same plug-in already does.
- **Fixed** (section 14.2), in the MCP Inspector and the API Client.

### R-07 — The JWT viewer's encoder passes direction-changing characters through

- **Where:** `JwtDecoder.cs:21–25`.
- **Observed:** that encoder configuration escapes `'`, `+`, `<` and `>`, and emits right-to-left override, right-to-left mark, zero-width space and soft hyphen unescaped.
- **Why it matters:** the viewer exists to show untrusted tokens. A crafted claim can reorder or hide text on screen, while ordinary claims are harder to read than they need to be.
- **Scope of the reproduction:** I ran the encoder configuration. I did not push a crafted token through the viewer.
- **Fix:** start from the relaxed encoder and explicitly escape format characters.
- **Fixed** (section 14.2). The new test does push a crafted token through the decoder.

### R-08 to R-13 — Lower-severity reproductions

| ID | Where | Observed | Fix |
| --- | --- | --- | --- |
| R-08 | `GuidBatch.cs:39–40` | Uppercase with the hex-field format gives `{0XF81D4FAE,0X7DEC,…}` | Uppercase the digits only |
| R-09 | `UnitConverterView.xaml.cs:110` | `0.0000254` formats as `2.54E-05`; larger results show up to 29 significant digits | Use a fixed pattern and a sensible precision |
| R-10 | `JsonSchemaOperations.cs:13–18` | 128 nested mixed arrays fail with "CurrentDepth (384) is equal to or larger than the maximum allowed depth". Plain nesting to the same depth works | Raise the writer depth or lower the input limit |
| R-11 | `XmlSchemaOperations.cs`, inference options | `<zip>02134</zip>` is typed `xs:unsignedShort`; `<n>1</n>` is typed `xs:unsignedByte` | Offer a relaxed typing option. The README does warn that inferred schemas need review |
| R-12 | Desktop output, `Plugins\` | Agent Diagnostics, Markdown and MCP Inspector each carry `runtimes\<arch>\native\native\WebView2Loader.dll` beside the correct copy. The HTML editor has only the correct copy and works | Remove the extra items, then test all three |
| R-13 | `CSharpModelGenerator.cs` | 100, 250 and 500 small definitions take 13, 66 and 246 ms. 500 definitions of 41 members take 1.6 s on a Debug build | Low priority. Key the type cache on a stable identity |

**Fixed:** R-08, and the notation half of R-09. Results still show up to 29 significant digits (section 14.4).

### R-14 — Image Studio

Image Studio has its own report, `image-studio-review.md`. Its reproduced defects, in order of impact:

- Shrinking images aliases badly. A 512 → 16 px reduction ignores about 99% of the source pixels. This affects Icon Studio and Batch Convert.
- The SVG preview silently ignores `fill-opacity`, dashes and `userSpaceOnUse` gradients, and that wrong picture is what gets exported.
- Refreshing a large canvas takes 0.1 to 1.2 seconds on the UI thread while painting.
- The lock meant to disable the paint tab during background work has no effect.
- SVG `width` and `height` are ignored when a `viewBox` is present, so icon-set SVGs export at 24 × 24.
- Brush opacity of 50% builds to about 97% within a single stroke.

**Fixed:** the first, second, fourth and fifth items above, with the other correctness items in that report's section 8.1. The canvas refresh time and the brush opacity build-up are open. See `image-studio-review.md`, section 9.

## 5. Confirmed by reading

These follow directly from lines I read. None was executed.

| ID | Tool | Severity | Finding | Where |
| --- | --- | --- | --- | --- |
| C-01 | Network Monitor | Medium | If saving fails while adding a device, the form stays open and each retry adds another copy. Nothing rejects a second device with the same name and host. A save always fails when the stored workspace was unreadable at start | `NetworkMonitorView.xaml.cs:199–207`, `:241–242`; `NetworkMonitorState.cs:86–104`; `NetworkMonitorSession.cs:125–128` |
| C-02 | Network Monitor | Medium | When a poll cycle takes longer than the interval, alert counting restarts each cycle and no alert fires. Not reachable at default settings (see 2.1) | `NetworkMonitorSession.cs:241–245`; `NetworkMonitorState.cs:261–266`, `:417–425` |
| C-03 | Network Monitor | Medium | The latency chart has no automation peer, so the accessible description it sets is never exposed | `NetworkLatencyChart.cs:9–32` |
| C-04 | Cryptography | Medium | Switching to another tool cancels a running hash, encryption or decryption | `CryptographyView.xaml:6`; `CryptographyView.xaml.cs:575–580` |
| C-05 | API Client | Medium | A draft containing `Authorization: Bearer {{token}}` cannot be saved, though the error message recommends a variable reference | `ApiRequestInputs.cs:143–147`, `:205–215` |
| C-06 | API Client | Medium | Reloading a request clears the session's variables and credentials. This is deliberate in the code but conflicts with the README | `ApiClientView.xaml.cs:504–526` |
| C-07 | API Client | Low | The GraphQL variables box starts empty, because `Text="{}"` is XAML's escape sequence | `ApiClientView.xaml:280` |
| C-08 | Cryptography | Low | Checksum manifests are written with Windows line endings. The effect on external verifiers was not tested | `CryptographyHashes.cs:102–108` |
| C-09 | JSON Schema | Medium | Opening a file replaces the editor contents without asking, and the tool does not take part in close handling, so drafts are lost on exit | `JsonSchemaView.xaml.cs:84–110` |
| C-10 | HTML editor, Markdown | Medium | If the HTML editor was opened before Markdown, closing the app asks "discard changes?" twice | `HtmlEditorView.xaml.cs:147–165`; `MarkdownEditorView.xaml.cs:384–427` |
| C-11 | MCP Inspector | Medium | Extension lists use a style that binds to `Name` and `Description`, which their item types do not have. The bindings fail. What assistive technology then announces was not checked | `McpExtensionsView.xaml:27`; `McpExtensionOperations.cs:265–280` |
| C-12 | MCP Inspector | Medium | The request timeout covers the whole request, including the time an operator spends reviewing a server's input form | `McpInspectorSession.cs:196–197` |
| C-13 | MCP Inspector | Open | The sign-in filter accepts only discovery addresses whose path starts with `/.well-known/`. Whether sign-in then fails with a given provider was not tested | `McpInspectorHttpTransport.cs:209–212` |
| C-14 | MCP Inspector | Low | Credential redaction matches a fixed list of exact names. Names such as `authToken` and `pwd` are not on it | `McpInspectorRedactor.cs:105–113` |
| C-15 | MCP Inspector | Low | Three methods have no callers: `CompleteAsync`, `SetLogLevelAsync`, `ReadProtocolVersion` | Search of `src` and `tests` |
| C-16 | Agent Diagnostics host | Medium | The tests for the host's access check never send a wrong token. They only omit it | `HostTests.cs:34–46` |
| C-17 | Cron Schedule | Low | Alt+H is assigned to both Hour and Month | `CronScheduleView.xaml:104`, `:118` |
| C-18 | XML Schema | Low | Ctrl+S saves the XML document even when the XSD editor has focus. Deliberate, but surprising | `XmlSchemaWorkbenchView.xaml.cs:398–420` |

## 6. Not determined

- **Three intermittent UI test failures** (section 3.2). Cause unknown.
- **Why the application window was minimised during one of my capture runs.** It did not recur.
- **Whether inline images would display in the MCP preview.** The preview document never loads, so this could not be tested.
- **Whether MCP sign-in fails end to end** with any particular identity provider (C-13).
- **Whether a crafted image can end the application.** Appendix E asserts a specific exception path. Nobody has run it.
- **Whether a mislabelled XML encoding declaration corrupts a file.** Appendix D reproduced this against a reconstruction of the settings, not the app's code.
- **Whether removing the redundant loader copies is safe** (R-12).
- **Everything labelled Reported** in the appendices.

## 7. Shell and plug-in host

I read these three projects in full: `Briareus.Contracts`, `Briareus.PluginHost` and `Briareus.Desktop`.

### 7.1 Strengths

- **The plug-in host is the best code in the solution.** It validates the manifest, confines every path to the package folder, rejects links and network drives, loads each tool in its own context while sharing the contract assembly, checks the contract's major version, and isolates each package's failure as a diagnostic.
- **The contract is minimal** and fully documented.
- **Accessibility is considered throughout the shell:** heading levels, a live region for workspace errors, F1 help, accessible names on navigation items, and a High Contrast palette that follows system changes.
- **Per-monitor DPI awareness** and long-path support are declared.

### 7.2 Findings

| ID | Severity | Finding | Evidence |
| --- | --- | --- | --- |
| SH-01 | Medium | **No last-chance exception handling.** There is no dispatcher-level or task-level handler anywhere in `src`. The solution has 118 `async void` handlers. Those I read catch a fixed list of exception types, so any other type ends the whole application and loses unsaved work in every tool | Search of `src`; `App.xaml.cs` |
| SH-02 | Medium | **No lifecycle or close contract.** `IDeveloperTool` only creates a view. Views are cached for the life of the app. Five tools implement `IWorkspaceShutdown`; four others hook the window's `Closing` event themselves; JSON Schema and Image Studio protect nothing. This is the root of C-04, C-09 and C-10 | `IDeveloperTool.cs`; `MainWindow.xaml.cs`; search for `Closing +=` and `IWorkspaceShutdown` |
| SH-03 | Medium | **The shared theme covers ten control types.** Slider, ListBox, ScrollBar, ProgressBar, Expander, PasswordBox, DataGrid and others have no shared style, so they appear as light Windows controls on the dark surface or are restyled differently per tool | `WorkspaceTheme.xaml`; seen on screen (section 8.3) |
| SH-04 | Low | **Tool icons and the default tool are hard-coded in the shell.** `MainWindow.xaml` maps seventeen tool IDs to glyphs, and the default tool ID is a constant. The contract has no icon, so adding a bundled tool means editing the shell | `MainWindow.xaml:97–145`; `MainWindow.xaml.cs:15` |
| SH-05 | Low | **Plug-in discovery runs in the main window's constructor**, synchronously on the UI thread | `MainWindow.xaml.cs:24–47` |
| SH-06 | Low | **In High Contrast the error and warning brushes both become the normal text colour.** Tools that signal errors by brush alone lose the cue | `ThemeAccessibility.cs:25–26` |
| SH-07 | Low | **No analyzers and no warnings-as-errors.** `Directory.Build.props` sets only language version, nullability, implicit usings and determinism. Three projects do not emit a documentation file, so the compiler cannot enforce documentation there | `Directory.Build.props`; project files for `Tools.JsonSchema`, `Tools.Jwt`, `Tools.XmlSchema` |
| SH-08 | Low | **The pointer glow** is 278 lines of decoration that listens to every mouse move. It respects High Contrast and reduced motion. Whether it earns its place is a judgement call | `PointerGlow.cs` |
| SH-09 | Info | The plug-in diagnostics button has no automation ID. The splash screen imposes a minimum 900 ms delay | `MainWindow.xaml:66`; `App.xaml.cs:10` |

## 8. User interface and accessibility

### 8.1 Method and limits

- I looked at the default view of each of the seventeen tools, and at all four Image Studio tabs.
- All seventeen rendered without overlap or clipping.
- **Not covered:** other tabs, dialogs, other window sizes, High Contrast, keyboard-only use, and screen readers. Findings about those are Read or Reported.

### 8.2 Control audit

Counted by parsing each XAML file. "Interactive" covers buttons, text boxes, combo boxes, check boxes, lists, grids, tab items, sliders, expanders and editors.

| View | Interactive controls | With a tooltip | With an automation ID |
| --- | --- | --- | --- |
| Shell (main window and dialog) | 5 | 4 | 2 |
| Agent Diagnostics | 25 | 25 | 8 |
| API Client | 56 | 56 | 5 |
| Base64 Converter | 14 | 14 | 13 |
| Color Studio | 32 | 32 | 30 |
| Cron Schedule | 14 | 14 | 14 |
| Hashing & Encryption | 34 | 34 | 9 |
| GUID Generator | 10 | 10 | 9 |
| HTML/CSS Editor | 20 | 20 | 19 |
| Image Studio | 51 | 51 | 13 |
| JSON Schema | 31 | 31 | 31 |
| JWT Viewer | 5 | 5 | 4 |
| Markdown Editor (native part) | 5 | 5 | 5 |
| MCP Inspector (two views) | 89 | 88 | 45 |
| Network Monitor | 57 | 57 | 25 |
| Unit Converter | 8 | 8 | 8 |
| XML Schema | 19 | 19 | 18 |
| YAML Editor | 11 | 11 | 11 |
| **Total** | **486** | **484** | **269** |

- **Tooltips: the rule is met.** The two exceptions are the shell's tool list and one embedded view.
- **Help: the rule is met at a basic level.** Every tool has a "Workflow help" expander and the shell has F1 help. In most tools it is one paragraph for all tabs.
- **Automation IDs: uneven.** API Client (5 of 56), Hashing & Encryption (9 of 34) and Image Studio (13 of 51) cannot be automated beyond a few controls.

### 8.3 Seen on screen

| ID | Issue | Where seen |
| --- | --- | --- |
| V-01 | **Check box text touches the box.** The shared check box style sets no spacing between the box and its text (`WorkspaceTheme.xaml:149–194`). The only two tools that look right are the two that add their own | Agent Diagnostics, GUID Generator, Hashing & Encryption, HTML editor, Image Studio. Correct in API Client and JSON Schema |
| V-02 | **Unstyled light controls on the dark theme** | Sliders in Color Studio and Image Studio; scroll bars in the HTML editor and Image Studio; the expander chevron in every tool; the progress bar and layer list in Image Studio |
| V-03 | **The help header is inconsistent.** Most tools show a "?" icon; Color Studio, JSON Schema, JWT Viewer and Network Monitor show none; Image Studio's is almost invisible. Its position varies: under the description, below the toolbar, or at the top right | All tools |
| V-04 | **Inputs with no visible label.** Their meaning is available only from a tooltip | API Client address and find boxes; Hashing & Encryption dropdowns and digest boxes; HTML editor preview dropdowns; XML Schema schema selector; nine fields in Image Studio |
| V-05 | **Button style differs.** Text-only buttons in JSON Schema and JWT Viewer, icons elsewhere. In JSON Schema the accent colour marks "Open JSON…"; elsewhere it marks the main action | JSON Schema, JWT Viewer |
| V-06 | **Section heading colour differs:** teal in some tools, white in others | Teal in GUID Generator, Hashing & Encryption, JSON Schema, MCP Inspector; white in API Client, Base64, JWT Viewer |
| V-07 | **Wording and capitalisation differ:** "HTML/CSS Editor" in the list and "HTML and CSS Editor" as the title; "Save as…" and "Save As…"; "Ln 1, Col 1" and "Line 1, column 1" | HTML editor; XML Schema against YAML and Markdown; JSON, XML and HTML against YAML |
| V-08 | **Page margin differs.** Unit Converter's content is inset further than every other tool | Unit Converter |
| V-09 | **Status line differs:** plain text in most tools, a bordered box in XML Schema, an icon in YAML | XML Schema, YAML Editor |
| V-10 | **The stop and cancel icon looks like an empty check box** | Agent Diagnostics, API Client, MCP Inspector |
| V-11 | **Results show up to 29 significant digits** | Unit Converter |
| V-12 | **Text clipped:** "Fit within bounds" shows as "Fit within boun" | Image Studio, Batch Convert |

### 8.4 Accessibility

| Finding | Label |
| --- | --- |
| Errors are distinguished from normal status only by brush colour, and in High Contrast the two brushes are the same | Read for the shell and Image Studio; Reported for the other tools |
| Painting in Image Studio is mouse-only. The canvas cannot take keyboard focus | Read |
| Access keys are uneven: complete in Cron Schedule and Unit Converter, absent in Image Studio and Color Studio | Read for Cron and Image Studio; Reported for the rest |
| Duplicate access keys within one view | Read for Cron (C-17); Reported for XML Schema, Network Monitor, Agent Diagnostics and MCP Inspector |
| A custom chart with no automation peer (C-03) | Read |
| Mermaid diagrams in the Markdown preview are exposed only as an image with a generic description | Reported |

## 9. Assessment against the rules

| Rule | Verdict | Basis |
| --- | --- | --- |
| Software architecture patterns | Met at the system level, not inside the tools | A real micro-kernel with isolated plug-ins. Inside the tools there is no presentation pattern: across `src`, `ICommand` and `DataContext` appear in no file, and `INotifyPropertyChanged` in one |
| .NET best practices | Mostly met | Nullable enabled, deterministic builds, bounded inputs and atomic writes. Weak on `async void` (118 handlers), exception safety nets and analyzers |
| Design patterns where needed | Partly met | Plug-in loading and snapshot undo are appropriate. Filters, formats and providers are `switch` statements tied to control order |
| SOLID | Not met in the views | Single responsibility is broken by the code-behind files. Open/closed is broken wherever an enum is cast from a list index (Read in Image Studio; Reported in most tools) |
| SLAP | Partly met | Long methods mixing validation, dialogs and control state. Read in Image Studio; Reported elsewhere |
| YAGNI | Mostly met | Little speculative code. Three uncalled methods (C-15). The pointer glow (SH-08) |
| KISS | Met | The logic is direct and readable |
| Law of Demeter | Mostly met | Occasional reach-through chains |
| Avoid God classes | Not met | Code-behind files of 1,020, 845, 837, 655, 632 and 553 lines |
| Avoid Swiss-knife classes | Partly met | `StudioSvg` (Read). Several static helper classes (Reported) |
| Avoid STUPID | Partly met | Tight coupling of view and logic, and duplication: thirteen plug-ins each implement write-to-temporary-then-move; four plug-ins each host WebView2 separately |
| Avoid lava flow | Mostly met | See YAGNI |
| Document architecture and decisions | Mostly met | `docs/architecture.md` has a design section for nearly every tool, with references. It does not record the code-behind decision, the lifecycle design, or the numeric limits |
| Readable, not jammed | Met in C#, not in XAML | C# is well spaced. XAML is dense: Image Studio's has 59 lines over 160 characters and a longest line of 401 |
| Names and conventions | Mostly met | Consistent within a tool, less so across tools (handler names, field prefixes) |
| Document every class, method and property | Met for summaries | By automated count, 97% to 100% of types, methods and properties in each project carry a summary (89% in the UI tests). Parameter, return and exception documentation is rare (Reported) |
| Clear and accessible UI | Partly met | Section 8 |
| Tooltip on every element | Met | 484 of 486 |
| Help for every screen | Met at a basic level | Section 8.2 |
| Accessibility best practice | Partly met | Sections 8.3 and 8.4 |
| Unit testing | Met | 490 tests, all passing, with real gaps (section 10) |
| Integration testing | Met | Real child processes, loopback HTTP and a real ASP.NET pipeline |
| UI automation with an open-source framework | Partly met | FlaUI and Playwright are in place. The suite is unreliable here and skipped by default (section 10) |

## 10. Testing

### 10.1 What exists

| Project | Files | Lines | Tests |
| --- | --- | --- | --- |
| `Briareus.Tests` | 38 | 4,808 | 490 |
| `Briareus.DevUi.Host.Tests` | 2 | 246 | 12 |
| `Briareus.UiTests` | 17 | 1,704 | 34 |
| Markdown web client, JavaScript | 2 | — | Not run |

### 10.2 Infrastructure problems

| ID | Severity | Finding | Label | Now |
| --- | --- | --- | --- | --- |
| T-01 | Medium | The file-dialog helper fails every time on this machine (R-04) | Reproduced | Fixed |
| T-02 | Medium | UI tests are skipped unless `BRIAREUS_DESKTOP_EXE` is set, so a default test run reports success with no UI coverage | Read, `DesktopFactAttribute.cs` | Opt-in switch added; the default still skips |
| T-03 | Medium | Three tests failed once each for unknown reasons (section 3.2) | Reproduced, unexplained | One cause found and mitigated; not proven to be the only one (section 14.3) |
| T-04 | Low | `ToolSuiteWorkflowTests` defines its own tool-selection helper without the waits the shared one has. The shared helper assumes JSON Schema is the default tool | Read | First half fixed |
| T-05 | Low | The JavaScript tests are not part of `dotnet test` | Reported | Open |

### 10.3 Coverage gaps

The five appendices list gaps per tool. The ones I can vouch for:

- **Every defect in section 4 existed while the unit suite was green.** The suite states too little about intended behaviour in those areas.
- **Open and Save are untested end to end** on this machine (R-04).
- **View logic is untested by construction,** because it lives in code-behind (section 9).
- **The access check in the Agent Diagnostics host is never tested with a wrong token** (C-16).
- **Image Studio has eight unit tests** for 2,158 lines, and one UI test that only switches tabs.

## 11. Tool by tool

Sizes are physical lines. "Verified" lists only what I reproduced or read.

| Tool | C# | XAML | Verified findings | Detail |
| --- | --- | --- | --- | --- |
| Agent Diagnostics (plug-in and host) | 1,743 | 218 | C-16, R-12 | Appendix A |
| API Client | 2,086 | 422 | C-05, C-06, C-07, R-06 | Appendix C |
| Base64 Converter | 1,090 | 241 | None | Appendix C |
| Color Studio | 1,718 | 369 | None | Appendix E |
| Cron Schedule | 525 | 202 | C-17 | Appendix E |
| Hashing & Encryption | 1,424 | 275 | C-04, C-08 | Appendix C |
| GUID Generator | 218 | 141 | R-08 | Appendix C |
| HTML/CSS Editor | 2,567 | 275 | R-05, C-10 | Appendix E |
| Image Studio | 2,158 | 268 | R-14 | `image-studio-review.md` |
| JSON Schema (plug-in and core) | 4,245 | 484 | R-02, R-10, R-13, C-09 | Appendix D |
| JWT Viewer | 398 | 114 | R-07 | Appendix C |
| Markdown Editor | 1,072 | 116 | R-05, R-12, C-10 | Appendix E |
| MCP Inspector | 4,904 | 601 | R-01, R-06, R-12, C-11 to C-15 | Appendix B |
| Network Monitor | 3,367 | 570 | C-01, C-02, C-03 | Appendix A |
| Unit Converter | 471 | 131 | R-09 | Appendix E |
| XML Schema | 1,429 | 257 | R-03, R-11, C-18 | Appendix D |
| YAML Editor | 1,514 | 288 | None | Appendix D |

Solution totals: 31,884 lines of C# in 162 source files, 6,920 lines in 59 test files, and 5,640 lines of XAML in 25 files.

**The encryption envelope.** I read `CryptographyEnvelope.cs` in full because a wrong "it is fine" would matter most there. I found no flaw:

- Each envelope has a fresh 256-bit salt, so the counter nonce is never reused under one key.
- Every record authenticates the whole header, its own index and its own length. With the exact-length and trailing-byte checks, that closes off reordering, truncation and appending.
- Key-derivation costs are constants checked against the header, so a crafted file cannot set them.
- File decryption verifies every record before it writes any plaintext.

This is a careful reading of one file, not a formal audit. The existing tamper tests for reordering, salt mutation, truncation and appending pass.

## 12. Recommended order of work

Steps 1 and 2 are done (section 14). Steps 3 to 6 have not been started.

1. **Fix the reproduced defects with small, contained changes,** each with a test that fails first:
   - R-01, the MCP preview.
   - R-02, nullable generated types.
   - R-03, the XML namespace.
   - R-06 and R-07, display encoders.
   - R-08 and R-09.
   - The Image Studio correctness items in its report, section 8.1.
2. **Make the UI suite trustworthy.** Fix the dialog helper (R-04), rerun, then investigate whatever still fails intermittently. Make the suite fail, not skip, when it is expected to run.
3. **Add the safety nets.** A last-chance exception handler in the shell and a catch-all at each `async void` boundary (SH-01). A host-owned contract for unsaved work and closing (SH-02), which removes C-04, C-09 and C-10 together. Then C-01.
4. **Repair the build.** Stamp-file outputs for the two npm steps (R-05). Remove the redundant loader items after testing (R-12). Turn on analyzers, warnings-as-errors and documentation files everywhere (SH-07).
5. **Restructure, tool by tool.** Introduce view models, starting with the largest code-behind files. Move the duplicated infrastructure into one shared library: file store, status presenter, editor base, WebView2 host. Extend the shared theme (SH-03) and fix the check box spacing (V-01).
6. **Accessibility pass.** Visible labels, access keys, a non-colour error cue, and automation IDs on every control.

## 13. What this review did not cover

- **Fixes outside section 12, steps 1 and 2.** Section 14 lists what was fixed. Every other finding in this report is still open.
- **The UI beyond each tool's default view** at one window size (section 8.1).
- **External services.** No real MCP server beyond the test fixture, no OAuth provider, no model or Foundry endpoint.
- **A published build.** Only the Debug build was exercised, apart from Image Studio's Release timing.
- **The JavaScript tests** in the Markdown web client.
- **An independent security audit of the HTML and Markdown previews.** Appendix E judges them sound, and the UI tests that exercise preview isolation pass. I did not audit them myself.
- **Line-by-line verification of the appendices.** See section 2.1.

## 14. Fixes applied after the review

Applied on 2026-12-02 at the scope you chose: section 12, steps 1 and 2. Each fix was written test-first. The new test was run and seen to fail for the reported reason, then the fix was made, then the test passed.

### 14.1 Result

| Check | As reviewed | After the fixes |
| --- | --- | --- |
| `dotnet build Briareus.slnx` | 0 warnings, 0 errors | 0 warnings, 0 errors |
| `Briareus.Tests` | 490 passed | 521 passed (31 new cases) |
| `Briareus.DevUi.Host.Tests` | 12 passed | 12 passed |
| `Briareus.UiTests` | 34 tests. 31 passed on the first run; 2 failed every time | 38 tests (4 new). 38 passed in each of the last two full runs |

### 14.2 What changed

| Finding | Change | What proves it |
| --- | --- | --- |
| R-01 | The preview's guard now accepts the `data:` address that WebView2 actually reports for an in-memory document, still only once per request. `ShowAsync` waits for the browser and throws if the document was not displayed, so the view no longer reports success over an empty pane | `McpStaticAppPreviewTests` runs a real WebView2 off screen. Before: `OperationCanceled`. After: the markup is painted, the fixture's script paints nothing, and a later navigation is still cancelled. With the frame navigation deliberately blocked the test fails with "0 pixels", so it does judge the rendering |
| R-02 | Nullability is decided before a generated class or enum is cached, so every reference to one schema gets the same complete type | Round-tripping `{"first": null, "second": null}` through the compiled model threw at `$.second` before and passes now. A second test covers a nullable object referenced twice and by itself |
| R-03 | A small built-in schema for the reserved `xml` namespace (lang, space, base, id) is added to the schema set for inference and for validation, and left out of the generated files. A schema you supply for that namespace takes precedence | Three inference samples and a supplied XSD that requires `xml:lang`, including a missing attribute and an invalid `xml:space` value. All four failed before with "attribute is not declared" |
| R-04, T-01 | The file-dialog helper looks under the application's main window first, then on the desktop. It moved to the shared `DesktopTestWindow` so other tests can use it | `JsonToSchema_GeneratesAndExports` and `CSharpWorkflows_ImportAndExport` pass, through seven real file dialogs |
| R-06, R-07 | The three display formatters (JWT Viewer, API Client, MCP Inspector) use the relaxed encoder and then escape every Unicode format character, so `'`, `<`, `+` and other scripts read normally while direction overrides and zero-width characters stay visible as `\uXXXX` | One test per tool. Each failed before on `\u0027` and `\u003C`. Each checks that the output still parses to the original value |
| R-08 | Only the hexadecimal digits are uppercased, so the prefix stays `0x` | `Render_UppercaseHexFieldsKeepLowercasePrefixes` |
| R-09 | Results are shown in plain decimal notation at every magnitude | Seven cases, including `0.0000254` |
| T-02 | Setting `BRIAREUS_REQUIRE_UI_TESTS=1` makes a missing executable fail the run with a clear message. Without it the suite skips as before. The README explains both | Ran both modes: 34 skipped with nothing set; a clear failure with the switch set and no executable |
| T-04 | `ToolSuiteWorkflowTests` now uses the shared tool-selection helper, which waits | The three tests in that class pass |
| R-14 | Six Image Studio correctness items | `image-studio-review.md`, section 9 |

### 14.3 Found while fixing

1. **A second fault was hiding behind R-04.** Once the dialog was found, `CSharpWorkflows_ImportAndExport` failed further on. It asserted that the sample editor was editable before the application had finished analysing the file, and the application rightly keeps it read-only until then. The test now waits for that state. This was a fault in the test, not in the product.
2. **One cause of intermittent failures.** In the first full run after the dialog fix, one MCP Inspector test failed with a UI Automation timeout (`0x80131505`) inside the shared `Find` helper, which did not retry on such an error. `Find` now retries until its time limit, as the dialog helper already did. That was 1 failure in 102 test executions before the change and none in the 76 executions of the two full runs since, plus ten targeted runs. At that rate this is consistent with the diagnosis, not proof of it. The three failures in section 3.2 did not recur in five full runs, and I cannot say whether they had the same cause.
3. **What the MCP preview does once it renders.** In a one-off run with a richer document, inline styles applied, an inline `data:` image was shown, a remote image was blocked, and a script did not run. The sandboxed frame's content is not reachable through the document tree, which is why the test judges painted pixels.
4. **Two more XML Schema gaps, both present before and unchanged by the fix.** XML that puts an *element* in the reserved namespace, such as `<note><xml:child/></note>`, infers a schema that cannot validate its own sample. A root such as `<xml:note>` returns no schema and no message. Both are rare. Neither is fixed.
5. **Labels cost toolbar width in Image Studio.** See that report, section 9.2.

### 14.4 Limits, and what was deliberately left

- **R-09:** only the notation changed. A result can still show up to 29 significant digits. Choosing a precision is a product decision, so I left it.
- **R-06 and R-07:** emoji and other characters outside the Basic Multilingual Plane are still shown as escapes, because the framework's encoder always escapes them. Escaping every format character also escapes the zero-width joiner and non-joiner, which legitimate Persian and Indic text uses. I chose visibility over fidelity there because these panes show untrusted input. The MCP traffic list and trace export use a different formatter and were not changed.
- **R-01:** tested on the preview class in a real browser, not by driving the Extensions tab against a live MCP server. That is the same limit the review had.
- **R-03:** the built-in schema is written for this tool and declares the four standard attributes. It is not the W3C file.
- **T-02:** the default is unchanged, so a plain `dotnet test` still reports success with no UI coverage unless the new switch is set.
- **UI results are from this machine only.**
- **Not started:** R-05, R-10 to R-13, every C, SH and V finding, T-05, and steps 3 to 6 of section 12.

### 14.5 Files and commits

Changed, 29 files:

- **Product:** `GuidBatch.cs`, `UnitConversion.cs`, `UnitConverterView.xaml.cs`, `JwtDecoder.cs`, `ApiResponseInspector.cs`, `McpInspectorActions.cs`, `McpStaticAppPreview.cs`, `McpExtensionsView.xaml.cs`, `CSharpModelGenerator.cs`, `XmlSchemaOperations.cs`, and in Image Studio `ImageStudioImaging.cs`, `StudioSvg.cs`, `ImageStudioView.xaml`, `ImageStudioView.xaml.cs`, `ImageStudioView.Operations.cs`.
- **Unit tests:** `GuidBatchTests.cs`, `UnitConversionTests.cs`, `JwtDecoderTests.cs`, `ApiClientTests.cs`, `McpInspectorActionsTests.cs`, `GeneratedCodeTests.cs`, `XmlSchemaOperationsTests.cs`, `ImageStudioTests.cs`.
- **UI tests:** `JsonSchemaWorkflowTests.cs`, `DesktopTestWindow.cs`, `DesktopFactAttribute.cs`, `ToolSuiteWorkflowTests.cs`, `MarkdownWebTests.cs`.
- **Documentation:** `README.md` (the new test switch).

Added, 3 files: `tests\Briareus.Tests\McpStaticAppPreviewTests.cs`, `tests\Briareus.Tests\WebView2FactAttribute.cs`, `tests\Briareus.UiTests\ImageStudioWorkflowTests.cs`.

The work is in two commits, so that the fixes can be read as one diff:

- `b93c796` is the tree as it stood before any fix: the eight tools that were uncommitted when the review began, with their tests and samples.
- The commit after it holds the 29 changed files, the 3 added files and these reports. `git show` on it lists every change, and `git revert` undoes them.

The pre-fix contents in `b93c796` come from a copy I took of each file before editing it. One correction to those copies. For four test files (`JwtDecoderTests.cs`, `ApiClientTests.cs`, `McpInspectorActionsTests.cs`, `GeneratedCodeTests.cs`) I issued the copy and the edit together, and the copy was taken after the edit. I rebuilt the four originals afterwards. Two were already tracked and unmodified, so their originals are the versions in commit `f5313c6`; for one of them, removing my inserted block reproduced that version exactly, which checks the method. The other two were untracked, and their originals were rebuilt by removing the single block I had inserted. In `b93c796` those two files are reconstructions, not copies taken beforehand.

### 14.6 Later work

Two later changes are recorded elsewhere: the help guide (`docs/architecture.md`, "Help system design") and the rebuilt Image Studio paint engine with the fixes for the round-2 review (`image-studio-review.md` section 10). After them the unit suite has 555 tests and the UI suite 43.

## Appendices

| File | Covers |
| --- | --- |
| `image-studio-review.md` | Image Studio, reviewed and measured directly |
| `appendix/appendix-a-network-monitor-agent-diagnostics.md` | Network Monitor, Agent Diagnostics, DevUI host |
| `appendix/appendix-b-mcp-inspector.md` | MCP Inspector |
| `appendix/appendix-c-api-crypto-base64-jwt-guid.md` | API Client, Hashing & Encryption, Base64, JWT, GUID |
| `appendix/appendix-d-json-xml-yaml.md` | JSON Schema, XML Schema, YAML Editor |
| `appendix/appendix-e-html-markdown-image-color-cron-unit.md` | HTML/CSS Editor, Markdown, Image Studio, Color Studio, Cron, Unit Converter |

Each appendix opens with a banner listing which of its claims were later confirmed, corrected or contradicted.
