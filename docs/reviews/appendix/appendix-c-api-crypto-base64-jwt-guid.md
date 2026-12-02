> **Status of this document.** This is a delegated, read-only sub-review. Its author read the code but did not build, test or run the application.
> Treat every finding here as **reported, not independently verified**, unless it is listed below or in the main report (`../briareus-review.md`).
> Where this document and the main report disagree, the main report reflects what was actually run.
>
> **Checked against the code or by running, after this was written:**
> - **JWT-B1:** the encoder configured in `JwtDecoder` was run and does emit right-to-left override and zero-width characters raw while escaping quotes and angle brackets. A crafted token was not pushed through the viewer itself.
> - **GUID-B1 was reproduced** (`0X` prefixes).
> - **The encryption envelope** was read in full a second time; that reading found no flaw and agrees with the analysis here. It is a careful read, not a formal audit.
> - **CRY-B1, CRY-B2, API-B1, API-B2, API-B4 and API-B5** were confirmed by reading.
> - Nothing else in this document was independently checked.

# Code review: API Client, Cryptography, Base64, JWT and GUID Generator plugins

## Summary

I read every `.cs`, `.xaml`, `.csproj` and `tool.json` in the five plugin folders, the eleven test files, and the relevant parts of `docs\architecture.md`, `README.md` and `Samples\*\README.md`. For context I also read `Briareus.Contracts`, and `MainWindow.xaml.cs`, `App.xaml.cs`, `ThemeAccessibility.cs` and `Theme\WorkspaceTheme.xaml` in `Briareus.Desktop`. Nothing was modified, built or launched.

- **Severity overall:** there are no Critical or High findings; the most serious are Medium. The engineering baseline is good: bounded inputs everywhere, a sound encryption envelope, redirects and cookies off, atomic writes, and near-complete `///` summaries.
- **How findings were verified:** everything was confirmed by reading the code. Three framework behaviours were also probed with read-only one-liners:
  - JSON encoder output, on the installed .NET 11 runtime (`pwsh` 7.7).
  - `Guid.ToString("X").ToUpperInvariant()`, in Windows PowerShell 5.1.
  - The absence of `RegisterProvider` and `DispatcherUnhandledException`, by grep over `src`.
- **Not runtime-verified:** a few findings depend on WPF or external-tool behaviour I could not observe; each is marked *not runtime-verified*.

The most important issues:

| # | Tool | Sev. | Issue |
|---|---|---|---|
| 1 | API Client | Medium | The formatted JSON preview escapes all non-ASCII text (`東京` becomes `\u6771\u4EAC`), and Format is on by default. |
| 2 | JWT | Medium | The display encoder escapes `' " + & < >` and backtick, but passes bidi and zero-width control characters through raw. That hurts readability and allows visual spoofing of claims. |
| 3 | Cryptography | Medium | Switching to another tool cancels a running hash, encrypt or decrypt. |
| 4 | API Client | Medium | A draft containing `Authorization: Bearer {{token}}` cannot be saved, although the UI hint tells the user to do exactly that. |
| 5 | API Client | Medium | Loading a request from History, Imported or Open wipes session variables and credentials. |
| 6 | API Client | Medium | Server-sent-event responses never show status or headers, and the capture is discarded on cancel or timeout. |
| 7 | Cryptography | Medium | No passphrase confirmation, reveal or minimum length on encrypt; the raw key is copied to the clipboard with no history exclusion. |
| 8 | All | Medium | No MVVM: all logic sits in code-behind, with enums cast from `SelectedIndex`. |
| 9 | All | Medium | The atomic-write routine is implemented four times with different semantics; status and runner helpers are duplicated five times. |
| 10 | All | Medium | Errors are distinguished from normal status only by brush, and in High Contrast `ErrorBrush` maps to `WindowText`. `AutomationId` coverage is 40 of 119 controls. |

## Metrics

All paths below are relative to `C:\Dev-Area\ChatGPT Projects\Briareus\src\`. Line counts are physical lines.

### C# files

"Doc" columns are `documented/total` for `///`. "Fields" includes constants. "Long methods" are those over 40 lines, signature to closing brace.

| File | Lines | Types | Types doc | Methods doc | Props doc | Fields doc | Enum members doc | Long methods |
|---|---|---|---|---|---|---|---|---|
| `Briareus.Tools.ApiClient\ApiClientTool.cs` | 20 | 1 | 1/1 | 1/1 | 3/3 | – | – | – |
| `…\ApiClientTransport.cs` | 455 | 1 | 1/1 | 18/18 | – | 0/4 | – | `Build` L62–141 (80); `ApplyAuthentication` L345–401 (57); `BuildMultipart` L258–305 (48) |
| `…\ApiClientView.xaml.cs` | 632 | 2 | 2/2 | 38/38 | 1/1 | 0/8 | – | `RunAsync` L560–609 (50); `OnSend` L250–297 (48) |
| `…\ApiPostmanImport.cs` | 287 | 2 | 2/2 | 15/15 | – | 0/3 | – | `ReadBody` L196–248 (53) |
| `…\ApiRequestDraft.cs` | 163 | 8 | 8/8 | 4/4 | 3/3 | 1/4 | 19/19 | – |
| `…\ApiRequestInputs.cs` | 274 | 3 | 3/3 | 15/17 | – | 0/3 | – | – |
| `…\ApiResponseInspector.cs` | 255 | 1 | 1/1 | 9/9 | – | 0/3 | – | `DisplayBody` L16–61 (46) |
| `Briareus.Tools.Cryptography\CryptographyEnvelope.cs` | 364 | 5 | 5/5 | 16/16 | – | 0/10 | 6/6 | `ProcessRecordsAsync` L132–191 (60); `CreateCipher` L267–307 (41) |
| `…\CryptographyHashes.cs` | 222 | 7 | 7/7 | 19/19 | 1/1 | 0/2 | – | `HashAsync` L37–82 (46) |
| `…\CryptographyText.cs` | 163 | 4 | 4/4 | 6/6 | – | 1/4 | 13/13 | – |
| `…\CryptographyTool.cs` | 20 | 1 | 1/1 | 1/1 | 3/3 | – | – | – |
| `…\CryptographyView.xaml.cs` | 655 | 7 | 7/7 | 38/38 | 5/5 | 0/10 | – | `OnTransform` L332–393 (62); `RunAsync` L518–564 (47) |
| `Briareus.Tools.Base64\Base64Codec.cs` | 195 | 1 | 1/1 | 10/10 | – | 2/6 | – | – |
| `…\Base64ConverterTool.cs` | 20 | 1 | 1/1 | 1/1 | 3/3 | – | – | – |
| `…\Base64ConverterView.xaml.cs` | 553 | 3 | 3/3 | 30/30 | – | 0/8 | 5/5 | `ConfigureMode` L432–481 (50); `OnSaveClicked` L227–268 (42) |
| `…\Base64Images.cs` | 322 | 3 | 3/3 | 15/15 | – | 0/5 | 0/6 | `CheckGifFrames` L178–218 (41) |
| `Briareus.Tools.Jwt\JwtDecodeResult.cs` | 12 | 1 | 1/1 | – | 4/4 (`<param>`) | – | – | – |
| `…\JwtDecoder.cs` | 214 | 1 | 1/1 | 9/9 | – | 1/7 | – | `Decode` L30–70 (41) |
| `…\JwtTokenKind.cs` | 20 | 1 | 1/1 | – | – | – | 5/5 | – |
| `…\JwtViewerTool.cs` | 20 | 1 | 1/1 | 1/1 | 3/3 | – | – | – |
| `…\JwtViewerView.xaml.cs` | 132 | 1 | 1/1 | 8/8 | – | 0/4 | – | `OnTokenInputChanged` L24–71 (48) |
| `Briareus.Tools.GuidGenerator\GuidBatch.cs` | 45 | 1 | 1/1 | 2/2 | – | 1/2 | – | – |
| `…\GuidGeneratorTool.cs` | 20 | 1 | 1/1 | 1/1 | 3/3 | – | – | – |
| `…\GuidGeneratorView.xaml.cs` | 153 | 1 | 1/1 | 9/9 | 1/1 | 0/3 | – | – |

