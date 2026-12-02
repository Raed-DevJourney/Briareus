> **Status of this document.** This is a delegated, read-only sub-review. Its author read the code but did not build, test or run the application.
> Treat every finding here as **reported, not independently verified**, unless it is listed below or in the main report (`../briareus-review.md`).
> Where this document and the main report disagree, the main report reflects what was actually run.
>
> **Checked against the code or by running, after this was written:**
> - **P1 (static App preview) is confirmed, not merely probable.** Running the real `McpStaticAppPreview` showed WebView2 reports the navigation as a `data:` URI and the preview cancels itself every time.
> - **B3 (escaped display JSON) was reproduced** with the real `FormatResult`.
> - **B1 (OAuth discovery):** the filter does reject append-form discovery URLs (confirmed by reading). Whether sign-in with a specific provider fails end to end was not tested by anyone.
> - **B2, B5, S1 and the three uncalled methods in A5** were confirmed by reading.
> - **P2 (inline images blocked) remains untested**, because the preview document never loads.
> - Nothing else in this document was independently checked.

# MCP Inspector code review (`src\Briareus.Tools.McpInspector`)

Read-only review: nothing in the repository was modified, built, tested or launched. One oversized tool output was spilled by the harness to a file in `%TEMP%`, outside the repo. Paths are relative to `src\Briareus.Tools.McpInspector\` unless prefixed. SDK behaviour was checked only against the XML docs and string table of `ModelContextProtocol.Core 2.4.0` in the NuGet cache; where a finding depends on runtime behaviour I could not execute, it is marked **unverified**.

## Summary

The non-UI core is careful, bounded and defensively written, but the UI layer is the weak point. There is no MVVM: two code-behind files (845 and 325 lines) hold all workflow state, so most behaviour is reachable only through two UI tests, which are skipped unless an environment variable is set.

The most important issues:

- **OAuth with common identity providers fails.** Path-suffixed metadata discovery on a foreign issuer (Entra ID, Keycloak, Okta custom servers) is blocked by the origin filter.
- **Form elicitation is on a 30-second clock.** The operator's review time counts against the request timeout.
- **JSON is displayed with `\uXXXX` escapes.** Apostrophes, quotes, `<`, `>`, `&`, `+` and all non-ASCII text are escaped in results, definitions and trace payloads.
- **The connection badge goes stale.** Nothing observes a server exit or dropped connection.
- **The static App preview probably never renders** (unverified at runtime, and untested).
- **Redaction misses common credential names** such as `authToken`, `github_token`, `pwd`.
- **Whole areas have no tests:** legacy SSE, the origin filter, the process transport's failure paths, the redactor, the envelope validator, and all of `McpInspectorPresentation`.

## Metrics

### C# files

Counts come from a script heuristic (declarations starting with an access modifier) and may be off by one or two. "Members" means methods, properties and constructors.

| File | Lines | Types | Members with `///` | Fields/consts with `///` | Methods over 40 lines |
|---|---|---|---|---|---|
| `McpInspectorView.xaml.cs` | 845 | 1 | 49/49 | 0/19 | `OnConnect` 160–201 (42); `RunOperationAsync` 744–784 (41); `UpdateControls` 787–827 (41) |
| `McpInspectorContent.cs` | 415 | 3 | 15/15 | 0/3 | `ExpandValue` 230–274 (45); `Expand` 89–129 (41) |
| `McpInspectorActions.cs` | 388 | 3 | 26/26 | 0/6 | `ListPagesAsync` 70–137 (68) |
| `McpInspectorPresentation.cs` | 374 | 2 | 22/22 | 0/2 | none (`ReadRoots` is 36) |
| `McpInspectorProcessTransport.cs` | 374 | 3 | 26/26 | 0/12 | `CreateStartInfo` 53–112 (60); `CaptureStandardErrorAsync` 146–189 (44) |
| `McpInspectorSession.cs` | 359 | 1 | 18/18 | 0/11 | `ConnectAsync` 59–115 (57); `CreateHandlers` 275–320 (46) |
| `McpExtensionsView.xaml.cs` | 325 | 1 | 24/24 | 0/8 | none |
| `McpExtensionOperations.cs` | 285 | 6 | 14/14 | 0/5 | none |
| `McpInspectorTrace.cs` | 239 | 3 | 14/14 | 0/11 | none (`Record` is 40) |
| `McpInspectorHttpTransport.cs` | 238 | 2 | 7/7 | 0/1 | `Create` 19–88 (70); `OriginHandler.SendAsync` 150–197 (48) |
| `McpInspectorElicitationDialog.cs` | 185 | 1 | 5/5 | – | `Review` 14–102 (89) |
| `McpInspectorTransportTrace.cs` | 168 | 5 | 17/17 | 0/4 | none |
| `McpInspectorOAuthLoopback.cs` | 151 | 1 | 8/8 | 0/3 | `AuthorizeAsync` 32–73 (42) |
| `McpInspectorRedactor.cs` | 140 | 1 | 7/7 | 0/2 | `WriteElement` 53–102 (50) |
| `McpStaticAppPreview.cs` | 113 | 1 | 12/12 | 0/2 | none |
| `McpInspectorSubscription.cs` | 102 | 1 | 6/6 | 0/4 | none |
| `McpInspectorEnvelope.cs` | 93 | 1 | 3/3 | – | `Inspect` 14–77 (64) |
| `McpInspectorModels.cs` | 90 | 8 | – (enum values 6/6) | – | none |
| `McpInspectorTool.cs` | 20 | 1 | 4/4 (`inheritdoc`) | – | none |
| **Total** | **4,904** | **45 (45/45 documented)** | **277/277** | **0/93** | 16 methods |

