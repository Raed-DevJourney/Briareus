# Image Studio

Image Studio has four workspaces for everyday image jobs: **Paint & Filters**, **SVG Designer**, **Icon Studio**, and **Batch Convert**. A painting or an SVG can be sent to Icon Studio to become a Windows icon.

## When to use it

- Mark up a screenshot, including 4K and 5K captures, or sketch an image and apply a filter.
- Preview an SVG file and export it as a PNG.
- Build a Windows `.ico` file that contains several sizes.
- Resize and convert many images in one step.

## Quick start: make a Windows icon from an SVG

1. Open **SVG Designer** and select **Open SVG**, or edit the sample.
2. Select **Send to Icons**.
3. On **Icon Studio**, check the sizes and the previews on light and dark backgrounds.
4. Select **Save Windows icon**.

## Paint & Filters

### Start a canvas

- Enter **Width** and **Height** in pixels and select **New canvas** for a transparent canvas.
- Or select **Open image** to start from a picture, such as a screenshot.

The checkered area with an outline is the canvas. The checkered pattern means transparent.

### Zoom and move around

The buttons under the canvas control the zoom. The canvas starts fitted to the window.

| Control | Result |
| --- | --- |
| **−** and **+** | Zoom out or in one level, from 5% to 3,200% |
| **Fit** | Shows the whole canvas and keeps it fitted when the window changes size |
| **100%** | Shows one image pixel on one screen pixel |
| `Ctrl` + mouse wheel | Zooms around the pointer |

- When the canvas is larger than the window, scroll bars appear. The mouse wheel scrolls.
- From 800%, a grid outlines every pixel, and pixels are shown with hard edges.
- The position of the pixel under the pointer is shown beside the zoom buttons.

### Paint

1. Choose a **Tool**.

| Tool | What dragging does |
| --- | --- |
| **Brush** | Paints a round stroke at the chosen **Size** |
| **Pencil** | Draws a crisp line one pixel wide |
| **Eraser** | Removes paint from the selected layer at the chosen **Size** |
| **Color picker** | A click copies the color under the pointer into **Color** |

2. Choose a **Color**: select the color button to open the palette and your recent colors, or type a HEX value such as `#60C9B6` or a color name. A HEX value with eight digits, such as `#FFEB3B80`, adds transparency.
3. Set **Size**, from 1 to 512 pixels, and **Opacity**.
4. Drag on the canvas.

- Hold `Alt` and click to pick a color without changing the tool.
- **Opacity** applies to the whole stroke. Where one stroke crosses itself, the color does not get stronger. A second stroke over the first does add to it.
- The palette's **Highlighter** color is half transparent, which suits marking text in a screenshot.
### Layers

- **Add layer** adds a transparent layer above the others. A painting can have up to 8 layers, or 6 on the largest canvases.
- Select a layer in the list to paint on it or apply a filter to it.
- **Visible** hides or shows the selected layer, and **Layer opacity** fades it.
- **Remove** deletes the selected layer after you confirm.

### Filters

Choose **Grayscale**, **Invert**, **Sepia**, **Brightness**, or **Soft blur**, then select **Apply filter**. The filter changes the selected layer only. **Brightness %** sets the amount for the Brightness filter, from −100 to 100.

While a filter or an export is running, the paint controls are unavailable until it finishes.

### Undo, export, and send

- **Undo** (`Ctrl+Z`) and **Redo** (`Ctrl+Y`) step through brush strokes and filters.
- **Export** saves the visible layers as one image. The format follows the file name you type: `.png`, `.jpg`, `.bmp`, `.tiff`, or `.gif`. **JPEG quality** is only used, and only checked, when the file is a JPEG.
- **Send to Icons** uses the visible layers as the master for an icon.

> JPEG and BMP cannot store transparency. Transparent areas are saved as white.

## SVG Designer

The left pane is the SVG source, and the right pane is the preview.

- **Update preview** draws the current source.
- **Insert shape** adds a rectangle, circle, line, Bezier path, or text element before the closing tag.
- **Open SVG** and **Save SVG** read and write the source. **Save SVG** saves the text exactly as written, even when the preview cannot draw it.
- **Export PNG** saves the drawing as a transparent PNG. **PNG scale** multiplies the SVG's own size by 1 to 4. If that would exceed the image limits, the PNG is made as large as the limits allow and the status line says so.

### What the preview draws

| Supported | Not supported |
| --- | --- |
| `rect`, `circle`, `ellipse`, `line`, `path`, `polygon`, `polyline`, `text`, and groups | `image`, `use`, `style` elements, `script`, and `foreignObject` |
| Fill and stroke colors, widths, opacity, dashes, line caps, and line joins | Clipping, masks, patterns, filters, and animation |
| Linear and radial gradients defined in the same file | Anything loaded from another file or a web address |
| `transform` with translate, scale, rotate, and matrix | Styles from a style sheet or a class |

The size comes from the SVG's `width` and `height`. If they are missing, it comes from the `viewBox`.

The preview tells you when it meets something it does not support:

- An element it cannot draw, or a reference outside the file, stops the preview. The status line names the cause. While you edit, the last good drawing stays on screen. When a file you open cannot be drawn, its source is loaded and the preview is cleared.
- An attribute it does not draw produces a warning. The status line names the attribute and the heading counts it. A `style` attribute longer than 4,096 characters is not read at all, and is reported the same way.

> After a warning, the preview and anything exported from it leave that attribute out. Check the result before you use it.

## Icon Studio

1. Select **Open master** for an image or an SVG, or arrive here with **Send to Icons**. A large square master, 256 pixels or more, gives the best result.
2. Edit **Sizes**: up to nine sizes from 1 to 256, separated by commas.
3. Choose **Smooth** for photographs and artwork, or **Nearest pixel** to keep the hard edges of pixel art.
4. Select **Refresh variants** to rebuild the previews. Each size is shown at its real size on a light and a dark background. The icon controls are unavailable for a moment while a large master is scaled.
5. Select **Save Windows icon** to write one `.ico` file that contains every size.

An image that is not square is centered on a transparent square.

## Batch Convert

1. Select **Add images**, or drag files onto **Image queue**.
2. Choose the output format: PNG, JPEG, BMP, TIFF, or GIF.
3. Choose how to resize.

| Resize mode | Result |
| --- | --- |
| **Fit within bounds** | Scales each image to fit inside **Width** × **Height**, keeping its proportions |
| **Exact size** | Stretches each image to exactly **Width** × **Height** |
| **Original size** | Keeps each image's size and changes only the format |

4. Optionally set **JPEG quality** and **DPI**. Leave **DPI** blank to keep each image's own value.
5. Select **Convert queue** and choose an output folder.

- Output files are named after the source with the size added, such as `photo_1024x768.png`.
- An existing file is never replaced. A number is added to the name instead.
- Your original files are not changed.
- **Conversion report** lists each file and explains any that failed. The rest of the queue continues.
- **Cancel** stops the run. Files already written are kept.

## Keyboard shortcuts

| Key | What it does |
| --- | --- |
| `Ctrl+Z` | Undoes the last brush stroke or filter |
| `Ctrl+Y` | Redoes it |
| `Ctrl` + `+` or `Ctrl` + `-` | Zooms in or out |
| `Ctrl+0` | Fits the canvas to the window |
| `Ctrl+1` | Shows the canvas at 100% |
| `[` or `]` | Makes the brush smaller or larger |
| `Alt` + click | Picks the color under the pointer |
| `Esc` | Closes the color palette |

Click the canvas to move keyboard focus out of a text field before using canvas shortcuts. Pencil draws crisp, whole pixels on diagonal lines as well as horizontal and vertical lines. Painting with a fully transparent color or repainting an identical opaque pixel does not create an undo step or mark the painting as changed.

These work on the **Paint & Filters** tab when the focus is not in a text box.

## Limits

| Item | Limit |
| --- | --- |
| Canvas or image side | 8,192 pixels |
| Canvas or image area | About 16.7 million pixels, for example 4,096 × 4,096. A 5K screenshot of 5,120 × 2,880 fits |
| Layers | 8, or 6 on a canvas larger than about 12.5 million pixels |
| Brush size | 1 to 512 pixels |
| Undo steps | 50, fewer when the steps together exceed 256 MiB, as whole-layer filters on a large canvas do |
| Image file to open | 64 MiB |
| SVG source | 262,144 characters and 1,500 elements. An SVG file to open may be up to 1 MiB |
| Icon sizes | Up to 9, each from 1 to 256 pixels |
| Batch queue | 128 images |

## Privacy and safety

- Images are processed on your computer.
- SVG is drawn by Briareus itself, not by a browser. Scripts never run, and nothing is fetched from the internet or from other files.
- Briareus asks before it discards a painting that has not been exported or SVG source that has not been saved, including when you close the application.

## Troubleshooting

| Problem | What to do |
| --- | --- |
| Nothing is painted | The selected layer is hidden or its opacity is zero. Tick **Visible** and raise **Layer opacity** |
| An image will not open in Paint | It is larger than the limits below 8,192 pixels per side and about 16.7 million pixels. Use **Batch Convert** to reduce it first |
| The SVG preview shows an error | The message names the element or value that is not supported. You can still save the source |
| The SVG looks different from a browser | Read the status line for attributes that were not drawn, and see the table above |
| The exported PNG is too small | Raise **PNG scale**, or set `width` and `height` on the `svg` element. A warning after the export means the image limits reduced it |
| The canvas looks blurred | Below 200% the canvas is smoothed to fit the screen. Select **100%** to see the exact pixels |
| A small icon looks soft | That is the effect of **Smooth**. Try **Nearest pixel**, or draw a simpler master for the small sizes |
| The typed file extension was ignored on export | Use one of `.png`, `.jpg`, `.jpeg`, `.bmp`, `.tif`, `.tiff`, or `.gif`. Any other extension uses the type chosen in the dialog |