Documentation totals per tool:

| Tool | Types | Methods + ctors | Properties | Fields/consts | Enum members |
|---|---|---|---|---|---|
| API Client | 18/18 | 100/102 | 7/7 | 1/25 | 19/19 |
| Cryptography | 24/24 | 80/80 | 9/9 | 1/26 | 19/19 |
| Base64 | 8/8 | 56/56 | 3/3 | 2/19 | 5/11 |
| JWT | 5/5 | 18/18 | 3/3 (+4 record params) | 1/11 | 5/5 |
| GUID | 3/3 | 12/12 | 4/4 | 1/5 | – |
| **Total** | **58/58** | **266/268** | **26/26** | **6/86** | **48/54** |

Caveats on the documentation numbers:

- The two undocumented methods are the `[GeneratedRegex]` partials `VariableReference()` and `VariableName()` in `ApiRequestInputs.cs` L153–157.
- The six undocumented enum members are `Base64Images.RasterFormat` L315–320.
- The docs are summaries only. `<returns>` appears once in all five tools (`JwtDecoder.cs` L29). Every `<param>` is on a record declaration except that same method. There are no `<remarks>`.
- Eighteen positional record properties in Cryptography have no `<param>`: `CryptoAlgorithm` (3), `CryptoHashResult` (5), `EnvelopeHeader` (4), `Choice<T>` (2), `HashRow` (1), `CipherResult` (3).
- `Briareus.Tools.Jwt.csproj` is the only one of the five without `<GenerateDocumentationFile>`.

### XAML files

"Interactive" counts Button, TextBox, PasswordBox, ComboBox, CheckBox, ListBox, DataGrid, TabItem and Expander outside `Resources`.

| File | Lines (blank) | Longest line / lines >140 | Interactive | ToolTip | Explicit `AutomationProperties.Name` | `AutomationId` | Help |
|---|---|---|---|---|---|---|---|
| `Briareus.Tools.ApiClient\ApiClientView.xaml` | 422 (2) | 415 / 89 | 56 | 56/56 | 33/56 (23 more via Content/Header) | **5/56** | Yes, L209 |
| `Briareus.Tools.Cryptography\CryptographyView.xaml` | 275 (0) | 441 / 61 | 34 | 34/34 | 29/34 (+1 `LabeledBy`, 3 implicit, `CryptoRun` set in code) | **9/34** | Yes, L78 |
| `Briareus.Tools.Base64\Base64ConverterView.xaml` | 241 (8) | 435 / 2 | 14 | 14/14 | 4/14 (+2 `LabeledBy`, 5 tab headers, 3 set in code) | 13/14 | Yes, L81 |
| `Briareus.Tools.Jwt\JwtViewerView.xaml` | 114 (7) | 290 / 2 | 5 | 5/5 | 3/5 (+2 implicit) | 4/5 | Yes, L48 |
| `Briareus.Tools.GuidGenerator\GuidGeneratorView.xaml` | 141 (0) | 267 / 4 | 10 | 10/10 | 8/10 (+1 implicit; the Expander has none) | 9/10 | Yes, L37 |
| **Total** | | | **119** | **119/119** | | **40/119** | 5/5 |

Notes on the XAML numbers:

- Control mix: API Client has 20 buttons, 15 text boxes, 9 tabs, 4 combos, 3 list boxes, 2 grids, 1 password box, 1 checkbox and 1 expander. Cryptography has 11 combos, 11 buttons, 5 text boxes, 2 password boxes, 2 tabs, 1 list box, 1 expander and 1 templated checkbox that renders 13 times.
- There are no hard-coded colours, `TabIndex`, `IsDefault`, `IsCancel` or `KeyBinding` in any of the five files.
- The Base64 and JWT root `UserControl` elements have no `AutomationId`; the other three do.
- Live regions: API Client 3, Cryptography 2, the others 1 each.

### Tests

| File | Lines | Tests | Inline cases |
|---|---|---|---|
| `tests\Briareus.Tests\ApiClientTests.cs` | 213 | 7 | – |
| `…\ApiPostmanImportTests.cs` | 80 | 4 | – |
| `…\CryptographyTests.cs` | 181 | 7 | 5 |
| `…\Base64ConverterTests.cs` | 150 | 10 | 13 |
| `…\Base64ImagesTests.cs` | 111 | 6 | 5 |
| `…\JwtDecoderTests.cs` | 187 | 12 | 22 |
| `…\GuidBatchTests.cs` | 50 | 3 | 5 |
| `tests\Briareus.UiTests\Base64ConverterWorkflowTests.cs` | 72 | 2 | – |
| `…\JwtViewerTests.cs` | 58 | 1 | – |
| `…\GuidGeneratorWorkflowTests.cs` | 29 | 1 | – |
| `…\ToolSuiteWorkflowTests.cs` | 97 | 3 (2 in scope) | – |

## Confirmed Bugs

### API Client

**API-B1 · Medium · functional, README "Inspect the response body"**
- **Where:** `ApiResponseInspector.cs` L13 and L47.
- **Evidence:** `FormattedJson = new() { WriteIndented = true, MaxDepth = 64 }` has no `Encoder`, so the default encoder is used. On .NET 11, `{"city":"東京","name":"café","q":"a+b & <c>"}` serialises to `{"city":"\u6771\u4EAC","name":"caf\u00E9","q":"a\u002Bb \u0026 \u003Cc\u003E"}`.
- **Impact:** `FormatResponseBox` is `IsChecked="True"` (`ApiClientView.xaml` L381), so every JSON response with non-ASCII text, `+`, `&`, `<`, `>` or `'` is shown mangled by default. Saved bytes are unaffected.
- **Fix:** set `Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping` (the output goes to a WPF `TextBox`, not HTML), or re-indent with `Utf8JsonWriter`. Add a non-ASCII test.

**API-B2 · Medium · functional, error-message quality**
- **Where:** `ApiRequestInputs.cs` L143–147 and L205–215.
- **Evidence:** `IsVariableReference` requires `match.Length == value.Length`, so `Authorization: Bearer {{token}}` and `Cookie: sid={{sid}}` are rejected on save.
- **Impact:** the rejection message says "…or use a {{variable}} reference before saving", and the Headers-tab hint (`ApiClientView.xaml` L253) says "use a variable reference in the value". The user follows both and is still blocked. Send works; Save does not. The only workaround is to put the whole header value in a variable.
- **Fix:** accept values that contain no literal token once an optional auth-scheme word and all `{{…}}` placeholders are removed. Add a test.

