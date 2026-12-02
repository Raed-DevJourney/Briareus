# Image Studio — review, capability assessment, and improvement plan

Reviewed on 2026-12-02 against the working tree (Image Studio is untracked, uncommitted work).

> **Status: the six correctness items of section 8.1 have been fixed.** Section 9 lists each change, what proves it, where I departed from the recommendation, and what is still open. Sections 1 to 8 and the appendices are the review as written before the fixes; a finding that has since been fixed carries a **Fixed** note.

## 1. Verdict

Image Studio is a tidy, safe, well-documented first version: bounded inputs, atomic file writes, a hardened SVG parser, premultiplied-alpha maths that is correct, and a tooltip on every control.

It is not yet dependable for its two most practical jobs:

- **Icon Studio and Batch Convert produce aliased results when shrinking images.** The "Bilinear" sampler reads only four source pixels per output pixel, so a 512 → 16 px icon ignores about 99% of the artwork.
- **The SVG preview silently draws common SVG features wrongly** (`fill-opacity`, `gradientUnits="userSpaceOnUse"`, dashes), and that wrong picture is what gets exported to PNG and ICO.

The Paint workspace is closer to a demo than a tool: three brushes and five filters, with no zoom, crop, selection, shapes, text, or clipboard.

Structurally, all four workspaces live in one 911-line code-behind class with no bindings and no view models, so most behaviour cannot be unit tested.

## 2. Scope and method

| Activity | Result |
| --- | --- |
| Read all source | 6 C# files (2,158 lines), `ImageStudioView.xaml` (268 lines), `tool.json`, project file, samples, README and architecture sections |
| Build | `dotnet build Briareus.slnx` — 0 warnings, 0 errors |
| Unit tests | `ImageStudioTests` — 8 test methods (11 cases), all pass |
| UI automation | `ImageStudio_OpensTheSpecializedWorkspaces` — passes |
| Behaviour probes | 30 probes run from a throw-away console project outside the repository, calling the plugin's internals. Results are quoted in the findings and listed in Appendix A |
| Visual inspection | The built app was launched and each of the four tabs captured at 3026 × 1930 |

Timings were measured on this machine against a **Release** build of the plugin unless stated otherwise.

No file in `src` or `tests` was modified by this review.

## 3. What Image Studio can do today

### 3.1 Paint & Filters

| Capability | Detail |
| --- | --- |
| Canvas | New transparent canvas, 1–4,096 px per side, at most 4,194,304 pixels (about 2048 × 2048) |
| Open | PNG, JPEG, BMP, GIF, TIFF, ICO, WDP up to 64 MiB. First frame only; the largest frame for ICO |
| Tools | Brush, Pencil, Eraser. Size 1–192 px, opacity 5–100%, colour as hex or a named colour |
| Layers | Up to 8. Add, remove, show or hide, opacity 0–100% |
| Filters | Grayscale, Invert, Sepia, Brightness (−100 to 100), Soft blur (fixed 3 × 3 box). Applied to the selected layer |
| History | Undo and redo for strokes and filters. Up to 20 steps or 72 MiB of snapshots, whichever is smaller |
| Export | PNG, JPEG (quality fixed at 90), BMP, TIFF, GIF. Visible layers are flattened; JPEG and BMP are flattened onto white |
| Hand-off | Send the composite to Icon Studio |

### 3.2 SVG Designer

| Capability | Detail |
| --- | --- |
| Editing | Plain text box, manual **Update preview**, open and save UTF-8 `.svg` |
| Rendering | Native WPF drawing, no browser. Supports `svg`, `g`, `rect`, `circle`, `ellipse`, `line`, `path`, `polygon`, `polyline`, `text`, `linearGradient`, `radialGradient`, `stop`, `title`, `desc` |
| Styling read | `fill`, `stroke`, `stroke-width`, `opacity`, `fill-rule`, `transform` (`matrix`, `translate`, `scale`, `rotate`), inline `style`, `font-family`, `font-size`, `font-weight` |
| Rejected by design | `script`, `foreignObject`, `image`, `use`, `style` elements, `href`, `on*` handlers, external `url()`, processing instructions, DTDs |
| Limits | 262,144 characters, 1 MiB file, 1,500 elements, 24 nesting levels, 64 gradients, 32 transforms, coordinates within ±100,000 |
| Insert shape | Rectangle, circle, line, Bezier path, or text, inserted before `</svg>` |
| Export | PNG at the view box size. Send to Icon Studio (rasterised to fit 512 × 512) |

### 3.3 Icon Studio

| Capability | Detail |
| --- | --- |
| Master | Any supported raster, an SVG file, the current painting, or the current SVG |
| Sizes | One to nine sizes, each 1–256 px. Default `16, 24, 32, 48, 64, 128, 256` |
| Sampler | Bilinear or Nearest |
| Preview | Each size at true pixel size on a light and a dark background |
| Output | One multi-resolution `.ico`. Every frame is PNG-compressed, 32-bit |

### 3.4 Batch Convert

| Capability | Detail |
| --- | --- |
| Queue | Up to 128 files, added by dialog or drag and drop. Duplicates ignored |
| Output | PNG, JPEG (quality 1–100), BMP, TIFF, GIF |
| Resize | Fit within bounds, exact size, or original size. Bilinear or Nearest |
| DPI | Optional override, 24–1,200 |
| Safety | Originals untouched, unique `name_WxH.ext` names, atomic writes, per-file error report, cancel between files |
| Limits | Each image at most 4,096 px per side and 16,777,216 pixels |

## 4. Verified defects