- **Doc depth:** 328 `<summary>` tags, 68 `<param>` tags (almost all on record declarations), 6 `<inheritdoc>`, and zero `<returns>`, `<exception>` or `<remarks>`.
- **Other files:** `McpInspectorView.xaml` 420 lines, `McpExtensionsView.xaml` 181, csproj 28, `tool.json` 5.
- **Async and binding counts:** 23 `async void` handlers, 49 `ConfigureAwait(false)` calls (all outside the views), 42 event-handler attributes in XAML, 7 `{Binding}` expressions in total, and no `INotifyPropertyChanged`, `ICommand`, view model or `ObservableCollection` anywhere.

### XAML files

| File | Interactive controls | ToolTip | Explicit `AutomationProperties.Name` | `LabeledBy` | Name from Content/Header only | AutomationId | Help affordance |
|---|---|---|---|---|---|---|---|
| `McpInspectorView.xaml` | 58 (17 Button, 22 TextBox, 1 PasswordBox, 5 ComboBox, 4 CheckBox, 2 ListBox, 5 TabItem, 2 Expander) | 58/58 | 39 | 2 | 17 | 33/58 | One "Workflow help" expander (116–131) with a four-sentence paragraph for all five tabs; no per-tab help, F1 or docs link |
| `McpExtensionsView.xaml` | 30 (12 Button, 9 TextBox, 3 ListBox, 5 TabItem, 1 Expander) | 30/30 | 12 | 0 | 18 | 12/30 | One "Extension help" expander (35–39), one paragraph for three sub-tabs |
| Elicitation dialog (built in code) | 6 (3 TextBox, 3 Button) | 6/6 | 3 | 0 | 3 | 0/6 | One instruction sentence only |

- `AutomationProperties.HelpText` is never set in these files; the shared theme binds it to `ToolTip` for Button, TextBox and CheckBox.
- There is no `TabIndex`, `KeyboardNavigation`, `InputBindings`, `IsDefault` or `GridSplitter`. The only `IsCancel` is on the dialog's Cancel button.
- Twenty buttons have access keys; nine in the main view have none.
- 97 of 420 lines in `McpInspectorView.xaml` exceed 140 characters (longest 391).

## Confirmed Bugs

**B1 — OAuth discovery is blocked for cross-origin issuers that have a path** (High; functional, KISS)
- Where: `McpInspectorHttpTransport.cs:209-212` — `return request.RequestUri?.AbsolutePath.StartsWith("/.well-known/", …)`.
- Why: The SDK's string table contains both path-insert forms (`/.well-known/oauth-authorization-server/`) and the path-append form (`…/.well-known/openid-configuration`). For a trusted issuer on another origin, the append form (`https://login.microsoftonline.com/{tenant}/v2.0/.well-known/openid-configuration`, Keycloak `/realms/x/.well-known/…`) fails this check and `OriginHandler` throws at lines 159–164. Sign-in then fails with "Failed to find … metadata". The handler behaviour is read from code; the SDK's handling of the thrown exception is inferred, not executed.
- Fix: Accept any path with a `/.well-known/` segment when the origin equals the approved issuer and the request has no MCP headers. Add tests for all three URL shapes.

**B2 — Form elicitation review counts against the request timeout** (High; functional, UX)
- Where: `McpInspectorSession.cs:196-197` (`operationTimeout.CancelAfter(_timeout)` wraps the whole `SendRequestAsync`), `McpInspectorView.xaml.cs:735-741`, `McpInspectorElicitationDialog.cs:91-100`, default `Text="30"` at `McpInspectorView.xaml:170`.
- Why: The operator must read a raw schema and hand-write JSON within 30 seconds (300 at most). After that the call fails with "The MCP request 'tools/call' timed out". If the handler's token is the linked one, the dialog is also closed and the typed input is lost.
- Fix: Pause or extend the deadline while a review is open, or give elicitation its own long timeout. Say so in the dialog.

**B3 — JSON is displayed with `\uXXXX` escapes** (Medium; functional, readability)
- Where: `McpInspectorActions.cs:53` (`DisplayOptions = new() { WriteIndented = true }`), used by `FormatResult` at line 306; `McpInspectorRedactor.cs:25` (`new Utf8JsonWriter(output)`).
- Why: The default encoder escapes `'`, `"`, `<`, `>`, `&`, `+`, backtick and every non-ASCII character. "it's" shows as `it\u0027s`; Arabic, CJK and emoji become unreadable in Result, Definition, Server information, Response, the composer and trace payloads. `McpInspectorTrace.cs:18-22` already uses `UnsafeRelaxedJsonEscaping` for export, so the intent is inconsistent.
- Fix: Use `JavaScriptEncoder.UnsafeRelaxedJsonEscaping` in both places and add a round-trip test with `'` and non-ASCII text.

