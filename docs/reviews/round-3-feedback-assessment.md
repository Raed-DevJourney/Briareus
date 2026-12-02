# Round-3 feedback assessment and Opus review

## Scope and baseline

The supplied `briareus-review-round-3.md` audited an intermediate working tree. This assessment checks findings against the pushed baseline `26577d1` and the subsequent hardening changes; it does not assume every allegation is still current.

The requested expansion is approved: editable shapes, pictures and text; a categorized collection of original built-in shapes/icons plus local imports; rulers; and an editable project format. The user also selected **all verified report defects, delivered in prioritized stages**, excluding the report's unrelated feature wishlist.

**This document records the first hardening batch, not completion of that expansion or the entire repository-wide remediation.** Editable objects, project persistence, the artwork gallery and rulers have not been implemented in this batch. Import/rendering safety and document/history ownership must be addressed before those features are added.

## 1. Help findings

| Finding | Assessment and action | Evidence or remaining scope |
| --- | --- | --- |
| HLP-SEC-01: quadratic list continuation | Confirmed and fixed. Each item is accumulated with one `StringBuilder` and parsed once | The regression joins 20,000 continuation lines and verifies less than 8 MiB of allocation for an approximately 80 KB source. The former repeated concatenation would allocate hundreds of megabytes |
| HLP-SEC-02: excessive native text objects | Confirmed and fixed for guide rendering. Structure is bounded before WPF construction | Adversarial tests cover headings, blocks, columns, rows, list items, emphasis runs and aggregate text-element count. Rendering also validates programmatically assembled guides |
| HLP-SEC-03: trusting reported stream length | Confirmed and fixed. Reads count actual bytes in chunks with one over-limit probe byte; only one BOM is removed | A forward-only stream whose `Length` and `Position` throw is accepted at 512 KiB and rejected at 512 KiB plus one byte. Existing path checks remain; this is not a new handle-based defense against every filesystem path race |
| HLP-SEC-04: controls and repeated search allocation | Confirmed and addressed for guide text. Invisible control/directional overrides are displayed as escaped code points; plain text is cached; topic filtering uses a hash set | Normal multilingual prose is retained. Tool descriptions are treated as literal, bounded metadata rather than parsed emphasis |
| HLP-BUG-01: native Find intercepts Ctrl+F | Fixed by preview keyboard routing to topic search, rather than relying on the viewer's bubbling command route | Native automation sends Ctrl+F from the focused document and verifies search receives focus. Native printing behavior is not changed in this batch |
| HLP-BUG-02: section selection reset traps arrows | Confirmed and fixed. Selection is retained, with explicit re-commit behavior | Closed-combo Down selects successive sections. Enter or an explicit item click can revisit the selected section; dismissing the dropdown does not jump |
| HLP-BUG-03: WebView2 swallows F1 | Not reproduced in the focused Markdown editor. Its current WPF SDK forwards accelerator input into normal WPF key events | A native test focuses the actual `Formatted Markdown editor` child and verifies F1 opens the Markdown guide. Agent Diagnostics, HTML preview and MCP preview still need their own real-input checks; this result is not generalized to all four surfaces |
| HLP-BUG-04: minimized/always-front guide | Confirmed and fixed. The guide is an independent taskbar window; reopening restores it; the shell explicitly closes it on exit | Existing app-help and context-help workflows still work. A native test minimizes and reopens the guide |
| HLP-BUG-05: enabled empty section list | Confirmed and fixed | Zero results disable the section list and show an explanation in the reading pane; clearing search restores topics |
| HLP-BUG-06: numbering restarts after tables | Confirmed and fixed | `HelpList.StartIndex` preserves the first explicit number. The renderer test verifies a procedure continues at 4 after a table |
| HLP-BUG-07: heading jumps to bottom | Addressed by an explicit document-relative scroll offset | The calculation aligns a selected heading near the top where the remaining extent allows it. Choosing the same section again is covered by native automation |
| HLP-BUG-08: shell/tool identifier collision | Confirmed and fixed without changing plug-in identifiers | Context lookup uses `FindTool`, separate from shell lookup. A fake tool named `getting-started` receives its own guide |
| HLP-BUG-09: grouped edge cases | Partially addressed: multiword AND search, inline-code pipes, normalized ragged rows, and deferred topic scrolling after layout | Fenced code blocks and nested lists are not part of the documented small Markdown profile; adding them is not necessary for this batch. The bundling target already executes without an `Inputs` shortcut and copies changed guide files; the assertion that merely omitting an input necessarily makes it stale is not established |