Severity reflects impact on a user of the tool. "Probe" means the behaviour was reproduced by running the code. "Read" means it follows directly from the cited lines.

### 4.1 High

#### IS-01 — Shrinking images aliases badly (Icon Studio and Batch Convert)

- **Where:** `ImageStudioImaging.Resize` and `Interpolate`, `ImageStudioImaging.cs:108–139` and `:262–281`.
- **Cause:** "Bilinear" blends the four pixels around one sample point. It never averages the area an output pixel covers.
- **Probe:** a 512 px row that is black except two white columns in every 32 was reduced to 16 px. Every output pixel came out pure white (255). The correct area average is 15. Inverting the pattern gave pure black where 239 was correct.
- **Impact:** a 512 px master reduced to a 16 px icon keeps roughly 1 pixel in 256. Thin strokes vanish or thicken at random, and photo thumbnails shimmer. This is the core function of two of the four workspaces.
- **Fix:** use area averaging (box filter) whenever the scale factor is below 1, or reduce in halving steps before a final bilinear pass. Offer the sampler as "Smooth" and "Pixel-exact" instead of naming the algorithm. Add a test with the striped pattern above.
- **Fixed** (section 9).

#### IS-02 — The SVG preview silently misdraws common SVG

- **Where:** `StudioSvg.ReadPaintStyle` (`StudioSvg.cs:460–463`) reads only `fill`, `stroke`, and `stroke-width`. `ReadGradients` (`:209–270`) treats every gradient coordinate as a fraction of the shape.
- **Probe results:**

| Input | Expected | Actual |
| --- | --- | --- |
| `fill-opacity="0.5"` on a red rectangle | alpha about 128 | alpha 255 |
| `stroke-dasharray="10 10"` on a line | gaps in the line | solid line |
| Gradient with `gradientUnits="userSpaceOnUse"`, `x2="100"`, black to white | red channel 26, 128, 230 across the shape | 0, 1, 2 — effectively solid black |

- **Impact:** no error is shown. The wrong image is then exported to PNG or packaged into an icon. Figma, Illustrator, and Inkscape all emit `userSpaceOnUse` gradients and `fill-opacity` routinely.
- **Fix:** implement `fill-opacity`, `stroke-opacity`, `stroke-linecap`, `stroke-linejoin`, `stroke-dasharray`, `gradientUnits`, and `gradientTransform`. For anything still unsupported, fail loudly: keep an allow-list of attributes and report the first unsupported one by name instead of ignoring it.
- **Fixed** (section 9), with a warning that names what is not drawn in place of an error.

#### IS-03 — Painting on a large canvas stalls the UI thread

- **Where:** `RefreshPainting`, `ImageStudioView.xaml.cs:376–385`, driven by a 40 ms timer (`:22`).
- **Cause:** every refresh re-composites every layer into a new buffer and builds a new `BitmapSource`, on the UI thread, for the whole canvas.
- **Probe (Release build):**

| Canvas | Layers | Time per refresh |
| --- | --- | --- |
| 640 × 480 | 1 | 11 ms |
| 2048 × 2048 | 1 | 132 ms |
| 2048 × 2048 | 4 | 585 ms |
| 2048 × 2048 | 8 | 1,168 ms |

- **Impact:** the default canvas is smooth. At the maximum canvas size the timer asks for a refresh every 40 ms but each one takes 0.1–1.2 s, so strokes lag behind the pointer and the window stops responding while drawing. A Debug build is three to six times slower (Appendix A).
- **Fix:** render into one `WriteableBitmap` and update only the rectangle the stroke touched. Cache the flattened layers below and above the active layer so a stroke blends three buffers, not eight.

### 4.2 Medium

#### IS-04 — The "busy" lock during background work does not lock anything

- **Where:** `RunPaintWorkAsync` sets `PaintTab.IsEnabled = false`, `ImageStudioView.xaml.cs:408`.
- **Cause:** a selected tab's content is hosted by the `TabControl`, not by the `TabItem`, so disabling the `TabItem` does not disable its content.
- **Probe:** with the tab disabled, a button inside its content reported `IsEnabled = True`.
- **Impact:** while a filter (up to 0.6 s at 2048², measured) or an export runs on a background thread, the toolbar stays live. Painting and undo are guarded by `filterBusy`, but these are not:
  - **Add layer / Remove** (`:132`, `:145`) change the layer list while the export thread enumerates it, which fails the export with "Collection was modified".
  - **New canvas** (`:63`) swaps the document; the finishing filter then marks the new, untouched canvas as having unexported edits.
  - **Open image…** shows the file dialog, then silently does nothing because `RunPaintWorkAsync` returns early.
- **Fix:** disable the tab's content root (name the inner `Grid`) or bind every paint command to one `IsBusy` flag.
- **Fixed** (section 9).

#### IS-05 — SVG `width` and `height` are ignored when a `viewBox` is present

- **Where:** `ReadViewBox`, `StudioSvg.cs:185–206`, used by Export PNG at `ImageStudioView.Operations.cs:88`.
- **Probe:** `<svg width="512" height="512" viewBox="0 0 24 24">` reports a natural size of 24 × 24.
- **Impact:** nearly every icon-set SVG uses a 24-unit view box, so **Export PNG** writes a 24 × 24 file and there is no control to choose another size.
- **Fix:** use `width`/`height` as the natural size and scale the view box into it. Add export width, height, or a scale factor (1×, 2×, 4×).
- **Fixed** (section 9).

#### IS-06 — Brush opacity builds up to nearly opaque within one stroke