**API-B3 · Medium · functional, `docs\architecture.md` L88 "server-sent event inspection"**
- **Where:** `ApiClientTransport.cs` L44–53 and L408–441; `ApiClientView.xaml.cs` L262–297.
- **Evidence:** `ApiResponse` is built only after the whole body is read. For `text/event-stream`, which normally never ends, the call can finish only by cancel or by the deadline (maximum 300 s, `ApiRequestInputs.cs` L227).
- **Impact:** in both cases `response` stays null. Status, HTTP version and headers are never shown, **Save response** stays disabled, History gets no entry, and only the last 96 KiB of preview text remains.
- **Fix:** surface status and headers as soon as they arrive, and return a partial `ApiResponse` flagged incomplete on cancel or timeout.

**API-B4 · Medium · functional/UX, README "Session holds variables and authentication for the current session"**
- **Where:** `ApiClientView.xaml.cs` L504–526 (`ApplyDraft`).
- **Evidence:** it sets `AuthenticationBox.SelectedIndex = None` and calls `AuthNameBox.Clear()`, `SecretBox.Clear()`, `VariablesBox.Clear()` and `attachments.Clear()`. It is called from `OnLoadHistory` (L466), `OnLoadImported` (L356), `OnOpen` and `OnNew`.
- **Impact:** reloading a request you just sent wipes the variables and credential it needs. The next Send fails with "Add the variable {{x}} in the Session tab."
- **Fix:** keep session state for History and Imported loads; clear only on New, or ask.

**API-B5 · Low · XAML**
- **Where:** `ApiClientView.xaml` L280.
- **Evidence:** `Text="{}"` is the XAML escape sequence, so the GraphQL variables box starts empty, not with `{}`. After **New** it shows `{}` (`ApiClientView.xaml.cs` L307–308). The first saved draft therefore has `"graphQlVariables": ""`.
- **Fix:** `Text="{}{}"`.

**API-B6 · Low · parsing**
- **Where:** `ApiRequestInputs.cs` L39–51.
- **Evidence:** the line is trimmed, the name is trimmed, but the value is `line[(index + 1)..]`.
- **Impact:** `TOKEN = abc` yields `" abc"` with a leading space; trailing spaces in form values are lost; a form field whose name starts with `#` cannot be sent because the line is treated as a comment. The doc comment claims ".env literal rules".
- **Fix:** trim around `=` for variables; for Form and Multipart bodies do not treat `#` as a comment. Add tests.

**API-B7 · Low · error message**
- **Where:** `ApiRequestInputs.cs` L96 and L156.
- **Evidence:** an unknown dynamic variable such as `{{$randomUUID}}` or `{{$isoTimestamp}}` (common in Postman imports) produces "Add the variable {{$randomUUID}} in the Session tab", but `VariableName()` forbids `$`.
- **Impact:** the instruction cannot be followed.
- **Fix:** a separate message listing the four supported dynamics.

**API-B8 · Low–Medium · import robustness**
- **Where:** `ApiPostmanImport.cs` L127; `ApiRequestInputs.cs` L224–234.
- **Evidence:** `ApiDraftFile.Validate(draft)` is called per request and throws "The draft version or one of its request fields is unsupported."
- **Impact:** one request with a body over 262,144 characters, a method over 32 characters or a URL over 8,192 aborts the whole collection import. The message does not name the request or field.
- **Fix:** catch per item, skip, and report "n of m imported; 'Folder / Name' skipped: body too large".

**API-B9 · Low–Medium · silent data loss on import**
- **Where:** `ApiPostmanImport.cs` L111–118, L166, L228, L263.
- **Evidence:**
  - Requests with non-HTTP or user-info URLs return `null`.
  - Sensitive headers, query rows and form fields are dropped, even when the value is `{{token}}`.
  - The `auth` object is never read.
  - Disabled form rows are dropped.
  - `Note` is set only for formdata, file and unknown modes.
- **Impact:** an imported OAuth token request silently loses `password` or `client_secret`; an imported API call silently loses `Authorization`. The user gets a 401 with no hint. The architecture doc mentions this; the UI does not.
- **Fix:** accumulate notes ("Authorization header removed — set it in Session", "2 requests skipped") and show them in the Imported list and status.

**API-B10 · Low · encoding**
- **Where:** `ApiResponseInspector.cs` L88–98.
- **Evidence:** no `Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)` exists anywhere in `src`. `Encoding.GetEncoding("windows-1252")`, `shift_jis`, `iso-8859-2` and similar throw, and the catch falls back to UTF-8.
- **Impact:** mojibake with no notice.
- **Fix:** register the provider once, or append "(unknown charset 'x'; shown as UTF-8)".

**API-B11 · Low · UX**
- **Where:** `ApiClientView.xaml.cs` L260.
- **Evidence:** `SetResponse(null)` runs before `SendAsync` calls `Build`.
- **Impact:** a typo in the JSON body erases the previous response.
- **Fix:** build first, then clear.

**API-B12 · Low · display**
- **Where:** `ApiResponseInspector.cs` L29; `ApiClientTransport.cs` L432–434.
- **Evidence:** the 128 KiB preview and the 96 KiB SSE tail are cut on byte offsets.
- **Impact:** a split UTF-8 sequence shows `U+FFFD` at the boundary.
- **Fix:** trim to a rune boundary.

**API-B13 · Low · dead and test-only code**
- **Where:** `ApiPostmanImport.cs` L36–38; `ApiRequestInputs.cs` L140.
- **Evidence:** `Read(string)` is used only by tests and compares a character count to a byte limit. `HasVariable` has no callers at all.
- **Fix:** delete `HasVariable`; test through a stream overload.

**API-B14 · Low · silent no-ops**
- **Where:** `ApiClientView.xaml.cs` L222, L305, L317, L336, L358, L368, L387, L468.
- **Evidence:** New, Open, Save, Import, Load and Save-response return without feedback while an operation runs; only Send is disabled (L571).
- **Fix:** disable them, or set a status.

### Cryptography

**CRY-B1 · Medium · functional, undocumented**
- **Where:** `CryptographyView.xaml` L6; `CryptographyView.xaml.cs` L575–580.
- **Evidence:** `OnUnloaded` calls `running?.Cancel()`. The shell sets `Workspace.Content = null` on every tool change (`Briareus.Desktop\MainWindow.xaml.cs` L135), so `Unloaded` fires.
- **Impact:** start encrypting a 20 GiB file, click another tool, and the operation is cancelled. On return the status just says "Cancelled." The help text (L92) does not mention it. WPF also raises `Unloaded` on OS theme changes (*not runtime-verified*).
- **Fix:** on Unloaded only clear idle secrets; let work continue and rely on `IWorkspaceShutdown`, or warn.

**CRY-B2 · Low–Medium · interoperability**
- **Where:** `CryptographyHashes.cs` L102 and L108.
- **Evidence:** the checksum manifest is joined with `Environment.NewLine`, which is CRLF on Windows.
- **Impact:** `Samples\Cryptography\README.md` says to use it "with an external verifier". GNU `sha256sum -c` treats the `\r` as part of the filename (*not runtime-verified*). The multi-algorithm form `ALG digest  file` (L107) is also not a standard format.
- **Fix:** write `\n`; use BSD style `ALG (file) = digest` for multi-algorithm output.

**CRY-B3 · Low**
- **Where:** `CryptographyView.xaml.cs` L354.
- **Evidence:** the default decrypt name is `Path.GetFileNameWithoutExtension(source) + "-decrypted"`.
- **Impact:** `report.pdf.enc` becomes `report.pdf-decrypted`, which has no usable extension.
- **Fix:** strip a trailing `.enc`; otherwise insert `-decrypted` before the extension.

