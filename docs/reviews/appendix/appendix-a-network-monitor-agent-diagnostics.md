> **Status of this document.** This is a delegated, read-only sub-review. Its author read the code but did not build, test or run the application.
> Treat every finding here as **reported, not independently verified**, unless it is listed below or in the main report (`../briareus-review.md`).
> Where this document and the main report disagree, the main report reflects what was actually run.
>
> **Checked against the code or by running, after this was written:**
> - **NM-B1 is overstated as High.** The mechanism is real (confirmed by reading), but the default interval is 60 s and the workspace caps at 64 devices, so a poll cycle cannot outlast the interval at default settings. It needs a much shorter user-set interval plus many unreachable devices. Rated Medium in the main report.
> - **NM-B2, NM-B5 and T-DH1** were confirmed by reading the cited lines. None was executed.
> - Nothing else in this document was independently checked.

# Code review: Network Monitor, Agent Diagnostics plugin, DevUI companion host

## Summary

**Method.** I read every in-scope source, XAML, project and test file in full, plus `docs\architecture.md`, `README.md`, the two contracts, and the shell's lifecycle and theme code for context. Nothing was built, run or modified. Findings marked *(inferred)* rest on documented WPF, WebView2 or .NET behaviour I could not run; everything else follows directly from the code.

| Project | Verdict |
|---|---|
| **Briareus.Tools.NetworkMonitor** | The domain core is strong: bounded, validated, clock-injected, with atomic persistence and CSV-injection defence. The weak point is everything around it. An 837-line code-behind owns all workflow and validation, mutates state before persisting, and rebuilds every grid on each poll. `NetworkMonitorSession` has no tests. There are five confirmed functional bugs, two of them significant. |
| **Briareus.Tools.DevUi** | Small and security-conscious: stdin-delivered token, origin-pinned WebView2, credential-free profiles. Remaining issues are code-behind logic, magic provider indices, an unobserved companion exit, access-key collisions and thin tests. |
| **Briareus.DevUi.Host** | The loopback boundary is well built: host, origin and constant-time token checks, cleared configuration, constrained Foundry endpoints. Remaining issues are stringly-typed providers, a property that validates and throws, a thin CSP, and missing negative tests on the auth middleware. |

Cross-cutting:
- No MVVM anywhere; both views manipulate controls directly.
- Errors are signalled by colour alone.
- XML `<summary>` coverage is 100% of types, methods and properties, but there is no `<returns>`, `<exception>` or method-level `<param>` anywhere.
- No analyzers or warnings-as-errors are configured in `Directory.Build.props`.

## Metrics

### Per-file code metrics

Docs columns are `documented/total` for `///` comments. "Methods" includes constructors.