- **Where:** `DrawSegment` stamps overlapping dabs every `radius × 0.4` px, `RasterStudioDocument.cs:124–142`.
- **Probe:** opacity 0.5, size 20. A single click gives alpha 128. The middle of a drag gives alpha 248.
- **Impact:** the Opacity slider has almost no visible effect on strokes. The tooltip says "opacity of each brush dab", which is accurate but is not what users expect from an opacity control.
- **Fix:** paint the stroke into a temporary coverage buffer using a maximum blend, then composite that buffer once at the requested opacity. Keep the current behaviour as an optional "Flow" setting if wanted.

#### IS-07 — Unsaved work can be lost without warning

- **Read:**
  - `OnOpenSvg` (`ImageStudioView.Operations.cs:24–33`) replaces the editor text with no prompt.
  - `OnSaveSvg` (`:36–46`) calls `RefreshSvg()` first, so a draft that uses any unsupported feature **cannot be saved at all**.
  - `rasterDirty` is consulted only by `ConfirmReplaceRaster` (`ImageStudioView.xaml.cs:395`). Closing Briareus discards an unexported painting silently.
- **Context:** the YAML, XML, Markdown, and HTML editors all subscribe to the shell's `Closing` event to prompt. Image Studio does not.
- **Fix:** track a dirty flag for the SVG source and the painting, prompt on Open, New, and shell close, and let **Save SVG** write the text even when the preview fails (with a warning).
- **Fixed** (section 9).

#### IS-08 — Export format follows the dialog's filter, not the file name

- **Where:** `ImageStudioView.xaml.cs:107` — `(StudioImageFormat)(picker.FilterIndex - 1)`.
- **Impact:** typing `photo.jpg` while the "PNG image" filter is selected writes PNG data into a `.jpg` file. JPEG quality is hard-coded to 90 (`:114`).
- **Fix:** derive the format from the final extension, fall back to the filter, and expose JPEG quality.
- **Fixed** (section 9).

#### IS-09 — The canvas edge is invisible

- **Where:** the checkerboard is the background of the surrounding `Border`, not of the image, `ImageStudioView.xaml:128`.
- **Seen in the running app:** a 640 × 480 canvas is letterboxed, but the margins look identical to the transparent canvas. Clicking a margin does nothing and gives no feedback.
- **Fix:** draw the checkerboard behind the image only, with a one-pixel outline, on a neutral backdrop.
- **Fixed** (section 9).

#### IS-10 — Size limits reject ordinary developer images

- **Where:** `RasterStudioDocument.MaximumPaintPixels = 4,194,304` (`RasterStudioDocument.cs:40`), `ImageStudioImaging.MaximumDimension = 4096` (`ImageStudioImaging.cs:50`).
- **Impact:** a 4K screenshot (3840 × 2160 = 8.3 MP) cannot be opened in Paint. Neither can a full-screen capture from this machine (3026 × 1930 = 5.8 MP). A 5K screenshot (5120 px wide) is rejected everywhere, including Batch Convert.
- **Fix:** after IS-03 is addressed, raise the paint limit to at least 16 MP and the dimension limit to at least 8,192 px. Batch conversion processes one image at a time and can allow more.

### 4.3 Low

| ID | Finding | Evidence | Suggested fix |
| --- | --- | --- | --- |
| IS-11 | The "one-pixel pencil" is a soft brush. A click at an integer coordinate paints four pixels at alpha 75, not one opaque pixel. | Probe. `ImageStudioView.xaml.cs:217`, `RasterStudioDocument.cs:277` | Snap pencil stamps to the pixel grid and write full coverage |
| IS-12 | "Fit within bounds" enlarges small images: `Fit(100, 100, 1024, 1024)` returns 1024 × 1024. | Probe. `ImageStudioImaging.cs:103` | Add a "Don't enlarge" option, on by default |
| IS-13 | Colours `grey`, `darkgrey`, `rgb(…)`, `hsl(…)`, and `currentColor` are rejected. Named colours come from `System.Drawing.KnownColor`, which is not the CSS list. | Probe. `StudioSvg.cs:113–141` | Use a CSS named-colour table and parse `rgb()`, `rgba()`, `hsl()` |
| IS-14 | Misleading errors. `transform="skewX(10)"` reports "Use up to 32 SVG transforms" because the token pattern only matches lower-case names (`StudioSvg.cs:571`). `width="100%"` reports "Use finite SVG values within ±100,000". | Probe | Match `[A-Za-z]+`, support `skewX`/`skewY`, and name the offending attribute in every message |
| IS-15 | Real-world SVG structure is rejected: a gradient outside `<defs>`, a `<clipPath>` in `<defs>`, and `<tspan>` in text each stop the preview. | Probe. `StudioSvg.cs:212`, `:242`, `:397` | Collect definitions anywhere in the tree. Add `clipPath`, `tspan`, and `use` for local fragments |
| IS-16 | Undo depth drops to 4 steps at 2048 × 2048 because each step stores a full 16 MiB layer copy. Adding or removing a layer and changing visibility or opacity are not undoable. | Probe. `RasterStudioDocument.cs:119`, `:316` | Store only the changed rectangle per step. Make layer operations undoable |
| IS-17 | **Open master…** decodes on the UI thread, unlike **Open image…**. **Save Windows icon…** and **Refresh variants** are enabled with no master and answer with an error. | Read. `ImageStudioView.Operations.cs:114–128` | Decode on a worker. Disable the buttons until a master exists |
| IS-18 | The ICO limit of nine sizes cannot hold a full Windows set, and the default omits 20, 40, and 96. Every frame is PNG-compressed, including small ones. WPF and `System.Drawing.Icon` read the file correctly (probe), but some older tools expect bitmap frames below 256 px. | Read and probe. `ImageStudioView.Operations.cs:212` | Allow up to 16 sizes, offer presets, and offer bitmap frames for sizes under 256 |
| IS-19 | **Insert shape** uses coordinates for a 256-unit canvas, so on a 24-unit view box the shape lands off-canvas. | Read. `ImageStudioView.Operations.cs:58–65` | Scale the inserted shape to the current view box |
| IS-20 | Batch gaps: no way to remove one queued file, dropped folders are ignored silently (`:269`), EXIF orientation is not applied so phone photos convert sideways, and animated GIFs lose all but the first frame without notice. | Read. `ImageStudioImaging.cs:64–83` | See section 7 |
| IS-21 | Handlers are `async void` and only catch a fixed list of exception types (`ImageStudioView.xaml.cs:450`). The shell has no dispatcher-level exception handler, so any other exception type ends the whole application. | Read | Catch broadly at the handler boundary and log. Add a shell-level handler |
| IS-22 | **Open image…** asks to discard the current painting before the file dialog opens. Cancelling the dialog leaves the user having "agreed" to nothing. | Read. `ImageStudioView.xaml.cs:79` | Pick the file first, then confirm |

