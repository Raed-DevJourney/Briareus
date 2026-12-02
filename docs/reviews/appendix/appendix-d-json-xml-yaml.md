> **Status of this document.** This is a delegated, read-only sub-review. Its author read the code but did not build, test or run the application.
> Treat every finding here as **reported, not independently verified**, unless it is listed below or in the main report (`../briareus-review.md`).
> Where this document and the main report disagree, the main report reflects what was actually run.
>
> **Checked against the code or by running, after this was written:**
> - **CORE-1 was reproduced:** the generated model throws on schema-valid JSON for a nullable enum definition referenced twice.
> - **XML-1 was reproduced** with the plugin's own `XmlSchemaOperations`, for both inference and validation.
> - **CORE-3 was reproduced** with the real `Infer`.
> - **CORE-2 is overstated.** Measured generation time grows roughly with the square of the definition count, which fits the explanation given, but the worst case measured was about 1.6 s for 500 definitions of 41 members on a Debug build. "Tens of seconds" was not observed.
> - **XML-3 is deliberate,** not a defect: the code comment says the shortcut applies from either tab. It is a usability concern.
> - **JSON-1** was confirmed by reading.
> - **The remark that the file-dialog test helper is "the likeliest source of flakiness" is wrong in kind.** On the review machine it fails every time, for a specific reason. See the main report.
> - Nothing else in this document was independently checked.

# Briareus review: JSON Schema Core, JSON Schema tool, XML Schema tool, YAML Editor

Repository root: `C:\Dev-Area\ChatGPT Projects\Briareus`. All paths below are relative to it.

## Summary

The pure logic is hardened and well commented, with no critical defect and no exploitable security issue found. The weaknesses are a handful of real correctness bugs, WPF views that hold all workflow logic in code-behind, and three parallel copies of the editor, file and status infrastructure whose behaviour has drifted apart.

**How this was checked.** I read every in-scope file in full and changed nothing in the repository. No `dotnet build`, `dotnet test` or app launch was run. Findings marked **(probe)** were reproduced in a separate `pwsh` 7.7 process on .NET 11.0.0 using only BCL types, or YamlDotNet 18.1.0 loaded from the NuGet cache. Two scratch scripts were created in the session folder and deleted. Everything else is from reading the code.

**Most significant findings**

| # | Project | Severity | Finding |
|---|---|---|---|
| CORE-1 | Core | Medium | Generated C# loses nullability on the second reference to a `"type": [T, "null"]` enum or object definition. |
| XML-1 | XmlSchema | Medium | XSD inference fails for any document using `xml:lang`, `xml:space` or `xml:id`; XSDs importing the XML namespace fail to compile, and the helpful diagnostic is suppressed (probe). |
| JSON-1 | JsonSchema | Medium | No unsaved-change protection: Open replaces the editor and clears undo, and app exit silently discards C# drafts. XML and YAML both prompt. |
| ARCH-1 | All three tools | High (maintainability) | No MVVM. `JsonSchemaView` is 1,018 lines of code-behind in four partials; workflow logic is only reachable through UI automation. |
| ARCH-2 | All three tools | High (duplication) | Three editor base classes, three file helpers, three debouncers and three status helpers, with divergent behaviour. |
| CORE-2 | Core | Medium-Low | `Dictionary<JsonElement,…>` relies on default struct hashing; every element of a document hashes to the same bucket (probe). |
| XML-2 | XmlSchema | Medium-Low | A UTF-8 file that declares `encoding="utf-16"` opens as mojibake or a cryptic decoder error (probe). |

XML documentation coverage is 100% for types, methods and properties in all four projects. Private fields, enum members, and `<param>`/`<returns>` tags are mostly undocumented.

---

## Metrics

Counts come from a script over the sources with string and comment stripping; they are heuristic but spot-checked. "Doc" means a preceding `///` block, including `<inheritdoc/>`.

### Briareus.JsonSchema.Core

| File | Lines | Types | Methods (doc) | Props (doc) | Methods over 40 lines |
|---|---|---|---|---|---|
| CSharpModelGenerator.cs | 583 | 3 | 25 (25) | 1 (1) | `ResolveShape` 132–200 (69), `BuildObject` 315–373 (59) |
| CSharpSchemaInference.cs | 610 | 1 | 27 (27) | 0 | `BuildObject` 186–305 (120), `BuildNonNullableType` 105–163 (59), `BuildType` 54–102 (49), `ApplyAnnotations` 526–570 (45) |
| CSharpSourceAnalysis.cs | 264 | 1 | 13 (13) | 2 (2) | `DiscoverCandidates` 133–178 (46), `Inspect` 54–95 (42) |
| JsonSchemaStructure.cs | 258 | 1 | 12 (12) | 0 | `Index` 73–180 (108) |
| CSharpSchemaExample.cs | 206 | 2 | 8 (8) | 0 | `Build` 20–76 (57) |
| JsonEditorText.cs | 145 | 1 | 8 (8) | 0 | none |
| JsonExampleInference.cs | 144 | 1 | 5 (5) | 0 | `InferObject` 40–84 (45), `IsInteger` 100–143 (44) |
| JsonEditorLocations.cs | 117 | 1 | 5 (5) | 0 | none |
| JsonEditorOperations.cs | 96 | 1 | 2 (2) | 0 | none |
| JsonSchemaOperations.cs | 78 | 1 | 8 (8) | 0 | none |
| CSharpWorkspaceAnalysis.cs | 33 | 1 | 2 (2) | 3 (3) | none |
| CSharpSourceDiagnostic.cs, JsonEditorDiagnostic.cs, JsonEditorAnalysis.cs, CSharpSchemaResult.cs | 11, 9, 7, 6 | 1 each | 0 | 0 | none |
| **Total** | **2,567** | **18** | **115 (115)** | **6 (6)** | 12 methods |

### Briareus.Tools.JsonSchema

| File | Lines | Types | Methods (doc) | Props (doc) | Methods over 40 lines |
|---|---|---|---|---|---|
| JsonSchemaView.CSharpAnalysis.cs | 318 | partial + 1 nested | 16 (16) | 3 (3) | `RefreshCSharpAnalysisAsync` 27–85 (59) |
| JsonSchemaView.xaml.cs | 252 | partial | 15 (15) | 0 | `SaveEditorAsync` 159–214 (56), `UpdateEditorOutputAsync` 113–155 (43) |
| JsonSchemaView.CSharpFiles.cs | 250 | partial | 13 (13) | 1 (1) | `AddCSharpFiles` 54–112 (59) |
| JsonSchemaView.JsonEditor.cs | 198 | partial | 12 (12) | 0 | `PresentJsonAnalysis` 144–184 (41) |
| CodeEditor.cs | 154 | 3 | 11 (11) | 3 (3) | none |
| ToolFiles.cs | 104 | 1 | 4 (4) | 0 | none |
| JsonInputEditor.cs | 98 | 1 | 7 (7) | 1 (1) | none |
| LatestComputation.cs | 74 | 1 | 3 (3) | 0 | `RunAsync` 24–73 (50) |
| EditorErrorAdornment.cs | 67 | 1 | 3 (3) | 1 (1) | none |
| JsonIndentationStrategy.cs | 61 | 1 | 2 (2) | 0 | none |
| CSharpInputEditor.cs | 42 | 1 | 4 (4) | 1 (1) | none |
| CSharpWorkspaceFile.cs | 40 | 1 | 1 (1) | 7 (7) | none |
| JsonSchemaTool.cs | 20 | 1 | 1 (1) | 3 (3) | none |
| **Total (.cs)** | **1,678** | **13 distinct** | **92 (92)** | **20 (20)** | 6 methods |