**B4 — Connection state goes stale when the server dies** (Medium; functional)
- Where: `McpInspectorView.xaml.cs:787-826` derives everything from `session is not null`. Nothing in `McpInspectorSession` or the views observes transport completion or process exit.
- Why: After a crash the badge still says "Connected" and all actions stay enabled. Each attempt returns a transport error until the user presses Disconnect.
- Fix: Raise a `Closed` event from the session and transition the UI with a status message.

**B5 — Extension lists expose record dumps to screen readers and raise binding errors** (Medium; accessibility)
- Where: `McpExtensionsView.xaml:27` applies `NavigationItemStyle`, which binds `AutomationProperties.Name="{Binding Name}"` and ToolTip/HelpText to `{Binding Description}` (`src\Briareus.Desktop\Theme\WorkspaceTheme.xaml:109-111`). `McpSkillEntry`, `McpSkillFile` and `McpAppEntry` (`McpExtensionOperations.cs:265-280`) have neither property.
- Why: UI Automation falls back to the record's `ToString()`, so a skill item is announced as `McpSkillEntry { Uri = …, Frontmatter = {…json…}, … }`. There are also no item tooltips.
- Fix: Add `Name` and `Description` to those records (as `McpTraceRow` does) or use a dedicated item style.

**B6 — User-facing messages leak framework text** (Low–Medium; error-message quality)
- Where: 15 `ArgumentException(…, nameof(x))` sites, for example `McpInspectorActions.cs:262, 273, 313, 336, 362, 374` and `McpExtensionOperations.cs:45, 74, 230, 247, 251`. They are shown verbatim by `McpInspectorView.xaml.cs:768`, `McpExtensionsView.xaml.cs:267` and `McpInspectorElicitationDialog.cs:76`.
- Why: The status reads "Enter a JSON object for request parameters. (Parameter 'text')". Separately, `McpInspectorPresentation.cs:41, 55, 77` let raw `JsonException` text through without naming which field (Arguments, Environment, Headers or Roots) is wrong.
- Fix: Use a dedicated `McpInspectorInputException` without a parameter name, and wrap JSON errors with the field label.

**B7 — Connect discards the previous trace and clears the client secret before trying** (Low; UX)
- Where: `McpInspectorView.xaml.cs:178-179` (`OAuthClientSecretInput.Clear(); trace = new McpInspectorTrace(knownSecrets);`), against "Disconnected. Captured traffic remains available." at line 226.
- Why: Reconnecting silently loses the trace the status line promised to keep. A failed connect forces the secret to be retyped.
- Fix: Keep the trace (add a separator entry) or confirm; clear the secret only after success.

**B8 — Duplicate access key in the Tasks tab** (Low; accessibility)
- Where: `McpExtensionsView.xaml:65` (`_Start task`) and `:75` (`Get _status`).
- Why: Alt+S cycles focus between the two instead of invoking either.
- Fix: Use `Get s_tatus` or similar. Also give the nine unkeyed main-view buttons mnemonics.

**B9 — OAuth error callbacks look like success and the provider's error is dropped** (Low; error quality)
- Where: `McpInspectorOAuthLoopback.cs:57-62, 94-97, 143-146`.
- Why: A `?error=access_denied&state=…` callback gets `200 "Return to Briareus to complete sign-in."` and then returns `null`, so the user never sees `error` or `error_description`.
- Fix: Show a failure page and surface the error text (bounded) in the status line.

**B10 — Smaller confirmed defects** (Low)

| Where | Problem | Fix |
|---|---|---|
| `McpInspectorView.xaml.cs:146-150` vs `McpInspectorProcessTransport.cs:55-60` | Browse dialog offers "All files (*.*)" but only `.exe` is accepted | Remove the filter or widen the rule |
| `McpInspectorView.xaml:289-290` vs `.xaml.cs:286-291` | Execute button's accessible name stays "Execute capability" while the label changes to Read / Get prompt (the Send button is updated correctly at 306) | Update the name with the label |
| `McpInspectorElicitationDialog.cs:120-127` | "Use each declared form field only once." is shown for an *undeclared* field; the duplicate branch is unreachable because `ReadParameters` rejects duplicates | Say "'x' is not a field in the requested schema" |
| `McpExtensionOperations.cs:115`; `McpExtensionsView.xaml.cs:71` | `.Single(...)` surfaces "Sequence contains no matching element"; `response.Result!` can surface a null-reference message | Throw `InvalidDataException` with a real message |
| `McpInspectorSession.cs:159-162`; `McpInspectorView.xaml.cs:813-817` | Modern servers get one subscription stream: you cannot watch lists and a resource together, or two resources. The modern unsubscribe branch (≈377–380) is unreachable because the button is disabled | Merge filters into one stream or document the limit |
| `McpInspectorView.xaml:366-369`; `.xaml.cs:609, 746-749` | Open trace has no `x:Name` and is never disabled; clicks while busy are silently ignored. Import into a live session mixes offline and live entries | Disable it and explain |
| `McpExtensionsView.xaml.cs:15` | Extensions use a fixed two-minute timeout and ignore the configured one | Pass the session timeout |
| `McpInspectorSession.cs:264-267` | Modern protocol over Legacy SSE is accepted without warning | Validate the combination |
| `McpInspectorPresentation.cs:261, 369-370` | ISO-looking patterns formatted with `CurrentCulture`; cultures with a non-Gregorian default calendar get a different year in an ISO-shaped string | Use `InvariantCulture` for the ISO form or a standard pattern |
| `McpInspectorModels.cs:71, 79` vs `McpInspectorTransportTrace.cs:28` | Documented as "local capture time" but the value is `UtcNow` | Fix the comment |