## 5. User interface and accessibility

Observations come from the XAML and from the running application.

### 5.1 What is good

- **Tooltips:** 51 of 51 interactive controls have one.
- **Help:** a help expander is present on the screen.
- **Status:** one live region announces results to assistive technology.
- **Theme:** theme brushes are dynamic resources, so Windows High Contrast is honoured.
- **Layout:** toolbars wrap on narrow windows.
- **Icon preview:** true-pixel previews on light and dark backgrounds are exactly what an icon author needs.

### 5.2 Issues

| ID | Issue | Evidence | Recommendation |
| --- | --- | --- | --- |
| UI-01 | **Inputs have no visible label.** The toolbars show bare boxes reading `640`, `480`, `#60C9B6`, `20`, `1024`, `1024`, `90`, and one empty box (DPI). Their meaning is available only by hovering. | `ImageStudioView.xaml:96–97`, `:117`, `:125`, `:194`, `:226–232`. Seen in the app | Give every field a visible caption linked with `AutomationProperties.LabeledBy`, and units ("px", "%"). Add placeholder text to the DPI box |
| UI-02 | **Several controls are not themed** and appear as light Windows controls on the dark surface: sliders, the layer list selection, scroll bars, the expander chevron, and the progress bar, which looks 100% full while idle. | The shared theme styles only Button, CheckBox, ComboBox, ListBoxItem (navigation), ScrollViewer, TabControl, TabItem, TextBox, ToolTip | Add shared styles for Slider, ListBox, ScrollBar, ProgressBar, and Expander |
| UI-03 | The help icon in the expander header is almost invisible (dark on dark). | Seen in the app on all four tabs. `StudioIcon` binds its stroke to the foreground of the nearest `Control`, which inside an expander header is not the themed text colour | Bind the stroke to the secondary text brush |
| UI-04 | "Fit within bounds" is clipped to "Fit within boun". | `ResizeMode` width 136, `ImageStudioView.xaml:223` | Size the combo box to its content |
| UI-05 | Controls that do not apply stay enabled: the brightness box for the four other filters, brush size for Pencil, colour for Eraser, width and height for "Original size", and JPEG quality for other formats. | Read | Disable or hide them, and explain why in the tooltip |
| UI-06 | **Painting is mouse-only.** The canvas is an `Image`, which cannot take keyboard focus, and there is no keyboard alternative. No control has an access key. | `ImageStudioView.xaml:129` | Make the canvas focusable with a keyboard cursor (arrows move, Space paints). Add access keys to the main commands |
| UI-07 | Errors are shown only by changing the status text colour. In High Contrast the error brush equals the normal text brush, so the distinction disappears. | `SetStatus`, `ImageStudioView.xaml.cs:460–465` | Prefix an icon and the word "Error", and place SVG errors beside the editor |
| UI-08 | One paragraph of help covers all four workspaces. It omits the size limits, the supported SVG subset, and most shortcuts. | `ImageStudioView.xaml:82–90` | Give each tab its own help with limits, supported features, and shortcuts |
| UI-09 | Icon Studio opens as a large empty panel with no guidance. | Seen in the app | Add an empty state: "Open a master, or use Send to Icons from Paint or SVG" |
| UI-10 | There is no colour swatch or picker, no display of brush size, no brush-shaped cursor, and no zoom. A 32 × 32 image is stretched to fill the pane with smooth scaling, so pixel work is blurry. | Read and seen | Add a swatch that opens a picker, a numeric size, an outline cursor, zoom with nearest-neighbour scaling above 100%, and a pixel grid |
| UI-11 | The layer list shows names only. Visibility and opacity of other layers cannot be seen, and layers cannot be reordered or renamed. | `ImageStudioView.xaml:146` | Show an eye toggle and opacity per row. Add move up, move down, and rename |
| UI-12 | Label colours are inconsistent: "Size", "Opacity", and panel headings inherit the selected tab's teal, while "Layer opacity" is grey. | Seen in the app | Set the foreground explicitly in the heading and caption styles |
| UI-13 | The SVG source is a plain text box: no highlighting, line numbers, error position marker, or live preview. The JSON, XML, YAML, and HTML tools all use AvalonEdit. | `ImageStudioView.xaml:173` | Reuse the AvalonEdit XML editor with a debounced preview and an inline error marker |
| UI-14 | "Stroke applied." is announced after every stroke, which is noisy for screen-reader users. | `ImageStudioView.xaml.cs:298` | Announce only errors and completed commands |
| UI-15 | Only 13 of 51 controls have an automation ID, which blocks UI automation of most workflows. | XAML audit | Add stable IDs to every command and field |