**CRY-B4 · Low · error message**
- **Where:** `CryptographyView.xaml.cs` L418 and L550–553.
- **Evidence:** text-mode decrypt of a valid envelope whose plaintext is not UTF-8 throws `DecoderFallbackException`.
- **Impact:** the status shows the raw framework text "Unable to translate bytes …".
- **Fix:** catch it and say "The decrypted data is not text. Use File mode."

**CRY-B5 · Low · dead parameter**
- **Where:** `CryptographyHashes.cs` L37–40.
- **Evidence:** `length` is used only for `ThrowIfNegative`; the result uses `total`.
- **Fix:** remove it.

**CRY-B6 · Low · UX ordering**
- **Where:** `CryptographyView.xaml.cs` L346–364 versus L372.
- **Evidence:** the save dialog and overwrite confirmation come before the key is read.
- **Impact:** an empty key fails only after the user confirmed replacing a file.
- **Fix:** validate the key first.

**CRY-B7 · Low · CSV**
- **Where:** `CryptographyHashes.cs` L123–139.
- **Evidence:** only the filename is guarded against spreadsheet formulas.
- **Impact:** with Base64 digests, a value starting with `+` is read by Excel as a formula.
- **Fix:** quote and guard the digest column too.

**CRY-B8 · Low · zeroing is partial**
- **Where:** `CryptographyView.xaml.cs` L404 and L424.
- **Evidence:** only the final `MemoryStream` buffer is zeroed; the smaller buffers abandoned as it grows keep plaintext.
- **Fix:** pre-size the stream to the known length so it never reallocates.

### Base64

**B64-B1 · Low–Medium · undocumented data loss**
- **Where:** `Base64ConverterView.xaml` L6; `Base64ConverterView.xaml.cs` L49.
- **Evidence:** `Unloaded` calls `ResetWorkspace()`, so switching tools discards input and result.
- **Impact:** the help text (L96) does not say so, whereas the JWT help does. `docs\architecture.md` L132 says "The tool keeps source and output in memory".
- **Fix:** add the sentence to the help, or keep data until Clear.

**B64-B2 · Low · strictness**
- **Where:** `Base64Images.cs` L21 and L101–115.
- **Evidence:** the data-URI header must be 22 characters or fewer and exactly `data:image/<png|jpeg|gif|bmp|tiff>;base64`.
- **Impact:** `data:image/png;charset=utf-8;base64,` and `image/jpg` get a generic error.
- **Fix:** parse parameters and name the rejected media type.

**B64-B3 · Info**
- **Where:** `Base64Images.cs` L217.
- **Evidence:** a GIF with no trailer byte is rejected as "incomplete", although real decoders accept it.

I found no functional defects in `Base64Codec`.

### JWT Viewer

**JWT-B1 · Medium · functional and security (display spoofing)**
- **Where:** `JwtDecoder.cs` L21–25.
- **Evidence:** `Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)`. On .NET 11, `{"name":"O'Brien","scope":"a+b","url":"…?a=1&b=<2>","q":"say \"hi\"","tick":"`x`"}` renders as `O\u0027Brien`, `a\u002Bb`, `\u0026`, `\u003C2\u003E`, `\u0022hi\u0022`, `\u0060x\u0060`. Meanwhile `U+202E`, `U+200F`, `U+200B` and `U+00AD` are emitted raw.
- **Impact:** ordinary claims are hard to read, and an untrusted token can visually reorder or hide text in the Claims box.
- **Fix:** start from `UnsafeRelaxedJsonEscaping` and forbid format characters (`U+00AD`, `U+061C`, `U+200B–U+200F`, `U+202A–U+202E`, `U+2060–U+2069`, `U+FEFF`) so they render as `\uXXXX`. Add tests for both cases.

**JWT-B2 · Low · leniency and messages**
- **Where:** `JwtDecoder.cs` L194–206.
- **Evidence:** a token with wrapped line breaks, `=` padding, or non-canonical trailing bits all get "must use unpadded base64url encoding".
- **Fix:** strip internal whitespace, and give each case its own message.

**JWT-B3 · Low · denial of service by paste**
- **Where:** `JwtViewerView.xaml` L74–77; `JwtViewerView.xaml.cs` L37–41.
- **Evidence:** the token box has no `MaxLength` or paste guard and uses `TextWrapping="Wrap"`.
- **Impact:** a multi-megabyte paste is laid out before the limit message appears.
- **Fix:** `MaxLength = MaximumInputLength + 1`, or reuse the Base64 paste guard.

### GUID Generator

**GUID-B1 · Low**
- **Where:** `GuidBatch.cs` L39–40.
- **Evidence:** `value.ToUpperInvariant()` is applied to the whole string. "Hex fields (X)" with Uppercase gives `{0XF81D4FAE,0X7DEC,0X41D0,{0XA7,…}}`.
- **Fix:** uppercase the digits only; add a test.

### Cross-cutting

**X-B1 · Medium · async void exception handling**
- **Where:** `ApiClientView.xaml.cs` L597; `CryptographyView.xaml.cs` L550–551; `Base64ConverterView.xaml.cs` L333–335; `GuidGeneratorView.xaml.cs` L108; `JwtViewerView.xaml.cs` L61.
- **Evidence:** all 17 `async void` handlers use allow-list exception filters. Base64 omits `InvalidOperationException`; GUID catches only `IOException` and `UnauthorizedAccessException`; JWT catches only `OperationCanceledException`. No `DispatcherUnhandledException` handler exists in `src`.
- **Impact:** any other exception type terminates the whole shell, along with unsaved work in other tools.
- **Fix:** add a final `catch (Exception ex) when (ex is not OutOfMemoryException)` that sets a status; add a host handler.

## Security

### API Client

- **S-API1 · Medium · secrets persisted to disk.** `EnsureNoLiteralCredentialFields` (`ApiRequestInputs.cs` L205–221) checks only headers, query rows and the URL query.
  - Bodies are saved verbatim: form `client_secret=…`, JSON passwords, GraphQL variables.
  - The name list (L131–138) misses `x-functions-key`, `ocp-apim-subscription-key`, `x-amz-security-token`, `private-token`, `auth`, `key`, `passwd`, `sessionid`, `sig` and `code`.
  - The Save tooltip, "Save the request without session values", may give false assurance.
  - Fix: run the predicate over Form and Multipart body fields, warn on likely secrets in JSON, and extend the list.
- **S-API2 · Low · session secrets handling.**
  - `VariablesBox` is a plain `TextBox` (`ApiClientView.xaml` L339) showing `.env` secrets in clear text.
  - The API Client has no `Unloaded` handler, so credentials stay in the cached view for the app's lifetime; Cryptography, JWT and Base64 clear theirs.
  - `VariablesBox.Clear()` (L522) does not disable undo. JWT (L88–90) and Base64 (L424–426) do so explicitly, which suggests Ctrl+Z could restore the text (*not runtime-verified*).
- **S-API3 · Low · the HTTPS-for-credentials rule is name-heuristic.** `ApiClientTransport.cs` L73–78: a secret in `X-Custom-Auth` or in a body goes over plain HTTP unchallenged.
- **S-API4 · Low · redaction has no opt-out.** `ApiClientTransport.cs` L448–454 always shows `Set-Cookie: [redacted]`, so cookie-based APIs cannot be debugged.
- **S-API5 · Info · zeroing is cosmetic.** `ZeroMemory(credential)` (L399) clears the Basic byte array while the Base64 string and `SecretBox.Password` string (`ApiClientView.xaml.cs` L258) stay on the heap.
- **Verified good:**
  - Transport: redirects off, cookies off, default TLS validation (L26–33).
  - Header and method values are validated as tokens with no CR/LF (L324–343, L404–405), so header injection is blocked.
  - Embedded URL credentials and fragments are rejected (L144–156).
  - XML parsing has DTDs prohibited and no resolver (L224–233).
  - Sizes are bounded: 32 MiB response, 64 MiB upload, 2 MiB draft, 8 MiB collection.
  - No path traversal: all paths come from file dialogs.