**Briareus.Tools.NetworkMonitor** (3,367 C# lines + 570 XAML)

| File | Lines | Types | Methods | Props | Fields | Methods over 40 lines |
|---|---|---|---|---|---|---|
| LocalNetworkSampler.cs | 131 | 2/2 | 6/6 | – | 0/3 | – |
| NetworkLatencyChart.cs | 97 | 1/1 | 4/4 | – | 0/5 | `OnRender` 35–88 (54) |
| NetworkMaintenanceSchedule.cs | 41 | 1/1 | 2/2 | – | – | – |
| NetworkMonitorData.cs | 104 | 5/5 | 1/1 | – | 1/1 | – |
| NetworkMonitorModels.cs | 74 | 8/8 | – | – | – | – |
| NetworkMonitorPresentation.cs | 175 | 10/10 | 19/19 | 1/1 | 1/1 | – |
| NetworkMonitorReporting.cs | 71 | 1/1 | 7/7 | – | – | – |
| NetworkMonitorSession.cs | 380 | 1/1 | 20/20 | 6/6 | 0/17 | `PollOnceAsync` 257–300 (44) |
| NetworkMonitorState.cs | 620 | 2/2 | 37/37 | 8/8 | 0/15 | `ApplySamples` 230–286 (57); `EvaluateAlert` 400–449 (50) |
| NetworkMonitorStore.cs | 109 | 1/1 | 4/4 | – | 0/5 | – |
| NetworkMonitorTool.cs | 20 | 1/1 | 1/1 | 3/3 | – | – |
| NetworkMonitorView.xaml.cs | 837 | 2/2 | 53/53 | 3/3 | 0/11 | `RefreshWorkspace` 638–681 (44) |
| NetworkSyslogReceiver.cs | 137 | 1/1 | 7/7 | 1/1 | 0/7 | – |
| NetworkTargetHistory.cs | 163 | 2/2 | 12/12 | 1/1 | 1/6 | – |
| NetworkTelemetry.cs | 171 | 3/3 | 7/7 | – | 0/4 | – |
| WindowsNeighborCache.cs | 133 | 1/1 | 5/5 | – | 0/2 | `ReadAsync` 18–65 (48) |
| WindowsSystemCounters.cs | 104 | 3/3 | 7/7 | – | 0/9 | – |
| **Total** | **3,367** | **45/45** | **192/192** | **23/23** | **3/86** | |

**Briareus.Tools.DevUi** (983 C# lines + 218 XAML)

| File | Lines | Types | Methods | Props | Fields | Methods over 40 lines |
|---|---|---|---|---|---|---|
| AgentDiagnosticsTool.cs | 20 | 1/1 | 1/1 | 3/3 | – | – |
| AgentDiagnosticsView.xaml.cs | 420 | 1/1 | 24/24 | 1/1 | 0/7 | `RunAsync` 340–382 (43) |
| DevUiBrowser.cs | 197 | 1/1 | 9/9 | 1/1 | 0/5 | `ThemeScript` 142–189 (48) |
| DevUiProcess.cs | 180 | 1/1 | 5/5 | 2/2 | 0/6 | `StartAsync` 33–86 (54); `DisposeAsync` 89–135 (47) |
| DevUiProfile.cs | 166 | 2/2 | 5/5 | – | 0/3 | `Validate` 40–92 (53) |
| **Total** | **983** | **6/6** | **44/44** | **7/7** | **0/21** | |

**Briareus.DevUi.Host** (760 lines)

| File | Lines | Types | Methods | Props | Fields | Methods over 40 lines |
|---|---|---|---|---|---|---|
| AgentCatalog.cs | 160 | 2/2 | 5/5 | 2/2 | 0/1 | `Register` 20–61 (42) |
| ApiResponseAssistant.cs | 78 | 1/1 | 2/2 | – | 0/3 | `Analyze` 17–58 (42) |
| HostSettings.cs | 207 | 1/1 | 12/12 | 13/13 | 0/1 | `ValidateProvider` 81–121 (41) |
| LocalChatClient.cs | 63 | 1/1 | 5/5 | – | 0/1 | – |
| McpTraceAssistant.cs | 119 | 1/1 | 5/5 | – | 0/2 | `Summarize` 54–106 (53) |
| Program.cs | 133 | 1/1 | 3/3 | – | 0/3 | `Main` 19–62 (44) |
| **Total** | **760** | **7/7** | **32/32** | **15/15** | **0/11** | |

Documentation depth, all three projects:
- `<returns>`: 0. `<exception>`: 0. `<remarks>`: 0.
- `<param>` appears only on positional records and primary constructors (93 / 11 / 2). No method parameter is documented.
- Eleven positional types have no `<param>` tags: the eight row records in `NetworkMonitorPresentation.cs:146–174`, `ParentChoice` (View:836), `AlertCandidate` (State:619) and `RegisteredAgent` (AgentCatalog:152).

Other counts:
- `async void`: 16 in NetworkMonitor (15 view handlers plus `OnEventTimer`), 7 in DevUi, 0 in Host.
- Direct `DateTimeOffset.UtcNow/Now` calls: 15 in NetworkMonitor (8 in Session), 0 elsewhere.
- Lines over 140 characters: `NetworkMonitorView.xaml` 51 (max 292), `AgentDiagnosticsView.xaml` 29 (max 319), `HostSettings.cs` max 214.

### XAML control metrics

| | NetworkMonitorView.xaml | AgentDiagnosticsView.xaml |
|---|---|---|
| Buttons | 20 | 8 |
| TextBox / PasswordBox | 15 / 0 | 9 / 1 |
| ComboBox | 2 | 2 |
| CheckBox | 2 | 1 |
| DataGrid / TreeView | 7 / 1 | 0 / 0 |
| TabItem | 8 | 3 |
| Expander | 1 | 1 |
| **Interactive total** | **56** | **25** |
| With `ToolTip` | 56/56 | 25/25 |
| Explicit `AutomationProperties.Name` | 30/56 | 11/25 |
| Name from Content, Header or `Label.Target` | 26 | 14 (9 via `Label.Target`) |
| `AutomationProperties.AutomationId` | 25/56 | 8/25 |
| `LabeledBy` / `Label Target=` | 0 | 11 labels |
| Hard-coded colours in XAML | 0 | 0 |
| Help affordance | "Workflow help" Expander (152–158) | "Workflow help" Expander (84–95) plus `ProviderNote` |
| Live status region | `StatusText`, Polite (566–567) | `Status`, Polite (213–215) |

The NetworkMonitor total excludes the `MonitorTabs` container and the custom `NetworkLatencyChart`. The DevUi total excludes the WebView2 created in code, which does have a Name and AutomationId.

## Confirmed Bugs

### Briareus.Tools.NetworkMonitor

**NM-B1 — High (conditional). Alerts and availability stop working when a poll cycle takes longer than the interval.** Rules: functional correctness, KISS.
- Where: `NetworkMonitorSession.cs:241–245`, `NetworkMonitorState.cs:261–266` and `393–397`.
- Evidence: the loop is `await RequestPollAsync; await Task.Delay(IntervalSeconds)`, so the real period is cycle duration plus interval. State treats any gap over `IntervalSeconds * 2` as a break: `if (previous is not null && sample.Timestamp - previous.Timestamp > cadenceLimit) { ForgetContinuity(...) }`. That clears both the anchor and the alert candidate.
- Failure: the minimum interval is 5 s, parallelism is 6, and a failing TCP probe takes 2 s. With about 16 or more unreachable TCP devices (or about 31 unreachable ICMP-only devices) the cycle exceeds 5 s. Every sample then resets the candidate count to 1, so with the default `AlertAfterSamples = 2` no alert ever fires. No observed or down time accrues, and statuses fall back to "Awaiting check" between cycles. This happens exactly during a wide outage.
- Fix: poll on a fixed cadence with `PeriodicTimer`, and derive the continuity limit from the measured cycle (for example `max(2 × interval, interval + lastCycleDuration + slack)`). Add a state test for it.

**NM-B2 — High. A failed save leaves the device form open, and each retry adds a duplicate device.** Rules: correctness, SRP, Law of Demeter.
- Where: `NetworkMonitorView.xaml.cs:199–207` and `241–242`; `NetworkMonitorSession.cs:125–128`.
- Evidence: `session.State.UpsertTarget(target); await session.SaveAsync(); CloseDeviceForm();`. If `SaveAsync` throws, the form stays open and `deviceBeingEdited` is still `null`. The next Save runs `original?.Id ?? Guid.NewGuid()` and inserts a second device.
- Failure: this is guaranteed whenever `workspace.json` was unreadable at start, because `storageAvailable = false` makes every save throw "The saved workspace is unreadable…". It also happens on any transient I/O error.
- The same mutate-then-save pattern repeats at 284–285, 299–300, 316–322, 442–443, 472–473, 546–547 and 564–565. Each reports an error although the in-memory change was applied.
- Fix: move "mutate and persist" into session commands that either roll back or report "applied, not saved". Set `deviceBeingEdited = target.Id` immediately after the upsert.

**NM-B3 — Medium. An unreadable workspace is reported only in the Events tab, then floods the event log.** Rules: error quality, robustness.
- Where: `NetworkMonitorSession.cs:226–231` and `289–298`; `NetworkMonitorView.xaml.cs:69–81`.
- Evidence: the load failure is recorded with `AddEvent("Local storage", …)`, while the view shows "Monitoring is stopped. Add devices or select Start monitoring when ready."
- Failure: every later poll cycle calls `SaveAsync`, which throws, is caught, and adds another "Polling" event (lines 294–298). `OnEventTimer` does the same for each Syslog batch (357–360). The 200-entry event list fills with the same message and evicts Syslog and neighbor events. There is no way in the UI to reset or repair the store.
- Fix: surface the failure in the status bar or a banner with an action (back up and start fresh). Do not attempt saves while storage is unavailable.

**NM-B4 — Medium. Field `MaxLength` values disagree with the validation limits, and the resulting error is misleading.** Rules: correctness, error quality, DRY.
- Where: `NetworkMonitorView.xaml:248, 252, 466` (`MaxLength="80"`) versus `NetworkMonitorState.cs:574–579` (`Group.Length > 64 || Role.Length > 64`).
- Failure: a 65–80 character group or role is rejected with "Enter a device name, an IP address or hostname, and a valid TCP port when needed.", which names none of the offending fields.
- Also `SettingsSustain MaxLength="2"` (XAML:451) while the state allows 1–100 (State:556), so 100 cannot be typed.
- Fix: one source of truth for limits, and field-specific messages.

**NM-B5 — Medium. The latency chart is invisible to assistive technology, and its tooltip only works over drawn pixels.** Rules: accessibility, Name/HelpText.
- Where: `NetworkLatencyChart.cs:9, 28–30`; `NetworkMonitorView.xaml:302–303`.
- Evidence: the class derives from `FrameworkElement` and has no `OnCreateAutomationPeer` override, so the `AutomationProperties.Name` and `HelpText` it sets are never exposed. The comment "updates the accessible summary" is therefore wrong. It draws no background, so hit-testing succeeds only on lines and text.
- Fix: override `OnCreateAutomationPeer` with an image-type peer, and draw a transparent background rectangle.

**NM-B6 — Low–Medium. "Repeat daily" does not keep local time across daylight-saving changes, contrary to its tooltip.** Rules: README/behaviour match.
- Where: `NetworkMaintenanceSchedule.cs:15` (`elapsed.Ticks % TimeSpan.TicksPerDay`) versus `NetworkMonitorView.xaml:478` ("Repeat the schedule at the same local times each day").
- Failure: a 02:00 daily window moves to 01:00 or 03:00 local time after a DST transition.
- Fix: evaluate recurrence in `TimeZoneInfo.Local`, or reword the tooltip.

**NM-B7 — Low. The 24-hour daily-window rule differs between the view and the state.**
- Where: View `538–541` rejects `>= 1 day` ("must be shorter than 24 hours"); `NetworkMonitorState.cs:610–612` rejects only `> 1 day` ("can last up to 24 hours").

**NM-B8 — Low. Unknown link speed is shown as "0 b/s", and the placeholder branch is unreachable.**
- Where: `LocalNetworkSampler.cs:107` clamps with `Math.Max(0, adapter.Speed)`, so `Throughput`'s `< 0 => Missing` arm (`NetworkMonitorPresentation.cs:135`) never runs. The first sample after start also shows "0 b/s" rather than "—".

**NM-B9 — Low. Parameter names leak into user-facing messages.**
- Where: `NetworkMonitorState.cs:143, 165` pass `nameof(...)` to `ArgumentException`. The status bar shows, for example, "Choose a valid device group within the workspace's pause limit. (Parameter 'group')".

**NM-B10 — Low. A dead Syslog receive loop still shows as running.**
- Where: `NetworkSyslogReceiver.cs:129–132`. A non-cancellation `SocketException` writes one event and ends the loop. `SyslogEnabled` (Session:55) stays true and the button keeps saying "Stop Syslog". Any other exception type becomes an unobserved task exception, because the loop is started with `_ = ReceiveAsync(...)` (line 40).

**NM-B11 — Low. Partial IPv4 input is silently reinterpreted.**
- Where: `NetworkMonitorView.xaml.cs` `ReadDeviceForm` (around 229–232) uses `IPAddress.TryParse` and then `address.ToString()`. Typing "10.1" stores "10.0.0.1".
- Fix: require four octets, or show the normalised value for confirmation.

**NM-B12 — Low. Neighbor-cache ageing produces repeated "New neighbor" events.**
- Where: `NetworkMonitorSession.cs:313–324`. The baseline is only the previous read, so an entry that expires and returns is announced again. This competes with Syslog for the 200-event cap.

**NM-B13 — Low. A future-dated latest sample blocks recording.**
- Where: `NetworkMonitorState.cs:255` and `NetworkTargetHistory.cs:37`. After a backwards clock correction, or with a hand-edited file, new samples are skipped until the clock catches up. `Restore` does not reject future timestamps.

### Briareus.Tools.DevUi

**DU-B1 — Medium. A companion that exits mid-session is never noticed.** Rules: process handling.
- Where: `DevUiProcess.cs`. Nothing subscribes to `Exited` or awaits `WaitForExitAsync` after `StartAsync`. `AgentDiagnosticsView.xaml.cs:385–396` derives the UI state only from `companion is not null`.
- Failure: if the host crashes, the status still says "DevUI is ready", the browser shows a dead page, and the Connection form stays disabled until the user presses Stop.
- Fix: expose an exit task or event and move the view to the stopped state with a message.

**DU-B2 — Low–Medium. A malformed profile shows the raw `JsonException` text.**
- Where: `DevUiProfile.cs:121–122` has no translation; `AgentDiagnosticsView.xaml.cs:365–373` prints `GetBaseException().Message`. The user sees something like "'x' is an invalid start of a value. Path: $ | LineNumber: 0 | BytePositionInLine: 0."

**DU-B3 — Low. Page-load timeout shows the generic "The operation has timed out."**
- Where: `DevUiBrowser.cs:71` (`ready.Task.WaitAsync(TimeSpan.FromSeconds(20), …)`). Compare the tailored 35-second message at `DevUiProcess.cs:79`.

**DU-B4 — Low. Temp-file cleanup can mask the real failure.**
- Where: `DevUiProfile.cs:158–164`. `File.Delete(temporary)` in `finally` is unguarded, unlike `NetworkMonitorStore.RemoveTemporaryFile`.

**DU-B5 — Low. Killing the process tree may close the user's browser.** *(inferred)*
- Where: `DevUiProcess.cs:116`. On the 3-second timeout path, `Kill(entireProcessTree: true)` would also terminate a browser the companion launched for Entra sign-in (`AgentCatalog.cs:134–148`), if that browser is a descendant process.

### Briareus.DevUi.Host

**DH-B1 — Low. Startup failures outside three exception types exit with no error signal.**
- Where: `Program.cs:56`. The launcher falls back to the generic "exited before it was ready" text (`DevUiProcess.cs:162`). Stderr is discarded (`DevUiProcess.cs:166–179`), so no diagnostics survive.

**DH-B2 — Low. `throw new InvalidOperationException();` carries no message.** `Program.cs:32`.

**DH-B3 — Info. The stdin/stdout encoding contract is implicit.** The launcher writes UTF-8 (`DevUiProcess.cs:52–54`); the host reads `Console.In` with its default console code page (`Program.cs:23`). It works only because System.Text.Json escapes non-ASCII by default. Set `Console.InputEncoding` and `OutputEncoding` to UTF-8 in `Main`.

## Security

### Briareus.Tools.NetworkMonitor

- **S-NM1 — Medium–Low. Syslog traffic forces a full workspace rewrite every second.** `NetworkMonitorSession.cs:340–366` calls `SaveAsync` on each timer tick with events. `CaptureData()` (State:311–315) materialises up to 32,768 samples plus about 69,000 buckets on the UI thread. UDP source addresses are spoofable, as the architecture doc acknowledges, so anyone able to reach the bound address can cause sustained disk and UI load and evict real events. Fix: debounce persistence, store events separately or append-only, and rate-limit per source.
- **S-NM2 — Low. Binding a LAN address exposes a UDP port with only a source-IP allowlist.** `StartSyslog` (Session:157–180) rejects wildcard addresses and uses `ExclusiveAddressUse`. The UI caption (XAML:551) does not warn that sender identity is unauthenticated.
- **S-NM3 — Low. Bidirectional and format characters are not stripped from Syslog text.** `NetworkSyslogReceiver.cs:103–104` replaces only `char.IsControl` characters. A sender can visually spoof text in the Events grid. Not exploitable beyond display.
- **S-NM4 — Low. No durable flush before the rename; no cleanup of stale temp files.** `NetworkMonitorStore.cs:74–83` uses `FlushAsync` rather than `Flush(flushToDisk: true)`. `Dispose` cancels an in-flight save (Session:212) and nothing removes old `workspace-*.tmp` files at start.
- **S-NM5 — Info. `BRIAREUS_NETWORK_MONITOR_DATA` redirects storage** (Session:34–35). Same-user trust, but it is a test hook in production code.
- Good: `arp.exe` is launched by full System32 path, with `UseShellExecute=false`, `ArgumentList`, a timeout and a kill (`WindowsNeighborCache.cs:26–64`). P/Invokes pin `DllImportSearchPath.System32`. CSV cells are quoted and formula-neutralised. Load is bounded to 64 MB with count caps.

### Briareus.Tools.DevUi

- **S-DU1 — Low–Medium. Outbound WebSocket connections from the page may not be covered.** *(inferred)* `DevUiBrowser.cs:65–67` blocks non-origin requests through `WebResourceRequested`, which is not known to cover WebSocket or WebTransport. The host's CSP has no `connect-src` (see S-DH1). A script injected through rendered model output could exfiltrate over `wss://`.
- **S-DU2 — Low. The companion inherits the full environment** apart from four removed variables (`DevUiProcess.cs:57–60`), including `DOTNET_STARTUP_HOOKS` and `ASPNETCORE_HOSTINGSTARTUPASSEMBLIES`. Same-user trust; consider an allowlist.
- **S-DU3 — Info.** The API key necessarily becomes managed strings (`ApiKeyBox.Password`, the startup JSON). The key is redacted from error text (View:368–371) and cleared on shutdown (View:53).
- Good: 256-bit random token (`DevUiProcess.cs:64`) sent over stdin, never on the command line or in the environment. Strict validation of the advertised URL (150–153). InPrivate profile with host objects, web messages, DevTools, autofill, new windows, permissions and downloads all disabled (`DevUiBrowser.cs:47–63`). Navigation and resources pinned to scheme, host and port (124–126). Theme CSS is built only from `#RRGGBB` values and JSON-encoded (172, 192–196). Profiles never contain the key (`DevUiProfile.cs:104`, tested).

### Briareus.DevUi.Host

- **S-DH1 — Low–Medium. The CSP is minimal.** `Program.cs:130` sets only `frame-ancestors 'none'; base-uri 'none'; object-src 'none'`. Add at least `connect-src 'self'` and, if the DevUI bundle allows, `default-src 'self'`. This closes S-DU1.
- **S-DH2 — Low. Security headers are set only on authorised responses** (`Program.cs:127–130`); 401 and 403 responses carry none.
- **S-DH3 — Low. `Sec-Fetch-Site: same-site` is accepted** (`Program.cs:113`). The token still gates access, so this is defence-in-depth only. Consider allowing only `same-origin` and `none`.
- **S-DH4 — Info. `Build` clears a process-wide environment variable** (`Program.cs:85`), a global side effect that also runs inside the test process.
- Good: Kestrel binds `IPAddress.Loopback` port 0 (78). Configuration sources and logging providers are cleared (74–75). The middleware checks remote address, Host header and port (104–105), exact Origin (112), and a single-valued token with `FixedTimeEquals` (119–121). Request body and connection limits are set (80–81). Foundry endpoints are restricted to HTTPS, default port, the `.services.ai.azure.com` suffix and anchored path patterns (`HostSettings.cs:146–160, 201–206`). Resource names use an anchored regex that excludes `/` (197). `HttpClient` disables redirects and cookies (`AgentCatalog.cs:25–31`). Stdin EOF stops the host (`Program.cs:39–43`), so it cannot be orphaned.

## Architecture & Design

### Briareus.Tools.NetworkMonitor

- **A-NM1 — High. No MVVM; `NetworkMonitorView` is a God class.** `NetworkMonitorView.xaml.cs` has 837 lines, 53 methods and 15 `async void` handlers across eight tabs. It contains input parsing and validation (`ReadDeviceForm`, `WouldCreateCycle` 254–265, `ReadLocalScheduleTime` 816–829, settings 462–470, maintenance 525–541), file I/O (`WriteReportAsync` 141–157), confirmation dialogs (799–801) and all view state (lines 667–725 are direct `.Text`, `.Content`, `.IsEnabled` and `.Visibility` assignments). None of this is unit-testable. Fix: one view model per tab with `ICommand`, `INotifyDataErrorInfo` and `ObservableCollection`; dialog and file services behind interfaces.
- **A-NM2 — Medium. Law of Demeter and leaky persistence.** The view calls `session.State.X(...)` and must then remember `await session.SaveAsync()` in nine places. This is the root cause of NM-B2. Expose intention-revealing commands on the session.
- **A-NM3 — Medium. `NetworkMonitorState` has too many responsibilities.** 620 lines and 37 methods cover inventory, settings, group and interface pauses, events, maintenance, sample ingestion, the alert state machine, status projection, persistence mapping and validation. Split out an alert engine, an inventory and a maintenance calendar. `ApplySamples` (57 lines) and `EvaluateAlert` (50 lines) mix abstraction levels.
- **A-NM4 — Medium. `NetworkMonitorSession` is tightly coupled and untestable.** It constructs its own store and telemetry (Session:13–18, 34–35), calls `DateTimeOffset.UtcNow` eight times, and owns a `DispatcherTimer`. Its thread-safety depends on being created and called on the UI thread, which is true today only because the awaits omit `ConfigureAwait(false)`. That affinity is not documented. Inject the store, a telemetry interface and `TimeProvider`.
- **A-NM5 — Medium. The polling loop has no fault reporting.** `PollOnceAsync` catches five exception types (294–295). Anything else ends `RunPollingLoopAsync` permanently while `State.IsRunning` stays true and the UI shows "Pause monitoring". The stale exception then resurfaces on the next Pause at `await pollingLoop` (line 89).
- **A-NM6 — Medium. Grids are rebuilt wholesale on every change.** `ReplaceRows` (729–742) reassigns `ItemsSource`. This discards user sort and scroll position *(inferred from DataGrid behaviour)* and loses the topology selection whenever any health label changes (389–400). Each action triggers two or three refreshes: `SaveAsync` notifies, then explicit calls, then `ExecuteAsync`'s `finally`.
- **A-NM7 — Low. Duplicate validation in two layers.** Cycle check (View 254 vs State 585), host check (View 229–237 vs State 574–576), threshold order (View 466 vs State 555), ports in three places, maintenance duration (NM-B7).
- **A-NM8 — Low. Three implementations of "write temp file then move".** `NetworkMonitorView.WriteReportAsync`, `NetworkMonitorStore.SaveAsync`, `DevUiLocalFile.SaveAsync`.
- **A-NM9 — Low. Redundant or dead code.**
  - `transitions` semaphore (Session:14) is already guarded by the view's `busy` flag.
  - `writes` semaphore (Session:15) duplicates `writeGate` (Store:11).
  - `OperatingSystem.IsWindows()` checks in a `net11.0-windows` assembly (`WindowsSystemCounters.cs:13, 39`; `WindowsNeighborCache.cs:21`).
  - A redundant `OrderBy` on already chronological samples (View:363).
  - Interface rows are sorted in the sampler (`LocalNetworkSampler.cs:83–84`) and again differently in the view (`RefreshLocal`).
  - Optional parameters "from releases that support them" (`NetworkMonitorData.cs:76, 82`) while `CurrentVersion` has never changed.
- **A-NM10 — Low. Exceptions are used for ordinary input validation** throughout the view (`throw new ArgumentException("Enter a device name.")`), caught by a type filter in `ExecuteAsync` (764–765).
- **A-NM11 — Low. Properties do real work.** `Targets`, `MaintenanceWindows`, `PausedGroups`, `Events` and `Alerts` (State:50–65) allocate and sort on every access. `UpdateSelectionActions` and the `Selected*` getters call them repeatedly.
- **A-NM12 — Low. Inconsistent lifecycle.** This view relies on `Window.Closed` and cancels pending saves; Agent Diagnostics implements `IWorkspaceShutdown`. Implement it here to flush the final save.
- **A-NM13 — Info.** "Poll now" disables the whole toolbar and tab control for the duration of the poll (View:745–780), which can be many seconds when hosts are down.

### Briareus.Tools.DevUi

- **A-DU1 — Medium. Logic in code-behind.** `AgentDiagnosticsView.xaml.cs` (420 lines) holds profile mapping (`ReadProfile`, `ApplyProfile`), visibility rules, session orchestration and prompt file I/O (243–257).
- **A-DU2 — Medium. Magic indices and stringly-typed providers.** `ProviderBox.SelectedIndex` values 0–4 are hard-wired at 92–112, 127 and 304–319, coupled to the item order in XAML:106–110 and to `Providers` (line 16). The same string literals recur in `DevUiProfile.Validate`, `HostSettings` and `AgentCatalog`. Use an enum or a provider-descriptor table.
- **A-DU3 — Low. The launcher/host protocol is duplicated, not shared.** Signal prefixes appear in `DevUiProcess.cs:11–12` and `Program.cs:14–15`. The header name is a literal in `DevUiBrowser.cs:116` and a constant in `Program.cs:16`. The startup JSON is an anonymous object (`DevUiProfile.cs:95–110`) matched to `HostSettings` by convention. No contract test spans both sides.
- **A-DU4 — Low. Validation rules differ between the two processes.** Instructions 4,000 vs 8,192 characters; model 200 vs 256; tenant must be a GUID in the launcher but any resource segment in the host; the Foundry path is checked only by the host.
- **A-DU5 — Low. `RunAsync` catches every exception except `OutOfMemoryException`** (View:365) and prints it, so programming errors look like user errors.
- **A-DU6 — Info.** Unused names `Tabs` and `EntraIds` (XAML:96, 158). The project is named DevUi while the feature and tool id are "Agent Diagnostics".

### Briareus.DevUi.Host

- **A-DH1 — Medium. Adding a provider means editing string switches** in `AgentCatalog.Register` (34–50), `RegisterFoundryAgents` (87–107), `HostSettings.Addresses` (52–59), `ValidateProvider` (84–120), and the three launcher-side sites in A-DU2. A provider strategy would localise this.
- **A-DH2 — Low. `HostSettings.Addresses` is a property that validates, allocates and throws** on every access, and is called as `_ = Addresses;` for its side effect (83). Make it a method computed once in `Read`.
- **A-DH3 — Low. `Program` mixes entry point, composition and authorisation middleware** (101–132). Extract a middleware class for independent testing.
- **A-DH4 — Low. `Task.Run(Console.In.Read)`** (Program:39) parks a thread-pool thread for the process lifetime.
- **A-DH5 — Low. `ApiResponseAssistant` parses the JSON twice** (line 45 and again inside `JsonSchemaOperations.Infer`). `Summarize` (53 lines) mixes counting and formatting.
- **A-DH6 — Info.** An unkeyed singleton `HttpClient` is registered in DI (AgentCatalog:25) and could shadow other resolutions. All package references are preview or alpha builds.

## Code Quality & .NET Practices

### Briareus.Tools.NetworkMonitor

- **Async.** The 15 view handlers funnel through `ExecuteAsync`. Its filter covers `IOException`, `InvalidDataException`, `UnauthorizedAccessException`, `InvalidOperationException`, `ArgumentException` and `Win32Exception`; anything else crashes the application. `OnEventTimer` (Session:340) is `async void` on a timer with a narrower filter.
- **IDisposable.** `Session.Dispose` (199–213) never disposes `shutdown`, `transitions`, `writes` or the linked `polling` source. `NetworkMonitorStore.writeGate` is never disposed.
- **CancellationToken.** `SaveAsync`, `SetEnabledAsync`, `PollNowAsync` and `RefreshNeighborsAsync` take no token; everything hangs off the single `shutdown` token. `Task.Run(…, cancellationToken)` at 272 cannot interrupt the work.
- **Comparers.** Paused interfaces are stored `OrdinalIgnoreCase` (State:21) but snapshotted and compared `Ordinal` (Session:263, `LocalNetworkSampler.cs:9, 56`).
- **Culture.** Parsing is invariant and strict. CSV is invariant. Display uses the current culture. Persisted alert text is invariant (State:474). One inconsistency: the Maintenance grid shows `"g"` dates (Presentation:117) while the form requires `yyyy-MM-dd HH:mm` (View:19).
- **P/Invoke.** Signatures and struct layout are correct. Prefer `LibraryImport` source generation on .NET 11.
- **Rendering.** `OnRender` allocates unfrozen `Pen`s and a `Typeface("Segoe UI")` at size 11 on every render (`NetworkLatencyChart.cs:57, 64, 95–96`), ignoring inherited font settings. Brushes are fetched with `TryFindResource` at render time, so a theme change does not repaint until the next sample.
- **Ordering.** `Targets` is documented as "workspace order" (State:49–50) but is `Dictionary` enumeration order, which is unspecified after removals.

### Briareus.Tools.DevUi

- Async and disposal are correct. `DevUiProcess` implements `IAsyncDisposable` with an `Interlocked` guard, drains both pipes and uses `ConfigureAwait(false)`. The view serialises work with `operation` and `completion` and awaits it in `ShutdownAsync`.
- `OnLoaded` is `async void` and awaits `ApplyThemeAsync`, which catches only `InvalidOperationException` and `COMException` (View:57–65; Browser:79–90).
- `CoreWebView2Environment.CreateAsync` and `EnsureCoreWebView2Async` cannot be cancelled; the token is checked only between steps (Browser:45–50).
- Hard-coded colours: `DevUiBrowser.cs:26` (`DefaultBackgroundColor`), and fallbacks at 145–150. `PreferredColorScheme = Dark` is fixed (line 52).
- `Debug.WriteLine` (`DevUiProcess.cs:129, 177`) is compiled out of Release builds, so there is no diagnostics path.
- Synchronous `FileStream` opens before async reads (`DevUiProfile.cs:115`; View:243).

### Briareus.DevUi.Host

- `Main` awaits correctly and disposes the application with `await using`. No `ConfigureAwait` is needed in ASP.NET Core.
- `HttpClient` is a singleton over `SocketsHttpHandler`, disposed by the container. No `PooledConnectionLifetime`, which is acceptable for a short-lived process.
- `HostSettings` has public `init` setters on an internal type and no immutability after validation.
- `LocalChatClient.Dispose` is intentionally empty. `GetService` is correct.
- No analyzers, `AnalysisLevel` or `TreatWarningsAsErrors` are set in `Directory.Build.props`.

## Documentation & Naming

**All three projects**
- `<summary>` coverage is complete: 58/58 types, 268/268 methods and constructors, 45/45 properties. Private fields and constants are 3/118.
- Depth is shallow: no `<returns>`, `<exception>` or `<remarks>`; no method parameter is documented; thrown exceptions are undocumented even where callers depend on them (the `ExecuteAsync` filter).
- Architecture decisions are recorded in `docs\architecture.md` ("Network Monitor design", "Agent Diagnostics design"), and the claims I checked match the code: retention figures, atomic replacement, loopback binding, token over stdin. Missing: the threading model, the alert state machine, the storage-versioning policy, and the reason for `arp.exe` over the IP Helper API.

**NetworkMonitor — inaccurate or misleading comments**
- `NetworkLatencyChart.cs:18`: "updates the accessible summary" (not exposed; NM-B5).
- `NetworkSyslogReceiver.cs:61`: "without dequeuing on its UI thread mid-write" (it does dequeue on the UI thread).
- `NetworkMonitorState.cs:49`: "in workspace order".
- `NetworkMaintenanceSchedule.cs:3` says "fixed-offset daily", contradicting the tooltip (NM-B6).
- `NetworkSyslogReceiverTests.cs:9`: "without opening a socket", while the first test opens one.

**NetworkMonitor — naming**
- Formatter methods are nouns: `Devices`, `History`, `Alert`, `Event`, `Interface`, `Neighbor`, `Maintenance`, `Health` (`NetworkMonitorPresentation.cs`); `Timestamp`, `Integer`, `Decimal` (`NetworkMonitorReporting.cs`), the last shadowing `System.Decimal`.
- `MaintenanceWindow` collides conceptually with WPF `Window`; the view has locals named `window` of both kinds.
- `WarningLatencyMs` and `CriticalLatencyMs` sit beside `LatencyMilliseconds`.
- `MonitorSettings` lacks the `Network` prefix its siblings have.
- Handler names mix `OnStartClicked` and `OnAddDevice` styles.
- "Parent" in code is "Upstream" in the UI.

**DevUi and Host — naming**
- `Visible(bool)` and `Providers` in the view are vague.
- Two names for one concept: `ReadyPrefix` (launcher) and `AddressSignal` (host).

**Readability**
- C# is well spaced, with a few lines over 150 characters (State:558; Presentation:146; HostSettings:205 at 214).
- XAML is dense: 51 and 29 lines over 140 characters, with several elements jammed on one line (`AgentDiagnosticsView.xaml:77, 81, 138, 159, 196–202`; `NetworkMonitorView.xaml:233–256, 439–479`).

## UI/UX & Accessibility

### Briareus.Tools.NetworkMonitor

- **U-NM1 — Medium. Errors are indicated by colour alone and announced politely.** `SetStatus` (View:783–793) changes only `Foreground` to `ErrorBrush`. In high contrast the shell maps `ErrorBrush` to `WindowText`, so errors look identical to normal status. Add an "Error:" prefix or icon and announce errors assertively.
- **U-NM2 — Medium. Keyboard focus is lost after every action.** `ExecuteAsync` sets `Toolbar.IsEnabled = false; MonitorTabs.IsEnabled = false` (753–754) and re-enables them later. Disabling the ancestor of the focused control drops focus. Only the successful Save device path restores it (View:211). Use a busy overlay without disabling, or save and restore focus.
- **U-NM3 — Medium. Validation feedback is one message at the bottom of the window.** There is no inline error, no focus move to the offending field, and some messages are ambiguous ("Enter a port from 1 to 65535." serves both the TCP and Syslog ports).
- **U-NM4 — Medium. Tabbing through the grids is cell by cell.** *(inferred)* `MonitorTable` (XAML:54–97) does not set `KeyboardNavigation.TabNavigation="Once"`, so leaving a 64 × 7 grid takes hundreds of Tab presses or Ctrl+Tab. The cell style defines no focus cue, and the default dark focus border sits on a dark background.
- **U-NM5 — Medium–Low. Access-key collisions.** Alt+E is both `_Export CSV…` (148) and `_Edit device` (218). Alt+S is both `_Start monitoring` (132) and `_Save device` (260) while the form is open. With duplicates WPF moves focus rather than invoking. Twelve other buttons have no mnemonic. Field labels are `TextBlock`s, so no input has an access key or `LabeledBy`.
- **U-NM6 — Low–Medium. Disabled states are unexplained.** "Start Syslog" is disabled until monitoring runs, but its tooltip (548) and the caption (551) do not say so. "Pause group" is disabled for ungrouped devices without explanation.
- **U-NM7 — Low–Medium. Removal confirmation omits the consequence.** "Remove {name} from monitoring?" (View:309) does not say that history and alerts are deleted (State:114–116). The buttons are generic OK and Cancel.
- **U-NM8 — Low. Selection contrast.** Selected rows use `SelectedBackgroundBrush` (#263C42) on #121922, about 1.5:1 by my calculation, plus a subtle text tint. That is below the 3:1 WCAG 1.4.11 guideline. The brush is in the shell theme and is applied at XAML:89–92.
- **U-NM9 — Low. Missing empty states** for Alerts, Maintenance, Neighbors and Events. Devices, Topology and the chart have them.
- **U-NM10 — Low. Summary cards are not live and not grouped.** Caption and value are separate `TextBlock`s (XAML:161–198), and counts change silently.
- **U-NM11 — Low. Inconsistent terminology.** "Degraded" card versus "Warning"/"Critical"; "stopped" versus "paused"; "30-day uptime" versus "Availability"; "Alerts to review" versus "Alerts"; inconsistent ellipsis and verb use.
- **U-NM12 — Low. Dates are free text** in a fixed format. Use `DatePicker` plus a time field, or validate as the user types.
- **U-NM13 — Low. Fixed pixel widths** on form fields and columns (231–257, 273–277), with no trimming or cell tooltips. "Awaiting check" in a 92 px column is at risk under text scaling.
- **U-NM14 — Info. Only part of the retained history is visible.** The UI shows the latest 60 of 512 samples and no hourly or daily rollups; those appear only in the CSV. Jitter and packet loss appear only in the History summary line. The README's "dashboard" and "inspect retained history" are partly met.
- **U-NM15 — Info.** Help is a single paragraph. It does not cover thresholds, upstream suppression, Neighbors or interface pause. There is no F1 or per-tab help.
- Good: every interactive control has a tooltip; headings carry `HeadingLevel`; health is always text as well as colour; all brushes are `DynamicResource`; the status region is live; the Start button's accessible name updates; tree items have composite accessible names (XAML:341).

### Briareus.Tools.DevUi

- **U-DU1 — Medium. Colour-only errors**, as in U-NM1 (`AgentDiagnosticsView.xaml.cs:399–409`).
- **U-DU2 — Medium–Low. Access-key collisions when Foundry fields are visible.**
  - S: `_Start DevUI` (64) and `Azure _sign-in` (152).
  - T: `S_top` (72) and `_Tenant ID` (161).
  - V: `Sa_ve profile…` (81) and `_Version` (140).
  - I: `System _instructions` (122) and `Application client _ID` (166).
  - The four Test-prompt buttons have no mnemonics (194–203).
- **U-DU3 — Low–Medium. The Connection form is disabled during a session with no explanation on the tab** (View:392–395). The hint is inside the collapsed help expander.
- **U-DU4 — Low–Medium. High-contrast support in the embedded page is partial.** *(inferred)* The dark colour scheme is fixed and only eight CSS variables are overridden (`DevUiBrowser.cs:52, 152–171`). Other DevUI variables keep dark-scheme values under a light high-contrast theme. `DefaultBackgroundColor` is a fixed dark colour (line 26).
- **U-DU5 — Low.** Default context menus are disabled (line 55), removing right-click copy and paste. Downloads are cancelled silently (line 63).
- **U-DU6 — Low.** `AutomationId` on 8 of 25 controls; the profile buttons, most inputs and the checkbox have none.
- Good: `Label` with `Target` on every input; tooltips on all controls; contextual `ProviderNote`; placeholder empty state; live status; themed focus style on the password box; the WebView has a Name and AutomationId.

### Briareus.DevUi.Host

No UI of its own. It serves the Microsoft DevUI bundle unchanged. Assistant replies are plain Markdown with actionable wording (`ApiResponseAssistant.cs:31, 40, 56`).

## Testing

### Briareus.Tools.NetworkMonitor

**What exists**
- `NetworkMonitorStateTests`: 9 tests.
- `NetworkTelemetryTests`: 7 methods, 26 cases.
- `NetworkSyslogReceiverTests`: 4 methods, 8 cases.
- `NetworkProbeIntegrationTests`: 1 test.
- `NetworkMonitorWorkflowTests`: 1 UI test.

**Quality**
- The state tests use a fixed clock and have meaningful assertions, including availability maths, bucket splitting, and alert start and resolve times.
- **T-NM1 — Medium. Multi-scenario tests.** `Availability_OmitsGlobalGroupAndDevicePauseIntervals` covers three pause types. `Alerts_RecordSustainedSeverityChangesAndRecovery` has four act/assert phases. `Store_RoundTripsWorkspaceAndPreservesItWhenAReplacementIsCancelled` covers round trip, event cap, alerts and cancellation. Arrange, act and assert are interleaved, and the first failure hides the rest.
- **T-NM2 — Medium. The cancellation test does not test what its name claims.** A pre-cancelled token makes `writeGate.WaitAsync` throw at `NetworkMonitorStore.cs:64` before any temp file exists. The cleanup path is never exercised, and `Assert.Single(folder.EnumerateFiles())` passes trivially.
- **T-NM3 — Low. Real sockets with polling waits.** `Listener_ReceivesOneLoopbackDatagram` loops on `Task.Delay(20)` and times out as `TaskCanceledException` with no message. `ProbeAsync_RecordsAnAvailableLoopbackService` sends a real ICMP echo. Both use ephemeral ports and five-second deadlines, so the flake risk is low.
- **T-NM4 — Low. Three naming conventions** across the files: `Area_Behaviour`, `Method_Behaviour`, and unseparated sentences.
- **T-NM5 — Medium. The UI test is shallow.** It asserts only button enabled states and that the JSON file contains the device name. It does not check the device row, a health value, status text, or reload after restart, although its comment claims "durable configuration". Timeout messages are phrased as success statements. Cleanup uses a non-recursive `directory.Delete()`.

**Gaps**
- `NetworkMonitorSession` has no tests: enable/disable transitions, the storage-unavailable path (NM-B2, NM-B3), Syslog start/stop, neighbor diffing, the event timer, loop fault behaviour.
- All view logic: `ReadDeviceForm`, cycle detection, schedule parsing including DST-invalid times, settings validation.
- `NetworkMaintenanceSchedule`: no direct boundary tests for `IsActive` and `Overlaps`.
- `NetworkTargetHistory`: `Trim` retention at 14, 30 and 365 days; the 512-sample eviction; `RestoreBucket` rejection rules.
- `NetworkMonitorData.EnsureSupported` and the store's negative paths: wrong version, null sections, capacity overflow, corrupt JSON, oversize file.
- State negatives: `ValidateSettings` bounds, `NormalizeTarget` rejects, the 64-device cap, duplicate IDs on restore, the alert cap, slow-cycle cadence (NM-B1).
- Syslog: rejection of an unregistered sender, `UpdateSources`, IPv4-mapped normalisation, drop-oldest overflow, bind failure. Extracting an `IsApproved(IPAddress)` method would make this testable.
- Telemetry failure paths: refused or timed-out TCP, DNS failure, cancellation.
- `NetworkMonitorPresentation`: topology with orphan parents, IPv6 endpoint brackets, throughput and duration formatting.
- CSV under a non-invariant culture such as `de-DE`.
- No coverage collector is referenced in any test project.

### Briareus.Tools.DevUi

- `DevUiProfileTests` has 4 methods (7 cases); `AgentDiagnosticsWorkflowTests` has 1 UI test.
- Good: the wire message and saved file are checked for credential separation; four unsafe-endpoint cases; a save and reopen round trip.
- **T-DU1 — Medium. Security-relevant pure logic is untested.** `DevUiProcess.ReadAddressAsync` (138–163) and `DevUiBrowser.Allows` (124–126) are private. Make them internal static and table-test hostile inputs: wrong host, userinfo, query, default port, over-length line, control characters.
- **T-DU2 — Medium. `Validate` negatives are missing:** unknown provider or authentication, length limits, missing model or agent name, identical comparison version, invalid tenant or client GUID, query or fragment. `OpenAsync` with oversize, malformed or `null` content is also untested, as is `DevUiLocalFile` failure cleanup.
- **T-DU3 — Low.** The UI test waits up to 45 s for the status text "demo is ready". It needs the WebView2 and ASP.NET runtimes, and does not check the browser element or send a message.
- **T-DU4 — Low.** No test feeds `CreateStartupMessage` output into `HostSettings.Read` (A-DU3).

### Briareus.DevUi.Host

- `HostTests` has 6 methods (10 cases); `McpTraceAssistantTests` has 2.
- Good: tests use the real package pipeline on an ephemeral loopback port; an in-process fake OpenAI-compatible provider verifies the outbound request; keyed agent registration is checked without network access.
- **T-DH1 — High. The token check is never tested with a wrong token.** All 401 assertions send no header (`HostTests.cs:34–37`). Missing cases: wrong token of the same length, different length, duplicated header, `Sec-Fetch-Site: cross-site`, a matching `Origin` being accepted, right host with the wrong port, `localhost` as Host. Only `Cache-Control` is asserted among the security headers.
- **T-DH2 — Medium. One test with about 15 assertions** (`DevUiServesItsUiAndRespondsOnlyToAuthorizedLoopbackRequests`) covers authorisation, origin, host, static UI and three agents. Split it.
- **T-DH3 — Medium. `Program.Main`'s stdin/stdout protocol has no test:** the ready signal, error signals, exit on EOF.
- **T-DH4 — Low. `HostSettings` negatives are missing:** invalid or short token, agent name containing `/`, non-default Foundry port, invalid authentication, remote endpoint without a key, key with control characters, oversize or null input.
- **T-DH5 — Low.** Assistants: `status=` parsing, oversize input, more than 400 entries, method-name sanitisation and top-eight ordering are untested.

## Strengths

**NetworkMonitor**
- The domain is clock-injected and deterministic: state methods take `now` (`NetworkMonitorState.cs:124, 138, 230, 289`).
- Everything is bounded: 64 targets, 256 windows, 4,096 alerts, 200 events, 512 samples per device, 64 MB file, 4,096-byte datagrams, a 128-slot drop-oldest channel.
- The store is carefully written: sibling temp file, `CreateNew`, move with overwrite, cleanup that does not mask the original error (`NetworkMonitorStore.cs:61–108`), and it refuses to overwrite an unreadable workspace.
- Stale results are discarded if a device's host or port changed during the poll (`NetworkMonitorSession.cs:275–280`).
- Probes are hardened: unicast-only targets, per-step timeouts, parallelism of 6, cancellation propagated, expected failures turned into sample detail (`NetworkTelemetry.cs`).
- The neighbor cache reader is safe and locale-independent (`WindowsNeighborCache.cs`).
- CSV output is invariant, quoted, formula-neutralised and BOM-prefixed.
- Alerting handles sustained thresholds, upstream suppression and maintenance exclusion, with tests.
- The poller starts paused and makes no network calls until the user acts.

**DevUi**
- The secret-handling design is sound: stdin-only token and key, a strict ready-line parser, an origin-pinned InPrivate WebView2, credential-free profiles, key redaction in errors.
- The startup and shutdown sequence is robust: 35-second deadline, EOF, three-second grace, tree kill, pipe draining (`DevUiProcess.cs:89–135`).
- It integrates with the shell's `IWorkspaceShutdown` contract.
- Static event subscriptions are removed on unload.

**Host**
- Layered loopback authorisation and constant-time comparison.
- Configuration and logging are cleared to prevent overrides and secret logging.
- Foundry endpoint allowlisting prevents Entra tokens being sent elsewhere.
- Input limits on every assistant.
- Integration tests run the real pipeline.

## Top 10 prioritized recommendations

1. **Fix the cadence logic (NM-B1).** Poll on a fixed period with `PeriodicTimer` and base the continuity limit on measured cycle time. Add a regression test with many timing-out devices at a 5-second interval.
2. **Make mutations atomic with persistence (NM-B2, A-NM2).** Give the session command methods that roll back or report "applied, not saved". Set the edit identity after the first upsert. Surface an unreadable store prominently with a recovery action, and stop the per-cycle error events (NM-B3).
3. **Introduce view models (A-NM1, A-DU1).** Start with the device form, settings and maintenance in Network Monitor, moving parsing and validation into testable classes with `INotifyDataErrorInfo`. Do the same for the Agent Diagnostics connection form, replacing magic indices with a provider enum or descriptor.
4. **Add negative tests for the host's authorisation (T-DH1).** Wrong token, duplicate header, cross-site fetch, same-origin accepted, wrong port and `localhost`. Add a launcher-to-host contract test and tests for `ReadAddressAsync` and `Allows`.
5. **Test `NetworkMonitorSession` (A-NM4).** Inject the store, a telemetry interface, `TimeProvider` and a timer abstraction. Cover transitions, storage failure, Syslog lifecycle and loop faults. Add a catch-all with a visible "monitoring stopped unexpectedly" state (A-NM5).
6. **Fix accessibility regressions.** Add an automation peer and hit-test background to the chart (NM-B5). Add text or an icon and an assertive announcement for errors in both views (U-NM1, U-DU1). Stop disabling the whole tab control per action, or restore focus (U-NM2). Set `TabNavigation="Once"` and a visible focus cue on grids (U-NM4). Resolve the access-key collisions (U-NM5, U-DU2).
7. **Stop replacing `ItemsSource` on every poll (A-NM6).** Use `ObservableCollection` with keyed in-place updates so sort, scroll and selection survive. Debounce refreshes.
8. **Reduce persistence cost and Syslog amplification (S-NM1).** Debounce saves, move `CaptureData` and serialisation off the UI thread, store events separately, and rate-limit Syslog per source. Implement `IWorkspaceShutdown` to flush on exit and clean stale temp files.
9. **Harden and observe the companion.** Add `connect-src 'self'` (and `default-src 'self'` if feasible) to the CSP and set headers on all responses (S-DH1, S-DH2). Detect companion exit in the plugin (DU-B1). Translate JSON and timeout errors (DU-B2, DU-B3). Set UTF-8 console encodings explicitly (DH-B3). Keep a redacted diagnostics channel instead of discarding stderr.
10. **Remove duplication and drift.**
    - Single source for field limits and validation messages (NM-B4, NM-B7, A-NM7, A-DU4).
    - One shared atomic-write helper (A-NM8).
    - Shared protocol constants (A-DU3).
    - Delete the dead and redundant code in A-NM9.
    - Correct the inaccurate comments and tooltips (NM-B6 and the Documentation section).
    - Add `<param>`, `<returns>` and `<exception>` where callers rely on them.
    - Enable analyzers and warnings-as-errors.
    - Split the multi-scenario tests and adopt one naming convention.