### Probable bugs that need a runtime check

**P1 — The static App preview is probably always cancelled** (High if confirmed; unverified)
- Where: `McpStaticAppPreview.cs:78-82` — `args.Cancel = !allowPreviewNavigation || args.Uri != "about:blank";` after `NavigateToString` at line 55.
- Why: As far as I recall, WebView2 reports `NavigateToString` navigations in `NavigationStarting` as a `data:text/html;…base64,` URI; the package docs only say the resulting *origin* is `about:blank`. If so, every preview is cancelled. `HtmlPreviewSession` in the HTML editor avoids `NavigateToString` altogether.
- Tests: Only `BuildDocument` is covered; nothing exercises navigation.
- Fix: Reuse the HTML editor's virtual-URL approach and add a UI test that the preview renders.

**P2 — Inline images may be blocked despite the content policy** (Low; unverified)
- Where: `McpStaticAppPreview.cs:89-95` answers every intercepted request with 403, while the policy at line 13 allows `img-src data:`. `HtmlPreviewSession` explicitly allow-lists `data:` images.

**P3 — Schema validation can stall** (Low; partly verified)
- Where: `McpInspectorContent.cs:44-45` catches `RegexMatchTimeoutException`, but no regex timeout is configured anywhere in `src` or `tests`. `McpInspectorElicitationDialog.cs:72` runs validation on the UI thread; `Task.Run` at `McpInspectorActions.cs:143` and `McpInspectorView.xaml.cs:325` cannot be cancelled mid-evaluation.
- Why: A server-supplied catastrophic `pattern` could freeze the dialog or leave the view busy. Whether JsonSchema.Net applies its own timeout is unverified.

## Security

**S1 — Redaction name list has gaps** (Medium)
- Where: `McpInspectorRedactor.cs:105-113` matches exact normalised names only; the text regex at 136–138 has a similar fixed list.
- Why: `authToken`, `auth_token`, `github_token`, `apiSecret`, `secretKey`, `pwd`, `passphrase`, `jwt`, `sessionId`, `client_assertion` and `signature` are exported verbatim, although the UI says exports mask "known credential fields".
- Fix: Match by suffix or substring (`token`, `secret`, `password`, `passwd`, `pwd`, `key`, `credential`, `assertion`) with a small allow-list such as `progressToken`. Add table-driven tests.

**S2 — Secret registration is both too broad and inconsistent** (Low)
- Where: `McpInspectorView.xaml.cs:170-177` registers every header value and every environment value; `McpInspectorRedactor.cs:43` requires three or more characters, while `McpInspectorPresentation.cs:29-32` has no minimum.
- Why: `{"LOG_LEVEL":"info"}` turns every "info" in the trace into `[redacted]`, and `{"X":"1"}` mangles every "1" in status messages. Numbers become strings (`McpInspectorRedactor.cs:86-96`).
- Fix: Register by sensitive name or minimum length (eight or more), with one shared implementation.

**S3 — Any `content` beside `action: accept|decline|cancel` is redacted** (Low) — `McpInspectorRedactor.cs:59-64`. Unrelated tool data matching that shape is hidden; scope it to elicitation responses.

**S4 — The App preview is hardened less than the HTML editor's** (Low–Medium; defence in depth, duplication)
- Where: `McpStaticAppPreview.cs:21-46`.
- Missing compared with `HtmlPreviewSession`: `LaunchingExternalUriScheme` cancel, `AllowExternalDrop = false`, `AllowSingleSignOnUsingOSPrimaryAccount = false`, `AreBrowserExtensionsEnabled = false`, password/autofill/status-bar/error-page settings, `Handled`/`SavesInProfile` on permission requests, and `ProcessFailed` handling. The sandboxed `srcdoc` iframe and disabled scripts are the main barrier and are sound.
- Fix: Share one hardened preview host.

**S5 — Main-view output from an untrusted server is unbounded** (Low–Medium)
- Where: `McpInspectorView.xaml.cs:193, 283, 327, 470`. The Extensions view limits output to 300,000 characters (`McpExtensionsView.xaml.cs:320-321`); stdio caps frames at 4 MiB; HTTP responses have no cap in this code.
- Why: A multi-megabyte result in a wrapping `TextBox` can freeze the UI.
- Fix: Apply the same display limit with a "save full result" option.

**S6 — The OAuth origin filter is coupled to SDK internals** (Low) — `McpInspectorHttpTransport.cs:200-236` sniffs content types and `client_name`. `JsonDocument.Parse` (≈230) can throw `JsonException` out of the handler instead of returning false. No tests cover it.

**S7 — Header and environment values stay visible in plain text** (Low) — `McpInspectorView.xaml:175, 180`. Only the OAuth client secret uses a `PasswordBox`. Consider a mask toggle.

**S8 — Shutdown and trace-callback failures are swallowed** (Info) — `McpInspectorTransportTrace.cs:30-33` logs only the exception type; `McpInspectorView.xaml.cs:89` uses `Debug.WriteLine`, which is absent in Release.