## 6. Architecture and code quality against the project rules

| Rule | Assessment | Notes |
| --- | --- | --- |
| Architecture patterns | Partly met | The plugin boundary is clean. Inside the plugin there is no presentation pattern: zero data bindings, every control is named and driven from code-behind |
| .NET practices | Mostly met | Good: invariant parsing, cancellation, atomic writes, frozen freezables, bounded inputs, hardened `XmlReader`. Weak: `async void` with a narrow exception filter (IS-21), UI-thread decoding (IS-17) |
| Design patterns | Partly met | Snapshot undo is a reasonable Memento. Filters, tools, and encoders are `switch` statements where a Strategy would allow extension |
| Single responsibility | Not met | `ImageStudioView` (911 lines in two partial files) owns four workspaces, dialog handling, batch conversion, and output naming. `StudioSvg` (584 lines) reads files, validates security, parses, renders, rasterises, and parses the paint brush's colour |
| Open/closed | Not met | Adding a filter means editing the enum, the `switch`, and the combo box, kept in step only by item order |
| Dependency inversion and testability | Not met | The view constructs everything itself. `ConvertImages` and `FindAvailableOutput` are private statics in the view and cannot be tested |
| SLAP | Partly met | `OnConvertBatch` (about 60 lines) mixes input validation, dialogs, control state, progress, and task handling. `RefreshIconVariants` builds visual elements in code |
| YAGNI | Met | Nothing speculative. The feature set is, if anything, too small |
| KISS | Met | Algorithms are simple and readable. Simplicity is the cause of IS-01, IS-03, and IS-06 |
| Law of Demeter | Mostly met | Minor reach-through such as `painting!.Layers.Reverse()` and `document.Layers[^1]` |
| God class | Not met | `ImageStudioView` |
| Swiss-knife class | Not met | `StudioSvg`, and to a lesser degree `ImageStudioImaging` (decode, resize, encode, ICO writer, atomic file writer) |
| STUPID | Partly met | Tight coupling of view and logic, and untestability. Selections are passed as magic indexes: `BrushMode.SelectedIndex == 2`, `ResizeMode.SelectedIndex == 2`, `(RasterStudioFilter)FilterSelector.SelectedIndex`, `(StudioImageFormat)BatchFormat.SelectedIndex`. The write-to-temporary-then-move helper is re-implemented separately in 13 plugins |
| Lava flow | Met | No dead code found |
| Decisions documented | Partly met | `docs/architecture.md` has a short Image Studio section. It does not record the supported SVG subset, the size limits and their reasons, the undo design, or the ICO format choice |
| Readable, not jammed | Partly met | C# is well spaced, apart from one-line `case … : …; break;` rows in `ReadTransform`. The XAML is dense: 59 lines exceed 160 characters, the longest is 401, and several elements share one line |
| Naming | Mostly met | `radius` holds a diameter (`ImageStudioView.xaml.cs:217`). `filterBusy` also guards open and export. The `ResizeMode` control hides the WPF enum of the same name. `BoxBlur` is shown as "Soft blur" |
| Documentation comments | Met | Every type, method, and property carries an XML summary (159 of 159 by automated count; fields and constants were not counted) |

## 7. Testing

| Level | Current state | Gaps |
| --- | --- | --- |
| Unit | 8 methods, 11 cases, all passing. Covers one stroke with undo and redo, grayscale, one bilinear resize, the ICO header, one SVG render, four SVG rejections, DTD rejection, and atomic-write failure | Invert, Sepia, Brightness, and Blur. Layer limit and layer removal. History limits. Nearest sampling. Non-square icon frames. Encode and decode round trips per format. Load limits. SVG transforms, gradients, text, polylines, style precedence, and every size limit. Colour parsing. Nothing covers batch conversion or output naming |
| Test design | Clear names and XML summaries | `Paint_UndoesAndRedoesLayerContent` checks four behaviours in one test. `Resize_BilinearAveragesPremultipliedChannels` also asserts DPI and `Fit`. Split them so a failure names one behaviour |
| Integration | None | Batch conversion against real temporary files: naming collisions, cancellation, a mixed valid and invalid queue |
| UI automation | One FlaUI test that switches tabs and checks that the SVG box contains `<svg` | No test paints, applies a filter, undoes, builds an icon, or runs a batch. Missing automation IDs (UI-15) prevent it |

The suite passed while every defect in section 4 was present. The priority is tests that state intended behaviour: the striped-pattern downscale, the three SVG rendering cases, and stroke opacity.

## 8. Recommended improvements

### 8.1 Priority 0 — correctness

Small changes, each with a regression test. **All six are done** (section 9).

1. Area-averaged downscaling (IS-01).
2. SVG: implement the opacity, stroke, and gradient-unit attributes, and report unsupported attributes instead of ignoring them (IS-02). Honour `width` and `height`, and add an export size (IS-05).
3. A working busy lock (IS-04).
4. Dirty tracking and prompts for the painting and the SVG source, and allow saving an invalid SVG draft (IS-07).
5. Export format from the file extension, plus a JPEG quality field (IS-08).
6. Visible canvas edge (IS-09) and visible field labels (UI-01).