### Cryptography

The envelope design is sound. I traced the following in `CryptographyEnvelope.cs`:

- **Layout:** 60-byte header of magic(8), version(1), cipher(1), KDF(1), reserved(1), iterations(4), chunk size(4), length(8), salt(32) (L200–209).
- **Key uniqueness:** a fresh 256-bit salt per envelope feeds Argon2id, PBKDF2 or HKDF (L267–307), so the counter nonce `0⁸‖index` is unique per key (L141–148).
- **Authenticated data:** each record authenticates the header, its index and its length (L138–150). Combined with the exact file-length check (L233) and the trailing-byte check (L170–173), this defeats reordering, truncation, extension and header tampering.
- **Empty plaintext:** still authenticates one record (L239).
- **KDF parameters:** validated against constants before derivation (L226–231), so a hostile file cannot dictate cost. Argon2id uses 64 MiB, t=3, p=1; PBKDF2-SHA256 uses 600,000 iterations.
- **Tag and errors:** tag size is explicit (L327). The failure message is the same for a wrong key and for corruption (L42).
- **Publication:** file decryption verifies every record before writing, then stages and renames (L92–99).

Findings:

- **S-CRY1 · Medium · passphrase UX safety.** Encrypt has one masked field with no confirmation or reveal (`CryptographyView.xaml` L211). The passphrase is cleared on run (`CryptographyView.xaml.cs` L301 and L372), and a 1-byte secret is accepted (`CryptographyEnvelope.cs` L269). A typo produces a file nobody can open. Fix: a confirm field in Encrypt mode, an optional reveal, and a length hint.
- **S-CRY2 · Low–Medium · clipboard exposure.** `OnCopyNewKey` (`CryptographyView.xaml.cs` L305–318) puts the key on the clipboard with plain `Clipboard.SetText`. Windows clipboard history and cloud sync can retain it. Fix: set the `ExcludeClipboardContentFromMonitorProcessing`, `CanIncludeInClipboardHistory=0` and `CanUploadToCloudClipboard=0` formats, or fill the key field directly.
- **S-CRY3 · Low · staged plaintext.** `WriteAtomicallyAsync` (L103–129):
  - `.briareus-*.tmp` files are orphaned on a crash; there is no startup sweep.
  - There is no `Flush(flushToDisk: true)` before the rename.
  - `File.Delete` in `finally` (L126) can mask the original exception.
- **S-CRY4 · Info.**
  - AES-GCM and ChaCha20-Poly1305 are not key-committing. That is acceptable for single-secret envelopes but worth documenting.
  - The passphrase is not Unicode-normalised before UTF-8 encoding (`CryptographyText.cs` L86–91).
  - `ChaCha20Poly1305.IsSupported` is not checked, so the option is offered even where it will fail.
- **S-CRY5 · Info · memory hygiene is best-effort.** Keys are zeroed (`CryptographyEnvelope.cs` L305; `CryptographyView.xaml.cs` L133, L391), pooled buffers are cleared (L187–188), and `SecureString` is handled correctly (L499–515). The `char[]` and `byte[]` are not pinned, and plaintext lives in `TextBox` strings.

### Base64

No significant findings. Untrusted bytes reach the WIC decoders in-process, but only after a signature check, GIF and TIFF container walks, and frame and pixel limits (`Base64Images.cs` L130–252, L282–306). Sizes are capped at 16 MiB and 24 Mi characters.

### JWT Viewer

- **S-JWT1 · Medium.** This is JWT-B1: raw bidi and zero-width characters in the output.
- **Verified good:** 128 Ki-character limit, depth 64, duplicate keys rejected, strict UTF-8, no token content echoed in errors (tested), nothing persisted, undo history cleared.

### GUID Generator

No security-relevant surface beyond a user-chosen save path.

## Architecture & Design

### Cross-cutting

- **A-X1 · Medium · no MVVM (SOLID-S, untestability, tight coupling).** None of the five views has a view model. The only bindings are the DataGrid rows and the hash checkboxes; everything else is `x:Name` manipulation.
  - Enums are cast from control indices: API Client L134, L165, L177, L258, L499–500; Cryptography L87–88, L111, L286–287, L334, L340; Base64 L44; GUID L27, L44. Reordering a `ComboBoxItem` or `TabItem` silently changes behaviour.
  - Logic is reachable only through FlaUI: `TransformTextAsync` (the 1.9 MB rule), `ComputeHashesAsync`, `WriteBatchAsync`, `CreateSaveDialog`, and the History, Split and Find functions.
  - Fix: one view model per tool with commands and bound enum properties; keep code-behind for dialogs, clipboard and focus.
- **A-X2 · Medium · duplication.**
  - Atomic write, four copies: `ApiRequestInputs.cs` L245–273, `CryptographyEnvelope.cs` L103–129, `Base64Codec.cs` L156–178, `GuidGeneratorView.xaml.cs` L119–144. They differ on the overwrite flag (Cryptography only), cancellation (API Client and Cryptography only) and cleanup that does not mask errors (Base64 only).
  - `SetStatus` and the announce call, five copies with three signatures.
  - `RunAsync`, two copies.
  - Base64url helpers, two copies (`CryptographyText.cs` L131 and L152–163; `JwtDecoder.cs` L141–147).
  - File-dialog owner handling: guarded in three tools, unguarded in Cryptography (L96, L324, L487).
  - Fix: a small shared helper assembly loaded like `Contracts`.
- **A-X3 · Low · inconsistent navigation lifecycle.** API Client keeps everything including secrets. Cryptography clears keys and cancels work. Base64 and JWT wipe everything. GUID keeps its batch. Only JWT's behaviour is documented.
- **A-X4 · Low · static-only services.** All thirteen service classes are `static` and call `HttpClient`, `DateTimeOffset.UtcNow`, `Guid.NewGuid`, `Random.Shared` and the RNG directly. That is fine by KISS but leaves no seams; the tests need real sockets.
- **A-X5 · Low · inconsistent visibility.** JWT exposes `public` types and has no `InternalsVisibleTo`; the other four are `internal` with `InternalsVisibleTo`.

### API Client

- **Swiss-knife class.** `ApiRequestInputs` parses key=value lines, reads variables, expands variables, parses URL queries, and holds the sensitive-name heuristic. The file `ApiRequestInputs.cs` also contains `ApiDraftFile` and `ApiLocalOutput`. `ApiRequestDraft.cs` holds eight types.
- **`ApiField` has three roles.** It is the editable row (INotifyPropertyChanged), the persisted DTO and the transport DTO.
- **Misplaced responsibility.** `ApiClientTransport.ReadXml` (L224) is used by the response inspector (L52).
- **Mixed levels of abstraction.** `Build` is 80 lines covering method validation, the credential-transport rule, query auth, version mapping, default headers, header precedence and authentication.
- **Primitive obsession.**
  - `ApiRequestDraft` has 14 positional parameters, constructed positionally at `ApiClientView.xaml.cs` L307–308 and L498–501 and `ApiPostmanImport.cs` L124–126.
  - Checks are stored as strings.
  - `CreateDraft(timeout: 30, includeFields: false)` is used as a workaround at L422.
  - A literal `1` stands in for `CurrentVersion` at L307.