`JsonSchemaView` alone is 1,018 lines, 56 methods and about 29 fields and constants.

### Briareus.Tools.XmlSchema

| File | Lines | Types | Methods (doc) | Props (doc) | Methods over 40 lines |
|---|---|---|---|---|---|
| XmlSchemaWorkbenchView.xaml.cs | 420 | partial | 25 (25) | 0 | none (`RefreshResult` is 39) |
| XmlSchemaOperations.cs | 389 | 7 | 14 (14) | 4 (4) | `CompileSchemas` 202–244 (43) |
| XmlSchemaWorkbenchView.Files.cs | 241 | partial | 16 (16) | 1 (1) | none |
| XmlWorkspaceFiles.cs | 209 | 2 | 9 (9) | 0 | `WriteSchemaSetAsync` 69–109 (41) |
| XmlWorkbenchEditor.cs | 150 | 3 | 11 (11) | 2 (2) | none |
| XmlSchemaTool.cs | 20 | 1 | 1 (1) | 3 (3) | none |
| **Total (.cs)** | **1,429** | **14 distinct** | **76 (76)** | **10 (10)** | 2 methods |

### Briareus.Tools.YamlEditor

| File | Lines | Types | Methods (doc) | Props (doc) | Methods over 40 lines |
|---|---|---|---|---|---|
| YamlEditorView.xaml.cs | 463 | 2 | 37 (37) | 3 (3) | none |
| YamlDocumentStructure.cs | 232 | 7 | 15 (15) | 4 (4) | none |
| YamlSourceEditor.cs | 221 | 4 | 16 (16) | 4 (4) | none |
| YamlScalarIdentity.cs | 210 | 2 | 10 (10) | 0 | `NormalizeFloat` 144–195 (52) |
| YamlValidator.cs | 173 | 4 | 6 (6) | 1 (1) | `Validate` 36–91 (56) |
| YamlEditorFiles.cs | 115 | 2 | 5 (5) | 0 | none |
| YamlStreamScanner.cs | 80 | 1 | 3 (3) | 2 (2) | none |
| YamlEditorTool.cs | 20 | 1 | 1 (1) | 3 (3) | none |
| **Total (.cs)** | **1,514** | **23** | **93 (93)** | **17 (17)** | 2 methods |

### Documentation coverage

| Project | Types | Methods and ctors | Properties | Fields and consts | Enum members | Methods with params that carry `<param>` (approx.) | `<returns>` on value-returning members (approx.) |
|---|---|---|---|---|---|---|---|
| Core | 18/18 | 115/115 | 6/6 | 3/27 | 0/3 (`ModelKind`) | 14/110 | 8/105 |
| Tools.JsonSchema | 13/13 | 92/92 | 20/20 | 1/41 | n/a | 1/71 | 1/13 |
| Tools.XmlSchema | 14/14 | 76/76 | 10/10 | 2/29 | 0/3 (`XmlDiagnosticSource`) | 4/64 | 0/28 |
| Tools.YamlEditor | 23/23 | 93/93 | 17/17 | 2/40 | 0/3 (`NodeKind`) | 8/72 | 1/45 |

Many of the methods with undocumented parameters in the tool projects are event handlers (`sender`, `args`).

### XAML

Counts exclude the `TabControl` container and control templates.

| File | Lines | Interactive controls | With ToolTip | Explicit `AutomationProperties.Name` | With `AutomationId` | With access key | Help affordance |
|---|---|---|---|---|---|---|---|
| JsonSchemaView.xaml | 484 | 32 (15 Button, 7 editors, 3 TabItem, 3 Expander, 2 ComboBox, 1 CheckBox, 1 GridSplitter) | 32 | 10 (the rest take their name from Content or Header) | 31 (GridSplitter has none) | 0 buttons; 2 labels (`_Root type`, `_File`) | Yes, one "Workflow help" expander per tab |
| XmlSchemaWorkbenchView.xaml | 257 | 19 (10 Button, 3 editors, 2 TabItem, 2 ComboBox, 1 ListBox, 1 Expander) | 19 | 15 | 18 (Expander has none) | 10 of 10 buttons, with 2 duplicate pairs | Yes, one expander |
| YamlEditorView.xaml | 288 | 11 (6 Button, 2 TabItem, 1 editor, 1 ListBox, 1 Expander) | 11 | 11 | 11 | 6 of 6 buttons, all unique | Yes, one expander |

The JSON find-panel template adds 1 TextBox and 3 glyph buttons. All four have ToolTip and Name; only the TextBox has an AutomationId.

### Tests in scope

| File | Lines | Tests |
|---|---|---|
| JsonEditorOperationsTests.cs | 182 | 10 facts, 2 theories (6 cases) |
| YamlValidationTests.cs | 170 | 6 facts, 4 theories (42 cases) |
| CSharpWorkspaceAnalysisTests.cs | 166 | 9 facts |
| XmlSchemaOperationsTests.cs | 213 | 10 facts, 1 theory (2 cases) |
| JsonSchemaOperationsTests.cs | 111 | 3 facts, 1 theory (5 cases) |
| GeneratedCodeTests.cs | 80 | 2 facts |
| YamlEditorFileTests.cs | 63 | 1 fact, 1 theory (2 cases) |
| ToolFilesTests.cs | 59 | 2 facts |
| UiTests\JsonSchemaWorkflowTests.cs | 428 | 9 desktop facts |
| UiTests\DocumentEditorWorkflowTests.cs | 94 | 2 desktop facts |

No test contains `Thread.Sleep` or `Task.Delay`.

---

## Confirmed Bugs

### Briareus.JsonSchema.Core

**CORE-1 · Medium · Generated-output correctness (nullable handling, `$ref`)**
- Location: `src\Briareus.JsonSchema.Core\CSharpModelGenerator.cs:71, 161, 195, 308, 433`.
- Evidence: `ResolveObject` and `BuildEnum` cache the non-nullable `ModelType` (`generatedTypes.Add(schema, …)`). The `?` is added afterwards by the caller (`ResolveKind(…).WithNullability(nullable)`). The next `ResolveType` for the same element returns the cached non-nullable value at line 71.
- Failing input: `{"type":"object","required":["a","b"],"properties":{"a":{"$ref":"#/$defs/S"},"b":{"$ref":"#/$defs/S"}},"$defs":{"S":{"type":["string","null"],"enum":["x","y",null]}}}`.
- Result: `required S? A` but `required S B`. Deserializing the schema-valid `{"a":null,"b":null}` throws for `B`. The same happens for `"type":["object","null"]` definitions and for self-references inside such a definition.
- Fix: decide nullability per use, not per cache entry. Either cache `model.WithNullability(nullable)` or have `ResolveType` re-apply the schema's own null-acceptance on a cache hit. Add a compile-and-round-trip test.

**CORE-2 · Medium-Low · Performance, reliance on undocumented behaviour (probe)**
- Location: `CSharpModelGenerator.cs:25–26, 104, 148`.
- Evidence: `Dictionary<JsonElement, ModelType>` and `HashSet<JsonElement>` use default `ValueType` equality. On .NET 11 `JsonElement.GetHashCode` and `Equals` are declared by `System.ValueType`. 512 elements of one document produced one distinct hash code, and a 512-entry dictionary cost about 54 µs extra per lookup.
- Impact: every property resolution scans the whole table with reflective `Equals`. A large schema near the 512-declaration cap can take seconds to tens of seconds.
- Fix: pass an `IEqualityComparer<JsonElement>` keyed on a stable identity (for example the JSON Pointer path), or assign each schema node an integer id during `JsonSchemaStructure.Index`.