Nothing else of concern turned up in process launching, TLS handling or file handling; see Strengths.

## Architecture & Design

**A1 — No MVVM; the view is a God class** (High; MVVM, God class, untestability, SOLID)
- Where: `McpInspectorView.xaml.cs` (845 lines, 49 members, 19 fields). Eight boolean state flags at lines 27–36 (`ready`, `closing`, `handshaking`, `disconnecting`, `selectingTrace`, `localTransport`, `watching`, `operationCancelable`). `UpdateControls` (787–827) hand-sets about 30 control properties; `ReadTarget` and `ReadOAuthSettings` (652–705) validate input inside the view.
- Why: Connect/disconnect state, enablement rules, subscription flow and import/export cannot be unit-tested.
- Fix: Introduce `ConnectionViewModel`, `ExploreViewModel`, `RequestViewModel`, `TrafficViewModel` and `ExtensionsViewModel` with async commands, bound properties and an `IMcpInspectorSession` abstraction.

**A2 — Swiss-knife static classes** (Medium; single responsibility, STUPID)
- `McpInspectorActions` covers paging, execution, subscriptions, completion, log level, parameter parsing, output validation and formatting.
- `McpInspectorPresentation` covers settings parsing, secret masking, trace filtering, content summaries, replay parsing and file I/O.
- Fix: Split into `PrimitiveCatalog`, `RequestComposer`, `ConnectionSettingsParser`, `TraceFileStore`, `TraceFilter`.

**A3 — Tight coupling and no seams** (Medium; dependency inversion)
- `McpInspectorSession` has a private constructor and a static factory that builds concrete transports (`McpInspectorSession.cs:59-115`); there is no interface.
- `Client` is exposed raw (≈49–50). `McpExtensionsView` and `McpExtensionOperations` use it directly, bypassing the session's timeout and disposal guards.
- Law of Demeter: `connected.Client.ServerCapabilities?.Tools?.ListChanged` (`McpInspectorView.xaml.cs:402-408`) and `session?.Client.ServerCapabilities?.Resources?.Subscribe` (≈814).
- The one good seam is the delegate-based `ListPagesAsync` (`McpInspectorActions.cs:70`).

**A4 — Duplication** (Medium)
- Modern-version check three times: `McpInspectorSession.cs:15, 53`; `McpInspectorActions.cs:51, 381-382` (re-parses `session.Information`); `McpExtensionOperations.cs:33`.
- Two paging loops with different limits: `McpInspectorActions.cs:48-49, 70-137` (32 pages, 2,048 items) and `McpExtensionOperations.cs:19-20, 182-212` (16 pages, 500 entries).
- Bearer/Basic secret splitting twice: `McpInspectorPresentation.cs:15-24` and `McpInspectorRedactor.cs:116-134`.
- Two completion-parameter builders: `McpInspectorActions.cs:188-216` and `McpInspectorPresentation.cs:131-139`.
- Address and timeout validated in the view (652–673), the transports and the session (62–65).
- `"io.modelcontextprotocol/logLevel"` literal (`McpInspectorActions.cs:252`) alongside `MetaKeys.LogLevel` (`McpInspectorSession.cs:~203`).

**A5 — Lava flow and YAGNI** (Low)
- Never called: `McpInspectorActions.CompleteAsync` (181), `SetLogLevelAsync` (219), `McpInspectorPresentation.ReadProtocolVersion` (126).
- `PrepareCompletion` (188) is reachable only from the dead `CompleteAsync` and from tests, while the live builder is untested.
- `McpInspectorItem.Annotations` (38) is used only by tests. `ExpandUriTemplate` (280) is a pass-through.
- Unused `x:Name`s: `ConnectionTab`, `ExploreTab`, `ReadFileButton`, `SkillOutputLabel`.
- Redundant triple disposed-check in `McpInspectorSession.cs:152, 165, 171`.

**A6 — Stringly-typed domain and index coupling** (Medium; primitive obsession, naming)
- Direction and kind are magic strings ("Sent", "Received", "stderr", "HTTP", "Diagnostic", "Request", "Omitted", "Console" …) across eight files.
- Enums are cast from `SelectedIndex` (`McpInspectorView.xaml.cs:259, 654, 680`), elicitation mode is `SelectedIndex == 1 / 2` (730–731), and the trace filter is `int category` 1–5 (`McpInspectorPresentation.cs:166-176`). Reordering a ComboBox silently changes behaviour.
- Fix: Use enums and bind `SelectedValue`.

**A7 — Design choices worth revisiting** (Low)
- A 350 ms polling timer rebuilds the whole traffic list (`McpInspectorView.xaml.cs:18, 523-552`; `ItemsSource = rows` at 543; `trace.Items.ToArray()` double-copies). Append to an `ObservableCollection` from a coalesced event instead, to keep focus and scroll stable.
- `McpInspectorTransportTrace` is both the trace sink and an `ILoggerFactory`, and `AddProvider` throws (53–54).
- `McpInspectorSubscription` starts work in its constructor (19–23) and is not idempotent on dispose (33–44).
- The dialog is a static class that builds its window in one 89-line method.

## Code Quality & .NET Practices