- **Good.** The request is snapshotted before sending, the draft model is free of credentials, and import runs no scripts.

### Cryptography

- **Flag arguments.** `TransformFileAsync` (L73) takes nine parameters; on decrypt `cipher` is ignored and `kdf` collapses to a bool. `ProcessRecordsAsync` (L132) takes nine parameters with an `encrypt` flag and a nullable destination. Splitting into encrypt, verify and decrypt methods would be clearer.
- **Stringly-typed algorithms.** The catalogue (`CryptographyHashes.cs` L26–34) and the factory switch (L142–158) are parallel lists, and the view uses the literal `"SHA-256"` (L18). Put the factory on `CryptoAlgorithm`.
- **Magic offsets.** Header offsets 8 to 28 are literals in `CreateHeader` and `ReadHeaderAsync` (L200–209, L220–228). Name them or use a header struct.
- **Rigid parameters.** Iterations and chunk size are stored but must equal constants (L227–228). That is acceptable as the version-1 contract, but nothing documents the upgrade path.
- **Good.** The Envelope, Hashes and Text split is clear, `IStreamingHash` adapters are clean, and the two-pass decrypt is deliberate and documented.

### Base64

- The Codec, Images and View split matches the architecture doc. This is the cleanest of the three larger tools.
- `ConversionResult` (L549–552) encodes three result kinds with nullable fields, and `ShowResult` and `CreateSaveDialog` re-derive the kind from `mode` plus nullability.
- The mode switch is a `TabControl` with empty tabs; see the UI section.

### JWT Viewer

- Small and cohesive: decoder, result record and kind enum. The debounce is correct.
- Only the `public` surface is inconsistent with the other tools.

### GUID Generator

- Appropriately simple.
- `Generate(int count, int version)` and `Render(values, string format, bool uppercase, bool json)` use magic integers, strings and two flags.
- File writing lives in code-behind.

## Code Quality & .NET Practices

### Cross-cutting

- **`ConfigureAwait` is inconsistent.** It is present in `ApiClientTransport`, `CryptographyEnvelope`, `CryptographyHashes` and `Base64Codec`. It is missing in `ApiDraftFile.OpenAsync` and `SaveAsync` (L170–200), `ApiLocalOutput.WriteAsync` (L257–259) and `GuidGeneratorView.WriteBatchAsync`, so a draft of up to 2 MiB deserialises on the UI thread.
- **`File.Delete` in `finally` can mask the primary exception** at `ApiRequestInputs.cs` L270, `CryptographyEnvelope.cs` L126 and `GuidGeneratorView.xaml.cs` L141. `Base64Codec.TryRemoveTemporaryFile` (L181–192) is the right pattern.
- **Null-forgiving `Path.GetDirectoryName(...)!`** at `CryptographyEnvelope.cs` L105 and `GuidGeneratorView.xaml.cs` L121. The API Client and Base64 handle null.
- **Culture handling is correct throughout.** Parsing is invariant with `NumberStyles.None`; persisted and CSV values are invariant; current culture is used only for display.
- **Dispatcher marshaling is correct.** `Progress<T>` is created on the UI thread, CPU work goes through `Task.Run`, and UI updates follow awaits on the captured context.

### API Client

- **Synchronous work on the UI thread.** `Build` runs before the first await in `SendAsync` (L43): JSON and XML validation of up to 262,144 characters, plus `new FileStream` and `Length` for each attachment.
- **`HttpClient` lifetime is correct.** One static client with `PooledConnectionLifetime` of 10 minutes; the timeout is a linked `CancellationTokenSource` (L40–41), and deadline and user cancel are distinguished (L55–58). The inner exception is dropped.
- **`IsText` is over-complicated.** L75–82 builds a string through `string.Create` and `sample.ToArray()` just to test bytes for control characters.
- **Vague error messages.** `RunAsync` L585–596: "Invalid JSON at line X" does not say whether it means the body, the GraphQL variables, the draft file or the collection. "Verify the endpoint and its TLS settings" is shown for DNS failures too.
- **Good.**
  - `MemoryStream`, `ArrayPool` with `clearArray`, and all `using` disposal are correct.
  - The request is disposed on a `Build` failure (L136–140).
  - Multipart parts are disposed on failure (L290–304).
  - Trailers are read after the body.
  - Late progress callbacks are guarded by `isStreaming` (L265–273).

### Cryptography

- **Memory behaviour is good.** Two pooled 1 MiB buffers serve any file size; hashing uses a 128 KiB buffer and feeds all algorithms in one pass; progress is coalesced to whole percentages (L637–653).
- **Unused parameter and limit mismatch.**
  - `HashAsync` takes an unused `length` parameter (CRY-B5).
  - `HashInput` and `CryptoInput` have `MaxLength="4000000"`. WPF truncates an over-long paste silently, so an oversize envelope fails with "Authentication failed" instead of a size message.
- **Inconsistent parsing.** `ReadSecret` hex (L111) rejects inner whitespace; `ReadHex` (L148) accepts it.
- **Tag verification, `FixedTimeEquals` and `ZeroMemory` are used correctly.**

### Base64

- **No cancellation anywhere.** `ReadFileAsync`, `SaveAsync` and the decoders take no token, and there is no `IWorkspaceShutdown`. This is acceptable only because of the 16 MiB bound. A stale conversion keeps running after a reset; its result is discarded by `operationVersion`, which is a sound pattern.
- **Extra copies.** `DecodeBase64` makes an additional string copy of up to 24 Mi characters for data URIs (L117).
- **Two null-forgiving operators that hold only by construction.** `currentResult.Text!` and `chacha!`-style usage.

### JWT Viewer

- **The debounce is correct.** `CancellationTokenSource` ownership, the reference-equality cleanup and the dispose order all hold (L46–70).
- **One unnecessary allocation.** `token.ToString().Split('.', 6)` (L51); harmless at this size.

### GUID Generator

- Fine. One note: `Clipboard.SetText(Output.Text)` re-reads the UI text when the batch is already in memory.

## Documentation & Naming

- **XML docs.** Coverage is as in the Metrics tables: summaries on every type, method and property; almost none on fields; and no parameter, return or exception documentation.
- **`docs\architecture.md`.**
  - There are design sections for API Client (L86–90), Hashing & Encryption (L92–96), GUID (L104–106) and Base64 (L130–134).
  - JWT has no section of its own; it is one paragraph under "Trust and file handling" (L200).
  - Not documented: the code-behind-over-MVVM decision, the per-tool navigation and privacy lifecycle, the envelope byte offsets (only in `Samples\Cryptography\README.md` and code), and why the atomic writer is duplicated.
  - L132 ("keeps source and output in memory") contradicts the Base64 reset on Unloaded.
  - L194 requires "durable automation IDs", which the API Client and Cryptography do not meet.
- **README accuracy.** All five sections match the implemented features, apart from the bugs above: API-B1 and API-B4 affect "inspect the response body" and "Session holds…"; GUID-B1 affects "change the letter case".
- **Readability.** The C# is well spaced (10–14% blank lines). The XAML is jammed:
  - `ApiClientView.xaml` has 2 blank lines in 422, a longest line of 415 characters, 89 lines over 140, and 20 lines holding three or more elements (for example L174–175 and L183).
  - `CryptographyView.xaml` has 0 blank lines, a longest line of 441 characters, and 61 lines over 140.
  - `GuidGeneratorView.xaml` has 0 blank lines.
  - In C#, `CreateDraft` (`ApiClientView.xaml.cs` L498–501) is one 14-argument expression across four lines of up to 163 characters.