**CORE-3 · Low · Bounded-input contract (probe)**
- Location: `JsonSchemaOperations.cs:13, 18`; `JsonEditorOperations.cs:46`.
- Evidence: the reader accepts 128 nested containers but the writer limit is `MaximumDepth * 3` = 384. I simulated the inference for 128 nested arrays shaped `[[…[1,"a"],1],1]`; the schema nests 385 containers. A writer at `MaxDepth = 384` throws `InvalidOperationException: CurrentDepth (384) is equal to or larger than the maximum allowed depth`.
- Impact: valid in-limit JSON fails. `Analyze`'s `catch (InvalidOperationException) when (FindPropertyError…)` filter does not match, so the raw writer message reaches the status bar. The public `Infer(string)` throws; it is also called by `Briareus.DevUi.Host\ApiResponseAssistant.cs:46`.
- Fix: set the writer depth to `3 * MaximumDepth + 4`, or lower the input limit. Add a boundary test.

**CORE-4 · Low · `[Range]` projection drops the finite bound**
- Location: `CSharpSchemaInference.cs:573–581`.
- Evidence: `ApplyRange` returns unless both bounds parse as `decimal`. For `[Range(0, double.MaxValue)]` the maximum overflows `decimal.TryParse`, so `minimum: 0` is discarded too.
- Fix: parse and apply each bound independently.

**CORE-5 · Low · `[MaxLength]`/`[MinLength]` on `byte[]` constrain the wrong thing**
- Location: `CSharpSchemaInference.cs:126, 547–552`.
- Evidence: `byte[]` becomes `{type:"string", contentEncoding:"base64"}`, then the attribute is applied as `maxLength`/`minLength`. `[MaxLength(16)] byte[] Key` rejects a valid 16-byte value, which is 24 base64 characters.
- Fix: skip when `contentEncoding` is present, or convert with `4 * ceil(n / 3)`.

**CORE-6 · Low · Integer inference versus generated CLR type**
- Location: `JsonExampleInference.cs:33`; `CSharpModelGenerator.cs:268`.
- Evidence: any integral token is inferred as `"integer"`, and the generator maps an unformatted integer to `long`. For `{"id":18446744073709551615}` the generated model cannot deserialize the sample it came from.
- Fix: have the generator widen to `ulong`, `decimal` or `JsonElement` when the inferred range requires it, or record bounds in the schema.

**CORE-7 · Low · Misleading error for a non-string, non-array `type`**
- Location: `JsonSchemaStructure.cs:165–167`.
- Evidence: `"type": 5` reports "expects a JSON array".
- Fix: say "a string or an array of strings".

**CORE-8 · Info · Contrived identifier collision**
- Location: `CSharpModelGenerator.cs:328, 385`.
- Evidence: a JSON property named `jsonIgnoreCondition` becomes a member `JsonIgnoreCondition`. That shadows the enum in the emitted `[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]` on sibling members, so the generated file does not compile.
- Fix: add that name to the reserved member names, or emit fully qualified names.

### Briareus.Tools.JsonSchema

**JSON-1 · Medium · Data loss**
- Location: `JsonSchemaView.xaml.cs:98`; no close handling anywhere in the plugin.
- Evidence: `editor.Text = await ToolFiles.ReadTextAsync(…)` replaces the JSON or schema input without confirmation, and AvalonEdit's `Text` setter clears the undo stack. The view neither hooks `Window.Closing` nor implements `IWorkspaceShutdown`. Only "Clear files" prompts (`JsonSchemaView.CSharpFiles.cs:124`).
- Scenario: type three C# drafts, close Briareus, and everything is lost with no prompt.
- Fix: track dirtiness per buffer, confirm before replacing, and take part in a host-level close guard (see ARCH-3).

**JSON-2 · Medium-Low · Stale sample JSON after the model changes**
- Location: `JsonSchemaView.CSharpAnalysis.cs:134, 194–200`.
- Evidence: an edited sample is cached per root-type name and re-applied with `sampleDrafts.GetValueOrDefault(rootType, result.Json)` after every regeneration. Adding a property to `Ticket` never shows in the sample. Clearing the sample stores `""` and pins the pane to "Enter sample JSON before saving." Only "Clear files" resets it, and that also discards the sources.
- Fix: add a "Reset sample" command and mark a draft stale when the regenerated sample differs from the one it was edited from.

**JSON-3 · Medium-Low · Error message quality**
- Location: `JsonSchemaView.xaml.cs:153, 224`; `JsonSchemaView.CSharpAnalysis.cs:175`.
- Evidence: the Schema-to-C# status and the "Sample JSON error." status show raw `JsonException.Message`, which ends in `LineNumber: 0 | BytePositionInLine: 16.` Those are zero-based byte positions and contradict the editor's one-based `Ln/Col` label. No squiggle is drawn. `ValidateJsonForExport` also omits `AllowDuplicateProperties = false`, so a sample with duplicate keys can be saved although the main editor would reject it.
- Fix: expose one Core validation call that returns a `JsonEditorDiagnostic` and use it for all three JSON editors.

**JSON-4 · Low · Encoding not preserved on save**
- Location: `ToolFiles.cs:12, 22, 69`.
- Evidence: reads detect a BOM; every save writes UTF-8 without one. A UTF-16 or UTF-8-with-BOM `.cs` file saved back over itself changes encoding silently. XML and YAML both preserve it.

**JSON-5 · Low · Ctrl+I destroys the selection**
- Location: `CodeEditor.cs:52–55`.
- Evidence: `ReplaceSelectionWithText(new string(' ', …))` replaces selected text with spaces instead of indenting it. The shortcut is not mentioned anywhere in the UI.

**JSON-6 · Low · Cryptic decoder error**
- Location: `JsonSchemaView.xaml.cs:101–104`.
- Evidence: a non-UTF-8 file shows "Unable to translate bytes [E9] at index 12 from specified code page to Unicode." YAML wraps the same case as "The file must contain valid UTF-8 text."

### Briareus.Tools.XmlSchema

**XML-1 · Medium · Feature does not work for common input (probe)**
- Location: `XmlSchemaOperations.cs:87, 223, 289`.
- Evidence: with the app's exact settings, `InferSchema` on `<a xml:lang="en"><b>5</b></a>` throws `XmlSchemaException: The 'http://www.w3.org/XML/1998/namespace:lang' attribute is not declared`. `xml:space` and `xml:id` behave the same. The UI then reports "XML is well formed. An XSD could not be inferred."
- Validation path: a user XSD with `<xs:import namespace="http://www.w3.org/XML/1998/namespace"/>` and `ref="xml:lang"` fails `XmlSchemaSet.Compile` with the same message. `ResolveImports` deliberately skips the "Open an XSD for the imported namespace…" diagnostic for that namespace, which is the only hint that would help.
- Fix: embed a local `xml.xsd` and add it to the `XmlSchemaSet` in both paths. A probe with a preloaded XML-namespace schema inferred correctly and emitted `<xs:attribute ref="xml:lang" …/>`. Exclude that schema from the exported set. Add tests.

**XML-2 · Medium-Low · Encoding detection (probe)**
- Location: `XmlWorkspaceFiles.cs:112–144`.
- Evidence: without a BOM or a null-byte pattern, the declared encoding is trusted. A UTF-8 or ASCII file declaring `encoding="utf-16"` is decoded as UTF-16. An even byte count gave 22 CJK code points for a 44-byte document. An odd byte count gave `DecoderFallbackException: Unable to translate bytes [3E] at index 42…`. A later save writes the garbage back as UTF-16. Files produced by `XmlSerializer` with a `StringWriter` and saved as UTF-8 are a common source of this mislabel.
- Fix: if the declaration is readable as ASCII and names UTF-16 or UTF-32, reject with a clear message or fall back to UTF-8.