- **`async void` (Info).** All 23 are event handlers that delegate to `RunOperationAsync` or `RunAsync`, which catch everything except `OutOfMemoryException`. That is acceptable; an exception inside the `finally` blocks (`UpdateControls`, `RefreshTrace`) would still be unhandled.
- **Cancellation gaps (Low).**
  - `StopSubscriptionAsync` (`McpInspectorSession.cs:182-189`) and `OnStopWatching` / `OnDisconnect` (`cancelable: false`) await SDK completion with no deadline, so the UI stays busy if the SDK stalls.
  - `Task.Run` work is not cancellable once started.
  - `McpStaticAppPreview.InitializeAsync` only checks the token between awaits.
- **Thread safety (Low).** `StartSubscriptionAsync` checks then assigns `_subscription` non-atomically (159, 168). It is safe only because the UI serialises calls.
- **Unobserved exception (Low).** If `AcknowledgeAsync` times out and the listen later faults, the completion source's exception is never observed (`McpInspectorSubscription.cs:29-30, 68-71`).
- **Exception handling (Low).**
  - Only `exception.Message` is shown; nothing is logged to the shell's diagnostics.
  - `ListenAsync` records a generic "could not continue" with no reason.
  - The diagnostic logger drops the SDK message and keeps only the event name (`McpInspectorTransportTrace.cs:76`), deliberately but at a cost to diagnosis.
- **Nullability (Low).** `response.Result!` at `McpExtensionsView.xaml.cs:71`.
- **Misc (Info).** Client version hard-coded to "1.0.0" (`McpInspectorSession.cs:74`). `_transportAccess` actually holds the OAuth listener. Internal classes mix `public static` and `internal static` members. `McpInspectorView` and `McpExtensionsView` are `public` and unsealed. No analyzers or warnings-as-errors in the csproj.
- **SLAP.** The 16 methods over 40 lines mix validation, construction and I/O, notably `Review` (89), `Create` (70), `ListPagesAsync` (68), `Inspect` (64) and `CreateStartInfo` (60).

## Documentation & Naming

- **Coverage.** Every type (45/45), every method/property/constructor (about 277/277) and every enum value (10/10) has a `///` summary. None of the 93 fields and constants do, including the internal constants `MaximumCapturedCharacters` and `RequestedLogLevelKey`.
- **Depth is shallow** (Medium against "documentation on every method"). There are no `<returns>` or `<exception>` tags, and `<param>` appears on only a handful of non-record methods. Methods that throw `ArgumentException`, `InvalidDataException`, `TimeoutException` or `NotSupportedException` do not say so.
- **Inaccurate comments.**
  - Timestamps are documented as local but are UTC (`McpInspectorModels.cs:71, 79`).
  - `OriginHandler` says "Prevents legacy SSE from forwarding…" but it guards all HTTP and OAuth traffic (`McpInspectorHttpTransport.cs:145`).
- **Architecture docs.** `docs\architecture.md` has a five-paragraph "MCP Inspector design" section that matches the code at a high level. It does not record the absence of MVVM, the threading model, any numeric limit, the `.exe`-only and environment allow-list rules, the single-subscription limit, the same-origin rule for OAuth endpoints, or the trace file format.
- **Sample README.** `Samples\McpInspector\README.md` says "Choose **Legacy**" without saying the selector is inside the collapsed "Connection and client options" expander, labelled "Protocol behavior".
- **File and type names.**
  - `McpInspectorContent.cs` holds `McpInspectorSchema` and `McpInspectorUriTemplate`.
  - `McpInspectorActions.cs` also holds `McpInspectorPrimitive` and `McpInspectorItem`.
  - `McpInspectorPresentation.cs` also holds `McpTraceRow`.
  - `McpInspectorTransportTrace.cs` also holds `McpInspectorTracedTransport`.
  - `McpExtensionOperations.cs` also holds five records.
- **Conventions.**
  - Fields are `_camelCase` in Session, ProcessTransport, Subscription, OAuthLoopback and TransportTrace, but `camelCase` in the views, Trace, Redactor and StaticAppPreview. `.editorconfig` has no naming rule.
  - Handlers are `OnXxx` in the main view and `StartTask` / `ListSkills` in the Extensions view.
  - Type prefixes mix `McpInspector*` and `Mcp*`.
- **Readability.** C# is reasonably spaced, apart from brace-less one-line `if`s (`McpInspectorPresentation.cs:263-267`) and a one-line try/catch (354–355). XAML is jammed: several elements per line and long attribute runs.

## UI/UX & Accessibility

**Done well**
- Every interactive control has a ToolTip.
- All brushes are `DynamicResource`; there are no hard-coded colours in scope.
- Status regions use a polite live region and raise `LiveRegionChanged`.
- Headings carry `HeadingLevel`.
- Disabled buttons still show tooltips, via the theme.
- Tab order follows document order sensibly.

**Findings**