- **Naming.**
  - Handlers: `OnXxx` in API Client, Cryptography and GUID; `OnXxxClicked` in Base64 and JWT. The argument is `e` in the API Client and `args` elsewhere.
  - Controls: `UrlBox`, `BodyEditor`; `HashInput`; `Input`, `Output`, `Status`; `JwtTokenInput`; and in GUID `Version`, `Count`, `Format`, `Layout`, which are generic and shadow `System.Version`.
  - `ApiRequestInputs.cs` does not describe its contents.
  - Cryptography test names are sentences; API Client, Base64 and GUID use `Subject_Behavior`.
  - Enum-backed integers appear in `[InlineData(1)]`.

## UI/UX & Accessibility

### Cross-cutting

- **UI-X1 · Medium · error conveyed by colour only (WCAG 1.4.1).** Every `SetStatus(…, isError)` changes only the brush: API Client L623, Cryptography L600, Base64 L514, GUID L150. In High Contrast both `ErrorBrush` and `WarningBrush` map to `WindowText` (`Briareus.Desktop\ThemeAccessibility.cs` L25–26), so the cue disappears. Fix: add a text prefix or icon, and use `LiveSetting="Assertive"` for errors.
- **UI-X2 · Medium · `AutomationId` coverage.** API Client has 5 of 56 and Cryptography 9 of 34. Duplicate names make it worse: two "Add row" and two "Remove row" (`ApiClientView.xaml` L232–233, L250–251), two "Load into request" (L396, L406), two "Body" tabs and two "Headers" tabs.
- **UI-X3 · Low–Medium · visible labels.** Only GUID uses real `Label` elements with `Target` and mnemonics. Controls with no visible label, only a tooltip and automation name:
  - API Client: method, URL, attachment field name, media type (L286–289), find box.
  - Cryptography: nine of eleven combos, the passphrase box (L211), the hash input, the results list, the selected digest.
  - `LabeledBy` is used three times in total.
- **UI-X4 · Low · keyboard.** No `IsDefault`, `IsCancel` or `KeyBinding` in any tool. Enter in the URL, Count or Find boxes does nothing, and Esc does not cancel. Only Base64 has a shortcut (Ctrl+Enter).
  - Access keys per tool: GUID 8, Base64 6, API Client 4, Cryptography 2, JWT 1.
- **UI-X5 · Low · consistency.**

  | Aspect | API Client | Cryptography | Base64 | JWT | GUID |
  |---|---|---|---|---|---|
  | Root margin | `26,19,26,17` | `28,20,28,20` | `28,20,28,20` | `28,22,28,22` | `28,22,28,20` |
  | Panel corner radius | 7 | 6 | 6 | 6 | 7 |
  | Level-2 heading size | 17 | 16 | 16 | 15 | 17, in `AccentBrush` |
  | Status in shared `WorkspaceStatusViewport` | Yes | **No** | Yes | Yes | Yes |

  - The mono font is 13 pt "Cascadia Mono, Consolas" everywhere except GUID, which uses 15 pt Consolas.
  - Ellipsis on buttons that open dialogs is present everywhere except Cryptography ("Choose files", "Save results", "Save result").
  - `StaticResource` and `DynamicResource` are mixed for shared styles.
- **UI-X6 · Low · unthemed controls.** `PasswordBox`, `ListBox`, `DataGrid`, `Expander` and `ProgressBar` have no shared theme style, so they are restyled locally and differently, and their focus visuals are the defaults (*not runtime-verified for contrast*).
- **Strong points.** All 119 controls have tooltips. `ToolTipService.ShowOnDisabled` and `HelpText`-from-tooltip come from the shared button style. Heading levels are set, there are no hard-coded colours, each screen has a help expander, and status changes raise `LiveRegionChanged`.

### API Client

- **Silent live regions.** `ResponseSummary` (L371) and `CheckResult` (L360) declare `LiveSetting` but nothing raises `LiveRegionChanged` for them.
- **No busy indicator.** There is nothing beyond the status text while a request runs.
- **Empty lists** (History, Imported, Files) show no placeholder text.
- **Files list** shows only the path, not the field name or media type.
- **Checkbox column.** `DataGridCheckBoxColumn` needs two clicks to toggle with the default template (*not runtime-verified*).
- **Magic heights.** Fixed heights of 68, 103 and 69 (L280, L339, L295).

### Cryptography

- **Layout.** Fixed widths on nine combos (92 to 184 px) and fixed heights on every editor, so the layout does not use a maximised window and will clip with larger fonts.
- **Algorithm checkboxes.** They use `ToolTip="{Binding Label}"` (L129), which repeats the label instead of explaining "legacy", "checksum" or "requires key".
- **HMAC key field** is always visible, even when no HMAC algorithm is selected.
- **Focus.** The whole `TabControl` is disabled during an operation (L529), which drops keyboard focus; it is not restored afterwards (*not runtime-verified*).
- **Decrypt mode.** The two passphrase key modes behave identically on decrypt, but both stay selectable.
- **No empty-state text** for results or output.

### Base64

- **Tab semantics.** `ModeTabs` is a `TabControl` whose five tabs have no content (L99–110); the real content is a sibling grid. A screen reader announces a tab whose panel is empty. Fix: use a radio group or list, or move the panes inside.
- **Best practice in the set.** Six access keys, dynamic names kept in sync (L476–478), the paste-limit message, and stale-result invalidation.

### JWT Viewer

- **No Copy buttons** for header or claims, unlike the other tools.
- **Timestamp claims.** `exp`, `iat` and `nbf` are not rendered as dates, although the sample README highlights "Unix timestamps".
- **Status** uses `WarningBrush` together with explicit wording, which is good.

### GUID Generator

- **Unnamed expander.** The help `Expander` (L37) has a `StackPanel` header and no automation name, so it is probably unnamed to assistive technology (*not runtime-verified*).
- **Best labelling in the set.** Real labels with `Target` and mnemonics.
- **Error message.** The count error is well written and keeps the previous batch.

## Testing

### Cross-cutting

- **UI tests are opt-in.** `DesktopFactAttribute` skips unless `BRIAREUS_DESKTOP_EXE` is set, so they are silently skipped by default.
- **Flakiness risk.** The shared `DesktopTestWindow.SelectTool` waits for the default workspace and for selection. `ToolSuiteWorkflowTests.cs` L78–79 shadows it with a version that does neither, and the Base64 (L68–69), JWT (L20–21) and GUID (L17–18) tests inline the same unguarded selection.
- **No sleeps and no external network.** Polling uses `Retry`, and sockets are loopback on port 0 with timeouts. Good.
- **No accessibility or keyboard tests** (names, access keys, Ctrl+Enter, High Contrast).
- **Style.**
  - Several tests assert unrelated behaviours together: `Build_ValidatesEndpointAndBodyWithoutMakingARequest`, `EnvelopeRejectsModifiedStructure`, `TextEncodingAndLineEndingsPreserveTheIntendedBytes`.
  - Many `Assert.Throws<ArgumentException>` have no message check, so they can pass for the wrong reason.
  - `RawKeyEnvelopeRoundTripsAcrossRecordBoundaries` returns early when ChaCha20 is unsupported and reports green instead of skipped.
  - Socket tests sit in the unit project with no trait.

### API Client