**XML-3 · Low-Medium · Ctrl+S saves the wrong document**
- Location: `XmlSchemaWorkbenchView.xaml.cs:406–409`; `XmlSchemaWorkbenchView.xaml:7`.
- Evidence: the root `PreviewKeyDown` maps Ctrl+S and Ctrl+Shift+S to `SaveXmlAsync` regardless of focus. Pressing Ctrl+S while editing the validation XSD saves, or opens Save As for, the XML document.

**XML-4 · Low · Inference faults are unobserved and the status sticks**
- Location: `XmlSchemaWorkbenchView.xaml.cs:98, 105–133, 307`.
- Evidence: `_ = InferAsync(…)` catches only `OperationCanceledException`. Any other exception leaves `inferenceResult` null, and `RefreshResult` then shows "Checking XML and generating XSD…" indefinitely. I did not find an input that triggers this.
- Fix: catch everything except fatal exceptions and surface an inference diagnostic.

**XML-5 · Low · Mislabelled truncation diagnostic**
- Location: `XmlSchemaOperations.cs:131–135`.
- Evidence: "Validation stopped after 50 diagnostics" is always tagged `XmlDiagnosticSource.Schema`, so it displays as "XSD · Error" even when the limit was reached validating the XML.

**XML-6 · Low · Undo history lost when switching validation schemas**
- Location: `XmlSchemaWorkbenchView.xaml.cs:178`.
- Evidence: `UndoStack.ClearAll()` runs on every selection change. The C# workspace keeps one `TextDocument` per file.

**XML-7 · Low · Exceptions as the success path**
- Location: `XmlWorkspaceFiles.cs:97–108`.
- Evidence: after a successful `Directory.Move`, the `finally` block still deletes every staged file and the staging directory. Each call throws and swallows `DirectoryNotFoundException`.
- Fix: guard with a `published` flag.

### Briareus.Tools.YamlEditor

**YAML-1 · Low · Internal exception text shown to the user (probe)**
- Location: `YamlValidator.cs:110–116`.
- Evidence: `ArgumentException.Message` is used verbatim. Input `!!int[` yields "Global tags must be valid URIs. (Parameter 'value')".
- Fix: strip the parameter suffix or map to a fixed message.

**YAML-2 · Info · Duplicated limit literal**
- Location: `YamlValidator.cs:43`; `YamlEditorFiles.cs:96`.
- Evidence: one message hard-codes `2,097,152`; the other formats the constant with `N0` in the current culture.

No functional defect was found in duplicate-key, alias, anchor or document-boundary handling. Reading the code, a mapping with two `<<` merge keys would be reported as a duplicate key. That is correct for YAML 1.2 core but may surprise YAML 1.1 users; I did not run this case.

---

## Security

### Briareus.JsonSchema.Core
- No issue found. Submitted C# is parsed and bound for declarations only and never emitted, loaded or run (`CSharpSourceAnalysis.cs:63–95`).
- Source-defined look-alike attributes are ignored (`CSharpSchemaInference.cs:50–51`).
- Generated code is injection-safe. Names pass through `Identifier`, literals through `SymbolDisplay.FormatLiteral`, and descriptions through an XML-escaping writer that neutralises CR, LF, U+0085 and U+2028/9 (`CSharpModelGenerator.cs:493–547`).
- Input is bounded: depth 128, 4 Mi characters, 512 declarations, a 128-deep reference chain, 100 diagnostics.
- `$ref` is local only; `$dynamicRef`, nested `$id` and remote references are rejected (`JsonSchemaStructure.cs:92–113, 225–233`).
- Info: `GetFrameworkReferences` depends on `TRUSTED_PLATFORM_ASSEMBLIES` (`CSharpSourceAnalysis.cs:252–263`). That list is empty under single-file publish, so every BCL type would report as unknown. The README documents framework-dependent publish only.

### Briareus.Tools.JsonSchema
- No issue found. Paths come only from native dialogs. Reads are capped at 4 MiB, 64 files and 4 Mi characters. Saves are atomic (`ToolFiles.cs:57–91`).

### Briareus.Tools.XmlSchema
- XML reader hardening is correct: `DtdProcessing.Prohibit`, `XmlResolver = null`, `MaxCharactersInDocument`, an explicit depth check before inference and `Schema.Read`, a null resolver on both schema sets, and validation flags that exclude inline schemas and `schemaLocation` (`XmlSchemaOperations.cs:87, 144–166, 223, 308–309, 335–340`).
- Export names are validated against path traversal (`XmlWorkspaceFiles.cs:82–85`).
- **SEC-XML-1 · Low · Unbounded CPU on a user-supplied XSD.** `set.Compile()` and `xs:pattern` facets run without a timeout, and cancellation is checked only between schemas and between reader nodes (`XmlSchemaOperations.cs:228–236, 328–331`). A pathological content model or pattern can hold a background thread after the user edits. The tool is local and the user supplies both inputs. Fix: run with a wall-clock limit and report a timeout.

### Briareus.Tools.YamlEditor
- No issue found. The validator consumes parser events and never expands alias graphs. It is bounded by 2 Mi characters, 250,000 events, depth 128 and 100 diagnostics. Its regexes are `NonBacktracking` (`YamlScalarIdentity.cs:23, 197–203`). The reader is cancellation-aware.

### Cross-cutting
- **SEC-X-1 · Low · No last-chance exception handling.** A search of `src` found no `DispatcherUnhandledException` or `UnobservedTaskException` handler. Any exception escaping one of the roughly 30 `async void` handlers in these three plugins terminates the app and loses unsaved work in every tool. The handlers catch only expected I/O types. Fuzzing 60,000 inputs against the raw YamlDotNet 18.1.0 parser produced only the three exception families `TryRead` already catches, so I found no trigger.

---

## Architecture & Design

### Cross-cutting

**ARCH-1 · High · MVVM, SRP, testability, God classes**
- All three views hold state, orchestration, file dialogs, message boxes and control manipulation in code-behind. There are no view models, `ICommand`s or `INotifyPropertyChanged`.
- The view files reference none of the patterns you would expect; the only bindings are `DisplayMemberPath`, list item templates and one `ElementName` binding.
- Control state is used as application state: `if (!SaveInferredSchemaButton.IsEnabled)` (`JsonSchemaView.JsonEditor.cs:40`), `if (!ValidateButton.IsEnabled)` (`XmlSchemaWorkbenchView.xaml.cs:219`), and status-text comparison (`JsonSchemaView.CSharpAnalysis.cs:183–184`).
- `viewReady` and `if (StatusText is null …)` exist only to survive events raised during `InitializeComponent` (`JsonSchemaView.xaml.cs:24`; `XmlSchemaWorkbenchView.xaml.cs:82, 272`).
- Fix: one view model per workflow; split `JsonSchemaView` into three tab controls; inject `IFileDialogService`, `IMessageService` and a text-file store. Test debounce, dirty tracking and state transitions without FlaUI.

**ARCH-2 · High · Duplication with drift**