### 8.2 Priority 1 — make Paint usable

1. `WriteableBitmap` with dirty rectangles and cached layer composites (IS-03), then raise the size limits (IS-10).
2. Stroke-level opacity (IS-06) and a pixel-exact pencil (IS-11).
3. Zoom, pan, pixel grid, and nearest-neighbour display.
4. Colour swatch, picker, and eyedropper.
5. Rectangle-based undo with layer operations included (IS-16).
6. Themed sliders, lists, scroll bars, and progress bar (UI-02). Per-tab help (UI-08). Keyboard painting and access keys (UI-06).

### 8.3 Priority 2 — capabilities worth adding

Ranked by value in a developer toolbox. Treat these as candidates and build only what users ask for.

| Area | Addition | Why it matters to developers |
| --- | --- | --- |
| Paint | Crop, resize canvas, rotate, flip | The most common edits to a screenshot |
| Paint | Rectangle, arrow, line, and text tools, plus a blur or pixelate region | Annotating and redacting screenshots for bug reports and documentation |
| Paint | Paste from and copy to the clipboard, and drag a file onto the canvas | Screenshots arrive by clipboard |
| Paint | Selection with move, layer reorder, rename, merge, and duplicate | Baseline layer editing |
| Paint | Filters with a strength slider and live preview: contrast, saturation, Gaussian blur radius, sharpen | The five current filters have one adjustable parameter between them |
| SVG | AvalonEdit source with live preview and inline errors | Consistency with the other editors |
| SVG | `clipPath`, `use` for local fragments, `tspan`, `skewX`/`skewY`, `rgb()` colours | Opens real exported SVG files |
| SVG | Minify or tidy output | A routine step before committing icons |
| Icons | Presets (Windows app, favicon), up to 16 sizes, optional bitmap frames | Complete Windows icon sets |
| Icons | Export a PNG set with a web manifest snippet, and open an existing ICO to inspect its frames | Favicon and web-app icons are the most frequent icon task |
| Icons | Replace an individual size with hand-tuned artwork | Small sizes usually need manual attention |
| Batch | Remove single items, add folders, EXIF orientation, optional metadata removal, "don't enlarge", a naming template | Predictable bulk output |
| Batch | Show original and resulting file size per file, and read WebP through installed Windows codecs | Size reduction is the usual goal |
| All | A layered project file | Layers are currently lost on export |

Sending an image to another tool (for example to the Base64 Converter or Color Studio) needs a host-level contract. Plugins are isolated and `IDeveloperTool` exposes only a view, so that is a shell change, not an Image Studio change.

### 8.4 Priority 3 — structure

Do this before Priority 2, or the view grows past the point of safe change.

```text
ImageStudioView                 hosts four tabs and the shared status line
├── PaintWorkspaceView  + PaintWorkspaceViewModel
├── SvgWorkspaceView    + SvgWorkspaceViewModel
├── IconWorkspaceView   + IconWorkspaceViewModel
└── BatchWorkspaceView  + BatchWorkspaceViewModel

Services (no WPF controls, unit-testable)
├── RasterDocument, LayerHistory
├── IRasterFilter      one class per filter, listed in a registry
├── IPaintTool         brush, pencil, eraser
├── ImageCodec         load and encode
├── ImageResizer       area-average, bilinear, nearest
├── IconPackager
├── BatchConverter     conversion and output naming
├── SvgSanitizer, SvgRenderer, CssColor
└── IFileDialogs       so view models can be tested without real dialogs
```

- Replace the index-based selections with bound enums or strategy objects.
- Move `ReadColor` out of `StudioSvg`.
- Share one atomic-write helper across plugins.
- Record the SVG subset, the limits, and the undo design in `docs/architecture.md`.

## 9. Fixes applied after the review

Applied on 2026-12-02: the six items of section 8.1. The computational fixes were written test-first, and the screen changes were checked in the running application.

### 9.1 What changed

| Item | Change | What proves it |
| --- | --- | --- |
| IS-01 | The smooth sampler averages the whole source area that each output pixel covers on an axis that shrinks, and interpolates on an axis that grows. Nearest-pixel scaling is unchanged | The striped row from the probe: every output pixel was 255 (or 0) before, and is now 16 and 239, the true averages, within 1 |
| IS-02 | `fill-opacity`, `stroke-opacity`, `stroke-linecap`, `stroke-linejoin`, `stroke-dasharray`, `stroke-dashoffset`, `gradientUnits` and `gradientTransform` are drawn. Any other attribute or inline style property is named in the status line, in the warning colour, and counted in the preview heading | Three pixel tests (opacity, dashes, user-space gradients), a test of the reported names, and a UI test in which the status names `stroke-miterlimit` |
| IS-05 | A declared `width` and `height` set the natural size and the view box is scaled and centred in it. A missing or relative size follows the view box. **Export PNG** has a scale of 1× to 4× | `width="48" height="48" viewBox="0 0 24 24"` now reports 48 × 48 and draws in the right place |
| IS-04 | The content of the Paint tab is disabled during background work, not the tab item | A UI test applies a blur to a 2,048 × 2,048 canvas and checks that Add layer and New canvas are disabled until it ends. With the original lock put back, that test fails |
| IS-07 | The SVG source tracks unsaved changes. **Open SVG** asks before replacing them. Closing Briareus asks when a painting has not been exported or SVG source has not been saved. **Save SVG** writes the text as typed even when the preview cannot draw it, and says so | UI tests: the prompt appears on close, answering No keeps the application open with the text intact, and a draft containing `<use>` is saved byte for byte |
| IS-08 | The exported format follows the file name you type, with the dialog filter as the fallback. A **JPEG quality** field sits beside Export, and the status line names the format written | Six unit cases, and a UI test that types `painting.jpg` with the PNG filter selected and finds a file beginning `FF D8` |
| IS-09 | The transparency pattern is drawn behind the image only, inside an outline, on a neutral backdrop. The SVG preview has the same treatment | Seen in the application |
| UI-01 | Visible labels: Width, Height, JPEG quality, Color, Brightness %, PNG scale, Sizes, DPI | Seen in the application on all four tabs |