| # | Severity | Finding | Where | Fix |
|---|---|---|---|---|
| U1 | Medium | Errors are signalled by colour only (`ErrorBrush` vs `SecondaryTextBrush`), announced politely, shown far from the field, with no focus move | `McpInspectorView.xaml.cs:830-841`; `McpExtensionsView.xaml.cs:304-309` | Prefix "Error:" or add an icon, announce assertively, focus the offending field |
| U2 | Medium | Help is one generic paragraph per view; no help per tab, none for OAuth fields, the trace filter or the dialog; no link to the sample README; no F1 | `McpInspectorView.xaml:116-131`; `McpExtensionsView.xaml:35-39` | Contextual help per tab and a docs link |
| U3 | Medium | Extensions list items have wrong accessible names | See B5 | See B5 |
| U4 | Medium | The traffic list is rebuilt wholesale on every change, which churns focus, scroll and screen-reader output during live traffic | `McpInspectorView.xaml.cs:543` | Append incrementally |
| U5 | Low | Dialog status is a live region but never raises `LiveRegionChanged`; buttons have no access keys or default; no AutomationIds; tooltips just repeat the name | `McpInspectorElicitationDialog.cs:51, 76, 65-89, 157-170` | Raise the event, set `IsDefault`, add ids, move the dialog to XAML |
| U6 | Low | AutomationId coverage is 33/58 and 12/30. Missing on every OAuth field, timeout, headers, environment, roots, sampling, elicitation mode, protocol selector, Subscribe/Unsubscribe, Prepare buttons, traffic type, Clear traffic, payload, all Extensions tabs and several buttons | script output above | Add ids so the UI can be automated |
| U7 | Low | Visible label differs from accessible name | "Server input requests" vs "Elicitation mode" (`McpInspectorView.xaml:217-218`); "Loopback redirect port" vs "OAuth loopback port"; Execute button (B10) | Use `LabeledBy` or matching names |
| U8 | Low | No keyboard shortcuts: no Ctrl+Enter to send or execute, no default button, tabs have no mnemonics, nine buttons lack access keys ("Load into composer" uses a `TextBlock`, line 401) | — | Add input bindings and mnemonics |
| U9 | Low | Disabled states are unexplained: tooltips describe the action, not why it is unavailable. The options expander is disabled outright when connected, so settings in use cannot be viewed. `RootsInput` stays enabled when "Simulate roots" is off, unlike the OAuth panel | `McpInspectorView.xaml.cs:807`; `McpInspectorView.xaml:210-213` | Read-only instead of disabled; explain in tooltip |
| U10 | Low | Fixed sizes: 53–57 px JSON boxes for arguments, environment, headers and roots; fixed-width filter controls; 11 px row text; no splitters, so panes cannot be resized | `McpInspectorView.xaml:158, 175, 180, 212, 215, 358, 361, 388` | Minimum heights, splitters, 12 px minimum |
| U11 | Low | Empty lists show nothing; the address box has no example | `ItemsList`, `TrafficList` | Placeholder text |
| U12 | Low | Terminology drifts: "capability" means both discovered tools/resources and negotiated capabilities; traffic / trace / messages; "Protocol behavior" vs "era" vs Legacy/Modern; Subscribe vs Watch | throughout | Pick one term each |
| U13 | Low | Trace payload is a single unindented line up to 24,000 characters. "Environment overrides" does not say the child receives only an allow-listed environment. Arguments are raw JSON with no skeleton from the schema | `McpInspectorRedactor.cs:25`; `McpInspectorProcessTransport.cs:94-98` | Indent payloads; explain in tooltip/help |
| U14 | Info | `PasswordBox` and `Expander` have no themed style in `WorkspaceTheme.xaml` (it styles Button, TextBox, CheckBox, ComboBox, TabControl, TabItem, ToolTip), so focus visuals and glyph contrast fall back to defaults | `McpInspectorView.xaml:193-196` | Check visually in dark and high-contrast themes |

## Testing

**Inventory.** 36 test methods across the nine files: Actions 12, Trace 6, stdio integration 4, HTTP integration 2, modern client 3, extension operations 6, extensions SDK 1, UI 2.

**Coverage gaps** (High in aggregate), confirmed by searching the tests for each symbol:
- **Legacy SSE:** no test at all, although the README advertises it.
- **HTTP security:** nothing covers `OriginHandler` cross-origin rejection, `IsOAuthRequestAsync`, `ValidateHeaders`, the "HTTPS required with credentials" rule, `AuthServerSelector`, `AuthorizeAsync` or `ReadRequestTargetAsync`.
- **Process transport failure paths:** non-exe path, missing file, bad working directory or environment, early exit, the 4 MiB frame limit, stderr truncation, kill after the grace period.
- **`McpInspectorPresentation`:** no direct tests of any of its methods (argument, map, roots and method parsing, trace matching, content and trace descriptions, replay, file read/write, secret masking, completion parameters).
- **Redactor and envelope:** no direct tests; only three cases reach them through the trace tests.
- **Session:** request and connect timeouts, cancellation, `NotifyAsync`, roots and sampling handlers, legacy subscribe, protocol-version mapping.
- **URI templates and paging:** no negative template cases; no test of the page and item caps.
- **Views:** no view-model tests (there are none to test). The UI tests cover one stdio happy path and shell close. Not covered: the Request tab, notifications, cancel, error display, import/export/replay, HTTP or OAuth UI, the elicitation dialog, watching, Extensions flows, the preview, keyboard or accessibility.