| Concern | JSON | XML | YAML |
|---|---|---|---|
| Editor base (options, selection brushes, tab navigation, high-contrast subscription, UIA peer, colorizer) | `CodeEditor.cs` | `XmlWorkbenchEditor.cs`, near verbatim | `YamlSourceEditor.cs` |
| UIA `SetValue` | `editor.Text =`, clears undo (`:87`) | same (`:106`) | `Document.Replace`, keeps undo (`:169`) |
| Error marker | wavy, `EditorErrorAdornment` | none | straight line, `DiagnosticRenderer` (`:187–219`) |
| File helper | `ToolFiles`: BOM dropped, `File.Replace`, random temp name | `XmlWorkspaceFiles`: multi-encoding, `File.Move(overwrite)` | `YamlEditorFiles`: BOM tracked, change detection |
| Debounce | `LatestComputation`, 320 ms | `Task.Delay` + CTS, 280 ms | `DispatcherTimer`, 350 ms |
| Status and live region | `SetStatus` (`JsonSchemaView.xaml.cs:236–251`) | `ShowResult` | `SetStatus` (`YamlEditorView.xaml.cs:395–403`) |
| Size limit | 4,194,304 | 2,000,000 | 2,097,152 |

Fix: a shared editing and workspace library (it can be privately deployed per plugin) with one editor base, one text-file store, one debouncer and one status presenter.

**ARCH-3 · Medium · Tight coupling to the host window, inconsistent data-loss policy**
- XML and YAML subscribe to `Window.GetWindow(this).Closing` themselves (`XmlSchemaWorkbenchView.xaml.cs:33–41`; `YamlEditorView.xaml.cs:42–48`).
- Their prompts differ: XML asks "Discard?" with Yes/No; YAML asks "Save changes?" with Yes/No/Cancel and saves before closing.
- JSON has nothing. `Briareus.Contracts` already has `IWorkspaceShutdown`.
- Fix: add a contract such as `IWorkspaceCloseGuard { bool HasUnsavedChanges; Task<bool> ConfirmCloseAsync(); }` and let the shell present one consistent prompt.

**ARCH-4 · Low · Layering is inconsistent.** JSON logic has a WPF-free Core project. XML and YAML logic is equally pure but lives in the WPF plugin assemblies, so their unit tests need a Windows target and the logic cannot be reused.

### Briareus.JsonSchema.Core
- **ARCH-CORE-1 · Medium · SRP, SLAP.** `CSharpModelGenerator` mixes schema resolution, cycle detection, naming and text emission. `CSharpSchemaInference.BuildObject` is 120 lines covering attribute policy, inheritance, naming, extension data and required rules. `JsonSchemaStructure.Index` is a 108-line switch. Split into a resolver that yields a type model, a naming service and an emitter; extract member discovery and a keyword-walker table.
- **ARCH-CORE-2 · Low · Lava flow, YAGNI.** `ListCSharpTypes` and `FromCSharp` (`JsonSchemaOperations.cs:45, 60`) plus `CSharpSourceAnalysis.Create` (`:40–52`) have no production caller. A test calls the result `legacyError` and a source comment calls it "the legacy exception summary". Each call recompiles the workspace. Remove them or mark them obsolete.
- **ARCH-CORE-3 · Low · Temporal coupling.** `private INamedTypeSymbol root = null!;` is set inside `Infer` (`CSharpSchemaInference.cs:15, 20`). Pass it to the constructor.
- **ARCH-CORE-4 · Low · Static facade.** `JsonSchemaOperations` fronts three unrelated workflows and offers no seam for the view. Introduce small interfaces once view models exist.
- **ARCH-CORE-5 · Low · Lossy mappings without a signal.** `{"type":"object"}`, which is what inference emits for `{}`, becomes an empty sealed class that silently drops members (`CSharpModelGenerator.cs:300–311`). Non-ASCII letters are dropped from identifiers, so `größe` becomes `GrE` and `名前` becomes `Value` (`:504`). `allOf` with more than one branch becomes `JsonElement` (`:176`). Prefer `Dictionary<string, JsonElement>` for evidence-free objects, use `char.IsLetterOrDigit` with `SyntaxFacts`, and emit a comment where a shape was widened.
- **ARCH-CORE-6 · Info.** JSON-to-schema inference emits no `format`, so dates and GUIDs remain `string` through to C#.

### Briareus.Tools.JsonSchema
- **ARCH-JSON-1 · Medium · Long parameter lists and flag arguments.** `UpdateEditorOutputAsync` takes 9 parameters and `SaveEditorAsync` takes 8 (`JsonSchemaView.xaml.cs:113, 159`). `AnalyzeJsonAsync(bool, TimeSpan, bool)` takes two booleans (`JsonSchemaView.JsonEditor.cs:106`). These are view-model-shaped data passed positionally.
- **ARCH-JSON-2 · Low.** `LatestComputation` routes exceptions thrown by the UI `onSuccess` callback into `onFailure` as if conversion failed (`LatestComputation.cs:54–65`).
- **ARCH-JSON-3 · Low.** Unused `x:Name`s `InferTab` and `CSharpSourceTab` (`JsonSchemaView.xaml:120, 228`).

### Briareus.Tools.XmlSchema
- **ARCH-XML-1 · Medium.** `XmlSchemaOperations.cs` holds seven types. `XmlDiagnostic.Display` and `XmlSchemaDocument.Display` put presentation strings in the model.
- **ARCH-XML-2 · Low · KISS.** `RefreshResult` derives the whole UI state from five fields with an if-chain (`XmlSchemaWorkbenchView.xaml.cs:270–309`). Dirty tracking uses two mechanisms in one view: string comparison for XML and an index set for XSDs. The index set never clears on undo.
- **ARCH-XML-3 · Low.** `DiagnosticLimitException` is thrown from validation callbacks as control flow (`XmlSchemaOperations.cs:370–388`).
- **ARCH-XML-4 · Info · Inference policy.** `Occurrence = Relaxed` makes every element optional, the opposite of the JSON tool's all-required rule. `TypeInference = Restricted` over-fits: a probe typed `<zip>02134</zip>` as `xs:unsignedShort` and `<n>1</n>` as `xs:unsignedByte`. Offer a strict and a relaxed toggle and consider widening integers.
- **ARCH-XML-5 · Low.** Unused `x:Name` `InferenceTab`; the Generated XSD tab's AutomationId is `XmlDocumentTab` (`XmlSchemaWorkbenchView.xaml:134`).

### Briareus.Tools.YamlEditor
- **ARCH-YAML-1 · Low · Fragile adapter.** `YamlStreamScanner` is a three-flag state machine written for "YamlDotNet 18.1.0" (`YamlStreamScanner.cs:6–11`). It has no direct tests, though `Validate_CountsDocuments` covers it indirectly. Add characterisation tests and a link to the upstream issue.
- **ARCH-YAML-2 · Low · Host-theme coupling.** `StaticResource SubtleButtonStyle`, `AccentButtonStyle` and `NavigationItemStyle` (`YamlEditorView.xaml:13, 134, 238`) make the view throw at load if the host renames a key or the view is created outside the host.
- **ARCH-YAML-3 · Low.** `YamlValidator.cs` holds three public types and `YamlEditorFiles.cs` ends with a record.

---

## Code Quality & .NET Practices

### Cross-cutting
- **CQ-X-1 · Medium · Async correctness.** There are about 30 `async void` handlers, with typed catches for I/O only. Examples: `OnValidationDelayTick` (`YamlEditorView.xaml.cs:102`) and `OnValidate` (`XmlSchemaWorkbenchView.xaml.cs:214`). Wrap them in one helper that catches, logs and reports.
- **CQ-X-2 · Medium-Low · CancellationToken flow.** None of the file helpers accept a token (`ToolFiles.cs:15, 57`; `XmlWorkspaceFiles.cs:24, 42, 69`; `YamlEditorFiles`). In Core only `AnalyzeCSharp` does. A superseded 4 MB JSON analysis runs to completion while holding the semaphore.
- **CQ-X-3 · Medium-Low · Per-keystroke full-text copies before the debounce.**
  - JSON: `var snapshot = JsonInput.Text` (`JsonSchemaView.JsonEditor.cs:122`).
  - C#: `activeCSharpFile?.Buffer.Text` and a snapshot of every buffer (`JsonSchemaView.CSharpFiles.cs:239, 249`).
  - XML: four or more `XmlEditor.Text` materialisations per change (`XmlSchemaWorkbenchView.xaml.cs:87–101`, `RefreshResult`, `XmlHasChanges`).
  - YAML does it correctly, taking the snapshot after the timer.
  - Fix: use `Document.TextLength` for guards and `Document.CreateSnapshot()` after the delay.