### Resource budgets and failure handling

The guide file limit remains 512 KiB of strict UTF-8. Parsed text is capped at 512 Ki UTF-16 characters. `HelpContentLimits` bounds each guide to:

| Structure | Maximum |
| --- | --- |
| Top-level blocks | 2,000 |
| Headings, including subsections | 200 |
| Columns per table | 16 |
| Body rows per table | 500 |
| Items per list | 500 |
| Emphasis runs per text | 256 |
| Aggregate text elements, counting texts and runs | 10,000 |

Limits reject excessive structure; they do not silently truncate a guide. A rejected tool guide becomes an explicit diagnostic note telling the user to ask the plug-in author to correct `help.md`. The tool remains available. Invalid file encoding or size is still reported through package diagnostics.

Handwritten ragged tables are normalized rather than rejected: missing cells become empty cells, while extra cells are preserved as text in the last header column. Literal pipes inside inline code remain part of the code. This avoids a compatibility regression identified by Opus.

## 2. Image Studio findings

| Finding | Action in this batch | Remaining scope |
| --- | --- | --- |
| IS-R3-BUG-01: fractional export bounds and second fitting | Fixed. Limits are evaluated against rounded requested dimensions; reduced output is validated. PNG export rasterizes its already-computed size exactly | Tests cover fractional sources that round over the area budget and the exact 8,192 x 163 output from a 5,000 x 100 source at 4x |
| IS-R3-BUG-02: blurry diagonal pencil | Fixed with an explicit pixel-aligned stroke mode and clipped Bresenham stepping | Tests verify binary coverage at stroke opacity, no diagonal neighbor bleed, self-overlap, undo/redo and clipping of distant off-canvas endpoints. Smooth brush behavior is retained |
| IS-R3-BUG-03: text-field focus remains after painting | Fixed. The canvas is focusable with the existing focus style, and clicking transfers focus | Native automation focuses the color field, paints, verifies canvas focus, and undoes using Ctrl+Z without editing the color |
| IS-R3-BUG-04: failed capture/stuck stroke | Fixed. Capture failure completes the stroke; movement paints only with capture and the left button pressed | The normal native painting workflow passes. A real OS capture-denial injection is not part of the test batch |
| IS-R3-BUG-05: busy, filter and shutdown gaps | Partially addressed. Layer selection/visibility/opacity obey model-level busy guards; a missing filter selection is rejected before snapshot allocation | Paint-to-icon flattening, cancellation through filters/export/icon encoding and other mutation/read seams remain to be verified and repaired |
| IS-R3-BUG-06: history LOH and blur performance | History tiles changed from 256 x 256 to 128 x 128 | Each full snapshot is now 65,536 bytes, below the usual 85,000-byte LOH threshold. Canvas buffers and full-image filter work can still allocate large objects. Separable/cancellable blur remains open |
| IS-R3-BUG-07: SVG compliance gaps | Not changed in this batch | Inherited typography/fill rules, geometry units, CSS colors/font lists and negative radial radius require verification against the supported static profile |
| IS-R3-BUG-08: icon workflow issues | Pending verification against the committed implementation | SVG warning propagation, dialog/busy sequencing and invalid hidden size fields need focused checks before correction |
| IS-R3-BUG-09: grouped edge cases | No-op strokes no longer mark a painting dirty or create history, and report `No pixels changed.`; off-canvas/nonfinite stroke starts are refused; zero-sized viewports preserve fitted zoom | Nonthrowing color validation, pointer bounds display, DPI changes, palette focus cycling, non-US shortcut accessibility and resize thresholds remain open |

### Raster/history decisions

`BrushSettings.PixelAligned` explicitly distinguishes pencil from a one-pixel antialiased brush; changing brush size alone does not silently switch algorithms. Both modes use the same pre-stroke pixels and coverage rules, so opacity still applies once to the whole stroke.