`ImageStudioTests` grew from 11 cases to 24. `ImageStudioWorkflowTests` is new, with four UI tests.

### 9.2 Where I departed from the recommendation

- **IS-02 asked for a failure; I made it a warning.** The preview still renders and names what it ignored. Rejecting a file for one unknown attribute would stop most files exported from design tools from opening at all. If you would rather it refused, that is a small change.
- **`stroke-miterlimit` is not drawn.** WPF and SVG define the limit differently and I did not verify a mapping, so it is reported by name instead of being approximated.
- **The sampler is named for what it does:** "Smooth" and "Nearest pixel" in the lists, `Smooth` in the code.
- **UI-01:** the labels are plain text beside each field. The fields already carry an accessible name, so I did not add `LabeledBy`. Units and a placeholder in the DPI box were not added.

### 9.3 Side effects to know about

- **The Paint toolbars are wider.** In a 1,500 × 950 window they are two rows. At the minimum window size (1,040 × 680) they wrap to four rows. From the widths I estimate that is one more than before; I did not capture the old layout at that size. So that the layer list is not squeezed out of view there, the Layers panel now scrolls, and at that size its two buttons stack.
- **Closing asks a question.** Briareus now prompts when Image Studio holds unexported or unsaved work. A UI test that edits and then closes has to end the process, as the tests for the other editors already do.

### 9.4 Still open

Section 10 closes IS-03, IS-06 and IS-10 and part of sections 8.2 and 8.4. What remains open is listed in section 10.4.

## 10. Paint engine and workspace rebuilt

Applied on 2026-12-02, after the round-2 review, with the scope you chose: the core paint engine, a restructured Paint workspace, and the faults the round-2 review found in my earlier changes. Engine and workspace changes were written test-first.

### 10.1 What changed

| Item | Change | What proves it |
| --- | --- | --- |
| IS-06 | Opacity applies to the whole stroke. A stroke is a round-capped line tracked in a coverage map, and each pixel is recomputed from its value before the stroke | A 50% stroke that overlaps itself reads 126–130 alpha along its length; a second stroke over it reads 189–193 |
| IS-03 | The canvas is one `WriteableBitmap`. Only the changed area is flattened and written, once per frame | Unit tests: a 10-pixel stroke reports an area no larger than 56 × 14, and a region composite equals the same part of the whole composite |
| IS-10 | Images may be 8,192 pixels on a side and 16.7 million pixels in area. Layers are limited by memory: 8, or 6 on the largest canvases | A 5,120 × 2,880 canvas is created, takes 30 strokes, and undoes all 30 |
| IS-16 (part) | Undo stores only the 256 × 256 tiles an edit touched. 50 steps within 256 MiB, up from 20 full-layer copies within 72 MiB | The undo of a small stroke on a 1,000 × 700 canvas restores an area no larger than 512 × 256 and leaves every pixel transparent |
| IS-11 (initial fix) | The pencil is aligned to pixel centres; the round-3 assessment corrects diagonal antialiasing with discrete stepping | The initial horizontal test filled pixels 10 to 14 of row 20. It did not establish crisp diagonal pixels; round-3 regressions now cover that case |
| 8.2 item 3 | Zoom from 5% to 3,200% with **−**, **+**, **Fit**, **100%**, `Ctrl`+wheel around the pointer, and `Ctrl` with `+`, `-`, `0`, `1`. Scroll bars when the canvas is larger than the window. Hard-edged pixels from 200% and a pixel grid from 800%. The pointer's pixel position is shown | Unit tests of the zoom rules, a UI test of the buttons, and a screenshot at 800% |
| 8.2 item 4 | A colour button shows the current colour and opens a palette of 18 colours and the 8 most recent. A **Color picker** tool, and `Alt`+click with any tool, copy a colour from the painting | Unit tests of picking and of the recent list; a UI test chooses a palette colour, paints with it, and undoes |
| 8.4 (part) | The Paint workspace's state and rules moved to `PaintWorkspaceViewModel`, with `IPaintWorkspaceDialogs` for questions. `BrushSettings`, `RasterStudioHistory` and the tile recorder are separate classes | 12 unit tests exercise the workspace with no window |
| New | Brush size up to 512 pixels, shown as a number, with `[` and `]` to change it. Opacity shown as a percentage | Unit test of the stepping and the limit |

### 10.2 Faults in my earlier fixes, found by the round-2 review