- **CQ-X-4 · Low · Output flicker.** Each edit immediately blanks the outputs. C# clears the preview, the root combo and the markers (`JsonSchemaView.CSharpAnalysis.cs:38–41`). XML calls `UpdateGeneratedSchemas([])` (`:93`). JSON calls `SetJsonDiagnostic(null)`, which toggles the "Go to error" button's visibility (`JsonSchemaView.JsonEditor.cs:109`). Mark results stale instead and replace them when the new result arrives.
- **CQ-X-5 · Low · Hard-coded syntax colours, in three copies.** `CodeEditor.cs:141–153`, `XmlWorkbenchEditor.cs:140–148`, and the YAML XSHD (`YamlSourceEditor.cs:24–29`). They are skipped in High Contrast but cannot follow a theme change. Move them to theme resources.
- **CQ-X-6 · Info.** `SystemParameters.StaticPropertyChanged +=` in `Loaded` has no preceding `-=` (`CodeEditor.cs:94`, `XmlWorkbenchEditor.cs` `OnLoaded`, `YamlSourceEditor.cs:128`). A repeated `Loaded` would leave a static subscription behind.

### Briareus.JsonSchema.Core
- **CQ-CORE-1 · Medium-Low · Magic numbers.** System.Text.Json enum values are compared as integers: `== 1`, `is 1 or > 3`, `ignore > 3`, `& 2`, `& 1`, `& 4` (`CSharpSchemaInference.cs:202, 208, 233, 250, 500, 507`). Limits 128, 512, 64, 96 and 4096 are repeated inline. Use named constants.
- **CQ-CORE-2 · Low · Nullability suppressions.** `type = eligible!` returns null through a non-nullable `out` (`CSharpSchemaInference.cs:309–323`). `(JsonObject)root["$defs"]![…]!` (`CSharpSchemaExample.cs:29–31`).
- **CQ-CORE-3 · Low.** `FormatException` is the domain exception for every conversion failure. A dedicated exception type would let callers stop catching `Exception`.
- **CQ-CORE-4 · Low · Culture.** `int.TryParse(token, out index)` uses the current culture (`JsonSchemaStructure.cs`, `TryArrayIndex`). A Core message is formatted with `:N0` (`JsonEditorOperations.cs:21`). Both are harmless for ASCII digits; use `CultureInfo.InvariantCulture` for parsing.
- **CQ-CORE-5 · Low · Roslyn usage.** A new `CSharpCompilation` is built on every pause with no incremental reuse (`CSharpSourceAnalysis.cs:77`). `DescendantNodes()` walks method bodies to find type declarations (`:143`).
- **CQ-CORE-6 · Info.** `RemoveLastBlankLine` allocates the whole builder string for each declaration (`CSharpModelGenerator.cs:557`). `Infer` deep-clones the root keywords (`JsonSchemaOperations.cs:36`).

### Briareus.Tools.JsonSchema
- **CQ-JSON-1 · Low.** UI text used as state: literal `"Enter sample JSON before saving."` twice and `StartsWith(SampleJsonErrorPrefix)` (`JsonSchemaView.CSharpAnalysis.cs:158, 183–184`).
- **CQ-JSON-2 · Low.** The 4 Mi limit is defined four times (`JsonSchemaView.xaml.cs:18`; `ToolFiles.cs:9–10`; `JsonEditorOperations.cs:9`). Messages say "four million" for 4,194,304.
- **CQ-JSON-3 · Low · Law of Demeter.** `status.Parent is ScrollViewer` (`JsonSchemaView.xaml.cs:245`) and deep AvalonEdit chains.
- **CQ-JSON-4 · Low.** `MessageBox.Show` without an owner (`JsonSchemaView.CSharpFiles.cs:124`). `CSharpWorkspaceFile.DisplayName` is mutable and does not notify, so the list is rebuilt with `ItemsSource = csharpFiles.ToArray()` (`:192`).

### Briareus.Tools.XmlSchema
- **CQ-XML-1 · Low.** `Window.GetWindow(this)` is passed straight to `ShowDialog` and `MessageBox.Show` (`XmlSchemaWorkbenchView.Files.cs:43, 132, 137, 152, 213, 220, 233`). JSON and YAML guard a null owner.
- **CQ-XML-2 · Low.** `int.TryParse(sourceUri.AsSpan(…), out var index)` omits the invariant culture (`XmlSchemaOperations.cs:367`). The catch filter lists `InvalidDataException` although it is already an `IOException` (`XmlSchemaWorkbenchView.Files.cs:231`).
- **CQ-XML-3 · Low.** The unused pattern variable `item` in `OnValidationSchemaSelected`. Records in a plain `List<T>` `ItemsSource` are replaced without change notification (`XmlSchemaWorkbenchView.xaml.cs:198`).
- **CQ-XML-4 · Low.** The project lacks `GenerateDocumentationFile`; so does Tools.JsonSchema. Core and YAML have it.

### Briareus.Tools.YamlEditor
- **CQ-YAML-1 · Low.** `ConfigureAwait(false)` is applied to two awaits only (`YamlEditorFiles.cs:30, 65`).
- **CQ-YAML-2 · Info.** The dirty-state model built on `UndoStack.IsOriginalFile` with a `PropertyChanged` subscription is the cleanest of the three; standardise on it.

---

## Documentation & Naming

### Cross-cutting
- Summary coverage is complete and the comments explain intent rather than restate code.
- Gaps: private fields (8 of 137 documented), 9 enum members, and `<param>`/`<returns>` on most non-public members.
- `docs\architecture.md` covers YAML design, XML design and conversion semantics. It does not record:
  - the decision to keep logic in code-behind;
  - why editor and file code is duplicated per plugin;
  - the numeric limits;
  - the XML-namespace limitation;
  - the differing unsaved-change policies.
- Readability is good: file-scoped namespaces, blank lines between logical blocks, short methods outside the hotspots listed in Metrics. Lines over 130 characters: Core 24 (longest 172), JSON 10 (163), XML 5 (144), YAML 11 (170). Help text sits in single 400 to 500 character XAML `Text` attributes.
- No analyzers or `TreatWarningsAsErrors`; `.editorconfig` has formatting rules only.

### Briareus.JsonSchema.Core
- `private const string Json = "System.Text.Json.Serialization."` and `Annotations` read like values, not namespace prefixes (`CSharpSchemaInference.cs:11–12`). Suggest `JsonAttributeNamespace`.
- `JsonSchemaOperations.Draft` is a URI; `Draft202012Uri` would be clearer.

### Briareus.Tools.JsonSchema
- `ToolFiles` and `LatestComputation` are generic names. Suggest `TextFileStore` and `LatestRequestRunner`.
- Handlers are named without an `On` prefix (`OpenJson`, `SaveCSharp`); XML and YAML use `OnOpenXml` and `OnOpenClicked`.
- `ToolFiles` declares `public` members in an `internal` class.

### Briareus.Tools.XmlSchema
- Single-line enum `{ Xml, Schema, Inference }` with undocumented members.
- `shell`, `inferenceWork` and `validationWork` are clear.
- AutomationId `XmlDocumentTab` is misleading.