Tile snapshots are taken only after the proposed pixel differs from the current pixel. This avoids empty history entries for fully transparent strokes and identical opaque repaints. Coverage is still cleared when a stroke completes, including coverage that did not require a write.

The canvas suppresses focus-driven `RequestBringIntoView`, while explicit zoom and pointer-anchor scrolling remain available. A first click on an unfocused zoomed canvas must not move the image underneath the pointer.

## 3. Requested Claude Opus review

The user explicitly requested Opus or Fable. **Claude Opus 5.5** reviewed the generated uncommitted hardening batch and the relevant Image Studio context in `26577d1`, read-only. It did not run tests concurrently with the parent's validation.

| Opus finding | Correction and proof |
| --- | --- |
| Focusing the whole zoomed canvas can auto-scroll and paint a stray segment | Suppress the canvas's focus-generated bring-into-view request. Native automation scrolls an 800% canvas to the bottom-right, focuses the color field, clicks the image and verifies the viewport does not move |
| Retaining section selection prevents choosing the same section again | Re-commit on an explicit item click or Enter, without resetting selection. Native automation revisits the selected section after scrolling elsewhere |
| Rejecting one ragged row discards an otherwise useful third-party guide | Normalize rows without losing extra-cell text. Regression verifies short and extra-cell rows |
| Follow-up: dismissing the section dropdown jumps back despite no choice | Only explicit commits trigger the repeated jump. A native Escape-cancellation regression verifies the reading position is preserved |
| Uncertainty: emphasis-like tool descriptions can exceed the parser's run limit during fallback | Confirmed reachable because package metadata validation only requires nonblank text. Treat descriptions as one literal run and explain excessive length. Regression covers 300 emphasis-like markers and an oversized description |

In its narrow follow-up, Opus confirmed the first three corrections and description fallback, and identified the dropdown-cancellation issue subsequently corrected. That last correction is checked by a native regression; this is not a claim that every future drawing feature or every carried-over report issue has been reviewed.

## 4. Verification and limits

Validation uses existing xUnit and FlaUI tooling; FlaUI is appropriate for native WPF. No new test framework or dependencies were introduced.

- Focused Help/package/Image Studio tests: **85 passing**.
- Full unit suite: **581 passing**, none skipped.
- Final solution build: **zero warnings and zero errors**.
- Final native Help and Image Studio batch: **15 passing**, none skipped. This covers eight Image Studio and seven Help workflows, including same-section revisit, Escape cancellation, real focused-browser F1, canvas focus/keyboard undo, and viewport stability.
- The full repository-wide UI suite and DevUI host suite were not repeated for this batch.

Early keyboard-test failures were diagnosed as focus/input problems: mouse clicks targeted the desktop rather than the intended WPF/document or embedded-editor child. The tests now focus the actual controls and verify focus before sending keys, rather than interpreting undelivered keys as an application bug.

One final-batch run exposed an existing filter-test readiness race: `ComboBox.Select(4)` indexed a temporarily empty automation collection immediately after opening the dropdown. The test now waits for the named **Soft blur** item before selecting it. The complete 15-workflow batch was then rerun and passed.

Not claimed: a full visual/high-contrast audit, 5K redraw timing, forced capture denial, all four browser surfaces' F1 behavior, complete SVG import safety, or completion of the report's repository-wide security register.

## 5. Still outstanding

The carried-over SEC-01 through SEC-32 findings, other-tool reliability findings and broad accessibility claims are **not all verified or fixed by this batch**. They remain part of the approved staged scope. Counts and architectural prescriptions in the supplied report are not treated as proof of a defect.

The current Image Studio guide already reflects stroke-level opacity, 8,192-pixel edges, the 16.7-million-pixel area budget, 50-step/256 MiB history, palette, eyedropper and zoom from `26577d1`. The report's stale-help allegations about those features therefore do not describe the current baseline. Other guide-content claims still need code-specific checks.

The next feature implementation must preserve editable objects through project save/load, provide keyboard/numeric alternatives to dragging, integrate object and raster undo coherently, bound imported/project data, and avoid growing the existing Paint view model or SVG renderer into additional mixed-responsibility classes. None of those capabilities is promised as shipped here.