| Item | Fault | Fix |
| --- | --- | --- |
| NEW-01 | After "Yes" to the close prompt, a later close skipped the prompt if another tool had cancelled the first | The answer is no longer remembered. The prompt is asked whenever unsaved work exists |
| NEW-02 | Scaling a large icon master ran on the screen's thread. Measured before: 3.6 s (Debug) for seven sizes from a 4,096 × 4,096 master | Icon loading, preview and saving run in the background with the icon controls disabled, and the sampler computes rows in parallel. Measured after: 0.7 s (Debug), off the screen's thread |
| NEW-03 | An over-long `style` was ignored silently; a clamped PNG export gave no warning; unit suffixes were case-sensitive; a radial `%` radius used the width | Each is fixed with a failing test first. A reduced export is now a warning that states the limits |
| NEW-04 | An invalid JPEG quality blocked a PNG export. A rejected SVG file left the previous picture beside the new source | Quality is read only for a JPEG. The preview is cleared and the status explains why |
| NEW-06 | The visible labels were not linked to their fields and inherited the tab colour | Every label has an explicit colour and its field names it with `LabeledBy` |
| NEW-07 | The browser test leaked its window and profile on a timeout; the skip attribute caught one exception type; `ChooseFile` checked `File.Exists` for Open dialogs | Cleanup actions run after the message loop ends, however the test ended. The skip also covers a missing or mismatched native loader. The existence check applies to saves only |

### 10.3 Verification

- Unit tests: 555 pass (532 before). `ImageStudioTests` has 35 cases and `PaintWorkspaceViewModelTests` is new with 12.
- UI tests: `ImageStudioWorkflowTests` has 7 (4 before), all passing. In the one full run of the UI suite, 42 of 43 passed; the failure was the new zoom test reading the wrong accessible name, which I fixed and reran with the other Image Studio tests. I did not repeat the full UI suite after that fix.
- Seen in the application: the Paint tab at 1,400 × 900, and at 1,100 × 760 zoomed to 800% with the pixel grid and scroll bars.
- **Not measured:** the redraw time while painting on a 5K canvas. The design makes it follow the stroke, and the unit tests prove the reported areas are small, but I have no before-and-after timing.
- **Not exercised by a test:** `Ctrl`+wheel zoom, the bracket keys and `Alt`+click through real input; the colour palette's keyboard focus handling; the timeout path of the browser test's cleanup.

### 10.4 Still open

- The SVG, Icon and Batch workspaces are still in the view's code-behind (8.4). Only Paint was restructured.
- 8.2 item 6: sliders, lists and scroll bars still use the default Windows look (UI-02), which is most visible on the new canvas scroll bars. Keyboard painting is not possible (UI-06).
- IS-16: adding and removing a layer, and layer visibility and opacity, are still not undo steps.
- A whole-layer filter on a 16-megapixel canvas stores a 64 MiB undo step, so only about four of those fit in the history.
- Everything in 8.3: crop, resize, rotate, shapes, text, clipboard, selection, and layer reordering.
- UI-03 to UI-15 and the Low findings.

## Appendix A — probe results

| Probe | Result |
| --- | --- |
| Button inside a disabled, selected `TabItem` | `IsEnabled = True` |
| Rasterise a view box with empty area | Correct: empty area stays transparent |
| `width="512" height="512" viewBox="0 0 24 24"` | Natural size reported as 24 × 24 |
| Bilinear 512 → 16, two white columns per 32 | All output 255; area average is 15 |
| Bilinear 512 → 16, two black columns per 32 | All output 0; area average is 239 |
| `Fit(100, 100, 1024, 1024)` | `(1024, 1024)` |
| `ReadColor`: `grey`, `darkgrey`, `rgb(255,0,0)`, `hsl(0,100%,50%)`, `currentColor` | Rejected |
| `ReadColor`: `rebeccapurple`, `transparent`, `#abc` | Accepted |
| `transform="skewX(10)"` | "Use up to 32 SVG transforms." |
| `gradientUnits="userSpaceOnUse"` | Red channel 0, 1, 2 where 26, 128, 230 expected |
| `fill-opacity="0.5"` | Alpha 255 where about 128 expected |
| `stroke-dasharray="10 10"` | Solid line |
| Gradient outside `<defs>`; `<clipPath>` in `<defs>`; `<tspan>`; `width="100%"` | Each rejected |
| Pencil at (3.0, 3.0) | Four pixels at alpha 75 |
| Brush opacity 0.5, size 20 | Single dab 128; mid-stroke 248 |
| Refresh cost, Release | 11 ms (640 × 480), 132 ms (2048², 1 layer), 585 ms (4 layers), 1,168 ms (8 layers) |
| Refresh cost, Debug | 28 ms, 804 ms, 2,113 ms, 4,427 ms |
| Filter cost at 2048², Release | Box blur 619 ms, sepia 154 ms |
| Undo depth at 2048² | 4 steps (16 MiB per snapshot, 72 MiB cap) |
| ICO with 16, 32, 48, 256 | Read correctly by WPF and by `System.Drawing.Icon`; 4 of 4 frames PNG-compressed |
| 3 × 3 blur on a hard edge | Edge softened over two pixels only |
| Transparent pixel exported | JPEG and BMP flattened to white; PNG, TIFF, and GIF keep transparency |

## Appendix B — metrics

| File | Lines | Notes |
| --- | --- | --- |
| `ImageStudioView.xaml` | 268 | 51 interactive controls: 51 with a tooltip, 13 with an automation ID |
| `ImageStudioView.xaml.cs` | 469 | Paint workspace and shared helpers |
| `ImageStudioView.Operations.cs` | 442 | SVG, icon, and batch workspaces, including conversion logic |
| `StudioSvg.cs` | 584 | Reader, validator, renderer, rasteriser, colour parser |
| `RasterStudioDocument.cs` | 346 | Layers, brush, filters, history, compositing |
| `ImageStudioImaging.cs` | 297 | Decode, resize, encode, ICO, atomic write |
| `ImageStudioTool.cs` | 20 | Plugin entry |
| `ImageStudioTests.cs` | 153 | 8 methods, 11 cases |