**Test-quality issues**
- **UI tests may never run** (Medium): `DesktopFact` skips unless `BRIAREUS_DESKTOP_EXE` is set (`tests\Briareus.UiTests\DesktopFactAttribute.cs:13-17`).
- **Possible flake** (Low–Medium): the UI tests select the tool with `Assert.Single(sidebar.Items…)` immediately (`McpInspectorWorkflowTests.cs:23-24, 61-62`) instead of the `SelectTool` helper, which first waits for the default workspace.
- **Timing race** (Low): `LegacyStdioDiscoversAndCallsTools` asserts the asynchronously drained stderr line "fixture ready" straight after a round trip.
- **Fixed delay** (Low): the fixture's 400 ms `Task.Delay` (`tests\Briareus.McpFixture\Program.cs:55`) leaves 1.6 s of margin against the 2 s grace period.
- **Multi-scenario tests** (Low) blur arrange/act/assert: `SdkExtensionsInspectDeterministicResponses` (tasks, skills, a digest failure and apps in one), `ReadOutputIssue_DetectsSchemaMismatchAndToolError`, `Import_ReplacesReviewDataAtomically`, `PrepareExecution_ValidatesToolArgumentsAndCreatesUniqueProgressTokens`.
- **Assertions inside background fixtures** (`McpExtensionsSdkIntegrationTests.cs:95-99`) only surface after the 10 s lifetime expires.
- **Hand-rolled HTTP server** (Low): about 200 lines, sequential accept, in `McpInspectorHttpIntegrationTests.cs`. It is fragile if the SDK's concurrency changes; an in-process Kestrel host would be simpler.
- **Naming** mixes `Method_Scenario` with sentence style (`CreateTaskToolRequestPreservesTypesAndSetsProgressToken`, `LegacyStdioDiscoversAndCallsTools`).
- **Dead code is tested, live code is not:** `PrepareCompletion` has a test; `CreateCompletionParameters` does not.

**Good practice.** No arbitrary sleeps in the tests; loopback port 0 rather than fixed ports; a real out-of-process stdio fixture; polling waits with messages; every test has a `///` summary; and the assertions on headers, session id, DELETE and the routing header are meaningful.

## Strengths

- **Process launching:** full-path `.exe` only, `UseShellExecute = false`, `ArgumentList`, null-character checks, and an allow-listed environment (`McpInspectorProcessTransport.cs:53-112`). Shutdown closes stdin, waits 2 s, then kills the tree (115–143). Disposal is idempotent (225–251).
- **Bounded everywhere:** 4 MiB stdout frames, 16 KiB stderr lines, 400 trace entries, 24,000-character previews, capped paging with repeated-cursor detection, 32 M-character import and 40 MB file limits, bounded OAuth request reads.
- **HTTP hygiene:** redirects and cookies off, platform TLS validation, HTTPS required for remote endpoints with credentials, reserved headers rejected, one `HttpClient` per session disposed after the MCP client (`McpInspectorSession.cs:344-358`).
- **OAuth basics:** loopback on 127.0.0.1 only, exact route and state checks, duplicate parameters rejected, the browser launched only for a trusted origin, a no-store reply that does not echo the code.
- **Trace:** thread-safe by lock with snapshot reads; typed id correlation (string vs number); truncated frames are omitted rather than partially redacted; atomic export via temp file and move; imports are sanitised and bounded.
- **Async discipline:** `ConfigureAwait(false)` consistently in library code and deliberately absent in views; timeouts are told apart from user cancellation by exception filters; the session's dispose is idempotent.
- **Culture:** invariant parsing for timeout and port; current culture for display counts.
- **URI templates:** a careful RFC 6570 implementation with surrogate-aware prefixes and strict UTF-8.
- **Schema validation:** never fetches remote `$ref`s (`McpInspectorContent.cs:27-30`).
- **Summaries on every type and member**, and the architecture section matches the code at a high level.

## Top 10 prioritized recommendations

1. **Fix OAuth discovery (B1).** Allow `/.well-known/` anywhere in the path for the approved issuer origin, and test `OriginHandler` and `IsOAuthRequestAsync` with all three URL shapes.
2. **Take human review time out of the request timeout (B2).** Preserve the operator's input when a timeout does occur.
3. **Switch display and trace JSON to the relaxed encoder (B3).** Indent trace payloads at the same time.
4. **Verify and fix the static preview (P1).** Reuse the HTML editor's hardened host (S4) and add a UI test that the preview renders.
5. **Detect connection loss (B4).** Add a session `Closed` event and reflect it in the badge and controls.
6. **Introduce view models and a session interface (A1, A3).** Bind state and commands, delete `UpdateControls` and the eight flags, and unit-test the state machine.
7. **Harden redaction (S1, S2).** Use pattern-based key matching, one shared secret-forms implementation, a sane minimum length, and table-driven tests.
8. **Close the test gaps.** Priorities: legacy SSE, the origin filter, process-transport failure paths, `McpInspectorPresentation`, the redactor and the envelope. Make the UI tests run in CI and use `SelectTool`.
9. **Fix the accessibility defects.** Extension list item names (B5), colour-only errors (U1), the duplicate access key (B8), accessible names that differ from labels (U7), the dialog's live region (U5), and the missing AutomationIds (U6).
10. **Remove dead and duplicate code and clean up messages.** Drop `CompleteAsync`, `SetLogLevelAsync`, `ReadProtocolVersion` and the second completion builder; centralise the modern-version check and paging; replace magic strings and `SelectedIndex` casts with enums; use a dedicated input exception so "(Parameter 'x')" and raw JSON errors stop reaching users; add `<returns>` and `<exception>` docs and record the limits in `docs\architecture.md`.