### Briareus.Tools.YamlEditor
- Naming is consistent (`On…Clicked`, `…Label`).
- `YamlValidator.cs` would read better as three files.

---

## UI/UX & Accessibility

### Cross-cutting consistency

| Aspect | JSON | XML | YAML |
|---|---|---|---|
| Leave editor with keyboard | Tab (Ctrl+Tab in C#) | Tab | Ctrl+Tab |
| Indent | Ctrl+I, undocumented (Tab in C#) | none | Tab |
| Find (Ctrl+F) | C# editor only | all three editors | yes |
| Error navigation | F8, "Go to error" / "Next error" | F8, "Go to issue" | F7 then Enter, "Go to source"; no F8 |
| Validate | automatic | Ctrl+Enter | F7 |
| File shortcuts | none | Ctrl+O, Ctrl+S, Ctrl+Shift+S; no Ctrl+N | Ctrl+N, O, S, Shift+S |
| Access keys | none on buttons | all buttons, duplicates | all buttons, unique |
| Caret label | "Ln 1, Col 1" | "Ln 1, Col 1" | "Line 1, column 1" |
| File-error surface | status text | modal MessageBox | status text |
| Dirty indicator | none | "name · Unsaved changes" | separate "Unsaved changes" label |
| Button icons and help icon | no | yes | yes |
| Tab style | theme | theme | custom `YamlTab` |
| Heading font and margins | 29; 28,22,28,22 | 30; 28,22,28,20 | 30; 28,20,28,20 |

**UX-X-1 · Medium · Consistency.** Adopt one keyboard model, one vocabulary (pick "error" or "issue") and one set of file commands.

**UX-X-2 · Low · Find panel theming.** XML and YAML install AvalonEdit's default `SearchPanel` with only the marker brush set (`XmlWorkbenchEditor.cs:31–32`; `YamlSourceEditor.cs:57–58`). JSON's C# editor uses a themed template (`JsonSchemaView.xaml:66–95`). Share the template.

**UX-X-3 · Low · Focus indication.** Focus on JSON and XML panes is a 1 px border colour change; YAML has none around the editor. Add a non-colour cue such as a thicker border.

All three status lines are live regions (`AutomationProperties.LiveSetting="Polite"` plus `LiveRegionChanged`), and tooltips appear on disabled buttons through the host theme.

### Briareus.Tools.JsonSchema
- **UX-JSON-1 · Medium-Low · Colour alone.** `SetStatus` marks errors only by switching to `ErrorBrush` (`JsonSchemaView.xaml.cs:238`). JSON syntax errors read "Line 2, column 16: …", and Schema-to-C# errors are the bare message. Prefix "Error:" or add an icon, as the YAML list does.
- **UX-JSON-2 · Medium-Low · Access keys.** None of the 15 buttons or 3 tabs has a mnemonic.
- **UX-JSON-3 · Low · Fixed widths.** `CSharpRootType Width="208"` and `CSharpFileList Width="145"` (`JsonSchemaView.xaml:265, 309`). Qualified type names, and full paths shown for duplicate file names, are truncated with no per-item tooltip. Use `MinWidth`/`MaxWidth` and an item tooltip.
- **UX-JSON-4 · Low.** There is a GridSplitter only on the C# tab; the other two tabs have fixed 50/50 panes. The splitter has no AutomationId.
- **UX-JSON-5 · Low.** Find-panel glyph buttons are 26×28, below the theme's 34 minimum (`:81–88`).
- **UX-JSON-6 · Low.** All three expanders are named "Workflow help"; only HelpText differs. The Ctrl+I indent key appears in no tooltip or help text.
- **UX-JSON-7 · Low.** `CSharpFileCount` carries the full path list in a tooltip on a non-focusable TextBlock (`JsonSchemaView.CSharpFiles.cs:196`), so keyboard users cannot reach it.
- **UX-JSON-8 · Info.** Good empty-state status messages, "Read-only" and "Editable" captions, a Level 1 heading, and `Label Target` on both combo boxes.

### Briareus.Tools.XmlSchema
- **UX-XML-1 · Medium-Low · Duplicate access keys.** `_Open XML…` and `_Open XSD…` are both O (`XmlSchemaWorkbenchView.xaml:109, 190`). `Sa_ve XSD copy…` and `_Validate XML` are both V in the same tab (`:196, 211`).
- **UX-XML-2 · Low-Medium · Unlabelled inputs.** `SchemaSelector` and `ValidationSelector` have an automation name and a tooltip but no visible label (`:149, 201`).
- **UX-XML-3 · Low · No confirmation after saving.** Saving XML, a single generated XSD or an XSD copy changes only the file-name caption or nothing at all (`XmlSchemaWorkbenchView.Files.cs:99–104, 125, 194–200`). The multi-file export shows a MessageBox. Announce "Saved …" in the status line.
- **UX-XML-4 · Low.** The DTD rejection text is the framework's developer message, "…set the DtdProcessing property on XmlReaderSettings to Parse…" (probe). Replace it with "DTDs are not supported in this workspace."
- **UX-XML-5 · Low.** The unkeyed `ListBoxItem` style has no theme base, so selection and focus visuals are WPF defaults on a dark surface (`:243–246`). The schema set is exported to a folder named `Schema set <12 hex>` that the user cannot name (`XmlWorkspaceFiles.cs:74`).
- **UX-XML-6 · Low.** No inline squiggles; JSON and YAML have them. The help Expander has no AutomationId. No Ctrl+N.
- **UX-XML-7 · Info.** Diagnostics carry "Error" or "Warning" in words with an origin and a position. The file label trims with a tooltip. Level 2 pane headings.

### Briareus.Tools.YamlEditor
- **UX-YAML-1 · Low.** The Validation tab sets an explicit `AutomationProperties.Name="Validation"`, so the error-count badge in the header is not exposed to assistive technology (`YamlEditorView.xaml:194–206`). The status-bar glyph is the same shield for valid and invalid states; only its colour changes.
- **UX-YAML-2 · Low.** Open shows the file picker first and asks about the unsaved draft afterwards (`YamlEditorView.xaml.cs:283–304`). XML asks first.
- **UX-YAML-3 · Low.** "Checking YAML…" followed by the result is announced on every typing pause; consider announcing only when the outcome changes.
- **UX-YAML-4 · Info.** This is the most complete of the three screens. Every control has a tooltip, name and id. Access keys are unique. The selected tab has a non-colour cue (a 3 px border). Diagnostic rows have Name, HelpText and ToolTip. Empty states are explicit ("No YAML documents"). Controls are disabled during file operations.

---

## Testing

### Cross-cutting
- **TEST-X-1 · Medium · UI tests skip silently.** `DesktopFactAttribute` sets `Skip` when `BRIAREUS_DESKTOP_EXE` is unset, so a CI run reports green with no UI coverage. Fail when a CI variable is present.
- **TEST-X-2 · Medium · UI tests bypass the keyboard and close paths.** Input goes through the UIA Value pattern, so Tab trapping, Ctrl+Tab, F7, F8, Ctrl+S and access keys are never exercised. `DocumentEditorWorkflowTests` kills the process (`discardUnsavedChanges: true`), so unsaved-change prompts are never tested. Open and Save in XML and YAML are untested end to end.
- **TEST-X-3 · Medium · No unit tests for UI-adjacent logic.** `LatestComputation`, `JsonIndentationStrategy`, `JsonInputEditor` and `EditorErrorAdornment` have no references in the test projects. View logic has none by construction (ARCH-1).
- Polling uses `Retry` with 10 to 35 second timeouts and descriptive failure messages. `ChooseFile` depends on Win32 dialog internals (`#32770`, ids `1148` and `1`), which is the likeliest source of flakiness.
- Names follow `Method_Behavior`, except in `XmlSchemaOperationsTests` (for example `InfersAndValidatesTheSample`). Some tests chain several act and assert phases, such as `AnalyzeCSharp_ReportsSyntaxErrorAndRegeneratesFromCorrection` and `CSharpEditor_GeneratesSchemaAndRecoversFromSyntaxError`.

### Briareus.JsonSchema.Core
- **Solid:** `JsonEditorOperationsTests` covers UTF-16 columns, all three line endings, surrogates, duplicate keys, the depth limit and offset mapping. `CSharpWorkspaceAnalysisTests` asserts exact offsets and the diagnostic cap. Inference is checked against an independent validator (JsonSchema.Net). `GeneratedCodeTests` compiles the output and round-trips it.
- **Gap, generator (Medium).** Two tests cover about 580 lines. There are no cases for:
  - enums, nullable unions (CORE-1), `$defs`, `$anchor`, `anyOf` with null, `allOf`;
  - dictionaries, `additionalProperties: false`, formats, the root `…Document` wrapper;
  - name collisions and reserved names, leading digits, non-ASCII names, description escaping;
  - cycle errors and the 512 and 128 limits;
  - unsupported dialects and `$dynamicRef`.
- **Gap, C# to schema (Medium).** One happy-path test covers about 610 lines. Nothing covers `Range`, `StringLength`, `MinLength`, `MaxLength`, `JsonRequired`, `JsonInclude`, number handling, enum converters, extension data, collections, inheritance and overrides, records, recursion, unsupported types, or the example generator.
- **Gap, inference.** No cases for `1.0`, `1e2`, big integers or the depth boundary (CORE-3).
- **Weak assertions:** `Infer_RejectsMalformedJson` accepts any exception. `ToCSharp_RejectsRemoteReference` checks only that the message contains "reference".

### Briareus.Tools.JsonSchema
- `ToolFilesTests` has two positive tests. Missing: the 4 MiB limit, the 64-file limit, the combined-character limit, invalid UTF-8, temp-file cleanup on failure, and BOM behaviour.
- Nine FlaUI workflows cover formatting, diagnostics, schema transfer, multi-file drafts and real file dialogs.

### Briareus.Tools.XmlSchema
- **Solid:** inference, multi-namespace output, import resolution, DTD and include rejection, depth, and root-declaration enforcement.
- **Gap:** `xml:lang` (XML-1), `WriteSchemaSetAsync` (no tests), `SelectWriteEncoding` branches, BOM round-trips, legacy code pages, mislabelled encodings (XML-2), the 50-diagnostic cap, the 16-schema limit, duplicate target namespaces, warnings and cancellation.
- `Assert.True(diagnostics.Count >= 2)` is loose.
- The file round-trip test lives in `XmlSchemaOperationsTests`.

### Briareus.Tools.YamlEditor
- **Solid:** `YamlValidationTests` has 42 theory cases across document counting, syntax errors, equivalent keys, limits and cancellation. `YamlEditorFileTests` proves byte-exact round-trips and an atomic failure path.
- **Gap:** the event-count limit, direct tests for `YamlStreamScanner`, message content (YAML-1), and the read-side size limit, invalid UTF-8 and changed-file paths.

---

## Strengths

- **Hardened parsing everywhere.** See the Security section for the specific settings in each project.
- **Injection-safe code generation.** `SymbolDisplay.FormatLiteral`, escaped XML documentation, sanitised and de-duplicated identifiers, and reserved type and inherited-member names (`CSharpModelGenerator.cs:11–21, 493–547`).
- **Careful numeric and position logic.** `IsInteger` works on the raw token without rounding (`JsonExampleInference.cs:100–143`). Byte-to-UTF-16 diagnostic mapping handles CR, LF, CRLF and surrogates (`JsonEditorLocations.cs`). YAML key identity follows the 1.2 core schema with exact integer and float normalisation (`YamlScalarIdentity.cs`).
- **Source-preserving formatter.** It changes only whitespace, keeps number spellings and escapes, and is applied as one undoable edit with caret mapping (`JsonEditorText.cs`; `JsonInputEditor.ApplyFormat`).
- **Sound stale-result handling.** Token plus snapshot comparison (`JsonSchemaView.JsonEditor.cs:146`), a revision counter (`JsonSchemaView.CSharpAnalysis.cs:29, 63`), and `ReferenceEquals` guards on CTS fields in XML and YAML.
- **Atomic saves in all three tools.** XML preserves the declared or original encoding and BOM (`XmlWorkspaceFiles.cs:168–182`). YAML preserves bytes exactly and detects concurrent file growth (`YamlEditorFiles.cs:28–34`).
- **Accessibility groundwork.** 62 of 62 interactive controls have tooltips. Live-region status lines, AutomationIds, a read-only-aware UIA Value provider, High Contrast awareness, tooltips on disabled buttons through the theme, and help on every screen.
- **Thoughtful details.** `OnTabChanged` filters bubbled `SelectionChanged` events (`XmlSchemaWorkbenchView.xaml.cs:252–258`). The XML open path re-confirms if the user typed during the read (`XmlSchemaWorkbenchView.Files.cs:49–56`). YAML saves before an accepted close.

---

## Top 10 prioritized recommendations

1. **Fix CORE-1** (nullability of cached generated types). Add a compile-and-round-trip test matrix for the generator covering enums, nullable unions, `$defs`, cycles and naming collisions.
2. **Fix XML-1 and XML-2.** Bundle a local XML-namespace schema for inference and validation and remove the diagnostic suppression at `XmlSchemaOperations.cs:289`. Reject or correct UTF-16 and UTF-32 declarations that contradict the bytes.
3. **Close the data-loss gap in the JSON tool** (JSON-1). Add a host contract for unsaved changes (ARCH-3) so that all tools prompt identically on replace and on exit.
4. **Extract shared infrastructure** (ARCH-2): one editor base with peer, colours and markers; one encoding-aware atomic text-file store; one debouncer; one status presenter; one find-panel template.
5. **Introduce view models** (ARCH-1). Split `JsonSchemaView` by tab and move workflow state out of control properties, with commands and bindings in place of `IsEnabled` and status-text checks.
6. **Harden async flows.** Add a common safe-handler wrapper and a global dispatcher handler (SEC-X-1, CQ-X-1). Surface inference faults (XML-4). Thread `CancellationToken` through Core and the file helpers (CQ-X-2).
7. **Remove avoidable work.** Replace `JsonElement` keys with an identity comparer or ids (CORE-2). Take text snapshots after the debounce (CQ-X-3). Stop blanking outputs on every keystroke (CQ-X-4).
8. **Unify UX and accessibility.** Standardise the keyboard model and vocabulary (UX-X-1). Add access keys to JSON and de-duplicate XML's. Label the XML combo boxes. Add a non-colour error cue to JSON status. Normalise error messages (JSON-3, JSON-6, UX-XML-4, YAML-1). Fix Ctrl+S scoping (XML-3).
9. **Polish Core correctness.** Writer depth (CORE-3), `Range` and `MaxLength` mapping (CORE-4, CORE-5), large integers (CORE-6), empty-object and non-ASCII naming (ARCH-CORE-5), named constants (CQ-CORE-1), and removal of the legacy API (ARCH-CORE-2).
10. **Strengthen testing.** Unit-test `LatestComputation`, the file-helper negative paths, `WriteSchemaSetAsync` and `YamlStreamScanner`. Add keyboard and unsaved-prompt UI tests. Make UI tests fail rather than skip in CI (TEST-X-1). Record the code-behind, duplication and limits decisions in `docs\architecture.md`.