Seven unit tests, four Postman tests, one UI test (GET happy path). Not covered:

- **Transport:** deadline versus cancel; the 32 MiB cap; SSE progress; multipart and binary uploads and the 64 MiB or 20-file limits; Basic and API-key auth; duplicate-auth conflicts; managed headers other than `Host`; CR/LF in header values; URL user-info and fragment rejection; credentials allowed on loopback.
- **Inputs and drafts:** `ParseFields`, `ReadVariables`, `Unquote`; the expansion limit; unknown and dynamic variables; `Validate` bounds; oversized or invalid draft files; `Bearer {{token}}` (API-B2); `ApiLocalOutput` failure cleanup.
- **Inspector:** hex view; 128 KiB truncation; charset and BOM detection; XML formatting; non-ASCII JSON (API-B1); pointer edge cases.
- **Postman:** formdata, urlencoded and GraphQL bodies; the 256-request, 8 MiB and depth limits; skipped requests; one oversized request (API-B8).
- **UI:** drafts, import, checks, history and errors.

### Cryptography

Seven unit tests, one UI test (SHA-256 of "abc"). Covered: tamper, reorder, truncate and append cases, the empty envelope, and file atomicity. Not covered:

- **Format stability.** There is no known-answer envelope (fixed key, salt and plaintext giving fixed bytes), so an accidental format change that locks users out of existing files would not be caught.
- **Wrong secret.** No wrong-passphrase or wrong-key test (only a tag flip), no raw-versus-passphrase mismatch, no bad key length, no empty or over-4096 secret.
- **Header mutation.** Only the salt is mutated; magic, version, cipher, KDF, reserved byte, iterations, chunk size and length are not.
- **Boundaries.** Exactly 1 MiB and exactly 2 MiB plaintexts are not tested.
- **Combinations.** Passphrase with AES-128 or ChaCha20.
- **File operations.** Cancellation, source equal to destination, and `overwrite: false` on an existing file.
- **Parsers and exporters.** `ReadSecret`, and the manifest, JSON and CSV exporters including the formula guard.
- **Hash vectors.** Missing for SHA-384, SHA-512, SHA3-512, SHA-1 and HMAC-SHA512; no input larger than 128 KiB; no HMAC-without-key or unknown-algorithm case.
- **View logic.** `TransformTextAsync` is unreachable from tests.
- **UI:** no encrypt/decrypt, verify, file-mode or cancel test.

### Base64

Sixteen unit tests, two UI tests; this is the best-covered tool. Gaps:

- GIF frame-walk cases (multi-frame, more than 256 frames, truncated).
- TIFF bounds other than the cyclic case.
- JPEG and BMP dimension limits.
- `EncodePng` oversize.
- File changed during read.
- Data-URI header variants.
- The UI error assertion `Status.Name.Contains("Base64")` (L43) is weak: the mode prompt also contains "Base64".

### JWT Viewer

Twelve unit tests with 22 cases, one UI test; the negative cases are strong. Gaps:

- Display of `' + & < >` and of bidi characters (JWT-B1).
- JWE with `alg: none` or missing `enc`.
- Header that is not base64url or not JSON.
- Whitespace inside the token.
- The UI oversize path.

### GUID Generator

Three unit tests, one UI test. Gaps:

- The B, P and X formats, and X with uppercase (GUID-B1).
- The 10,000 boundary.
- Version 7 timestamp ordering.
- JSON layout of formats containing braces.
- The UI count-validation error and JSON save.

## Strengths

- **API Client.**
  - Explicit-send model with a snapshot of the draft.
  - Redirects and cookies off, credentials refused over non-loopback HTTP.
  - Strict header and token validation.
  - XML parsed with DTDs prohibited.
  - Non-recursive, bounded variable expansion using `NonBacktracking` regexes.
  - Draft model free of credentials, with atomic save.
  - Deadline distinguished from user cancel.
  - Guard against late progress callbacks.
  - Response headers redacted by default.
- **Cryptography.**
  - Envelope construction is correct and tamper-resistant.
  - Uniform failure message; KDF parameters validated before use.
  - `PasswordBox` with `SecureString` handling, `UndoLimit=0`, `ZeroMemory` and cleared pooled buffers.
  - Verify-then-publish with atomic rename.
  - Streaming multi-hash in one pass, legacy algorithms labelled, CSV filename guard, fixed-time compare.
- **Base64.**
  - Strict UTF-8 in both directions.
  - Limits applied before allocation.
  - Signature-versus-declared-type check, with GIF and TIFF pre-walks before WIC.
  - Frozen bitmaps created off the UI thread.
  - Surrogate-safe preview cut, paste guard, cleanup that never masks the save error.
- **JWT.** Strict and well-tested decoder, no echo of token content, undo history cleared, and honest "signature unverified" wording.
- **GUID.** Minimal and readable, invariant count parsing, reformatting reuses the batch, best labelling.
- **Tests.** No sleeps, loopback only, temp directories cleaned, published hash vectors.

## Top 10 prioritized recommendations

1. **Fix the two JSON display encoders** (API-B1, JWT-B1): relaxed escaping for readability, explicit escaping of bidi and zero-width characters in the JWT viewer, with tests for both.
2. **Stop cancelling Cryptography work on `Unloaded`** (CRY-B1). Then define and document one navigation and privacy policy for all five tools, including clearing API Client secrets and the Base64 help text.
3. **Repair the draft credential policy.** Allow `Bearer {{token}}` (API-B2), scan Form and Multipart bodies and extend the name list (S-API1), and surface what a Postman import removed or skipped (API-B8, API-B9).
4. **Make encryption safer to use.** Add passphrase confirmation and reveal (S-CRY1), exclude copied keys from clipboard history (S-CRY2), and flush and safely clean up staging files (S-CRY3).
5. **Preserve Session state on History and Imported reloads** (API-B4), and show SSE status and headers with a partial capture on cancel or timeout (API-B3).
6. **Introduce view models and services** (A-X1), starting with the API Client and Cryptography. Bind enums instead of casting indices, and move `TransformTextAsync`, `ComputeHashesAsync` and `WriteBatchAsync` out of code-behind so they can be unit-tested.
7. **Consolidate duplicated infrastructure** (A-X2): one atomic file writer, one status announcer, one operation runner with a catch-all (X-B1), and consistent `ConfigureAwait(false)`.
8. **Close the accessibility gaps.**
   - A non-colour error cue (UI-X1).
   - `AutomationId` on every interactive control, especially the API Client and Cryptography (UI-X2).
   - Visible labels with `LabeledBy` or `Label.Target` (UI-X3).
   - Access keys, Enter and Esc (UI-X4).
   - A real mode selector in Base64, and a name for the GUID expander.
9. **Strengthen tests.** Add an envelope known-answer vector plus wrong-secret and header-mutation cases, exporter tests, Postman body-mode and limit tests, and UI workflows for encrypt/decrypt, drafts and import. Use the shared `SelectTool`, and replace the silent early return with a skip.
10. **Sweep the small defects and tidy.**
    - LF in manifests (CRY-B2).
    - `0X` prefixes (GUID-B1).
    - `Text="{}"` (API-B5).
    - Decrypted filename (CRY-B3).
    - `ParseFields` trimming (API-B6).
    - Code-pages provider (API-B10).
    - Dead code (API-B13, CRY-B5).
    - JWT paste limit (JWT-B3).
    - Reflow the XAML to one element per line.
    - Add a "JWT Viewer design" section and an envelope byte-layout table to `docs\architecture.md`.
