# HTML/CSS Editor

The HTML/CSS Editor is a small workbench for a web page: separate editors for HTML, CSS, JavaScript, and TypeScript, a preview that updates as you type, and a list of problems in your source.

## When to use it

- Try out markup and styles and see the result at once.
- Check a layout at tablet and phone widths.
- Test a short script against a page.
- Produce a single HTML file that contains its own styles and script.

## Quick start

1. Type or paste markup on the **HTML** tab and styles on the **CSS** tab.
2. Watch **Preview** update a moment after you stop typing.
3. Select **Export HTML** to save the page as one file.

**Restore starter** replaces the source tabs with the starter example and clears both script tabs.

## Edit the source

- Each of the four tabs is a separate document with syntax coloring and line numbers.
- **Open source** (`Ctrl+O`) loads a file into the selected tab. **Save source** (`Ctrl+S`) saves the selected tab.
- The HTML tab accepts a whole document or just a fragment.

## Problems

Problems in your source are underlined in the editor and listed under **Problems** with their line and column.

- Double-click a problem, or select it and press `Enter`, to jump to its place in the source.

## Preview

| Control | What it does |
| --- | --- |
| **Live preview** | Updates the preview automatically after you pause. Clear it to update only when you select **Run** |
| **Run** | Updates the preview now |
| **Fit pane** | Uses the full width of the preview pane |
| **Tablet · 768 px** | Shows the page at a width of 768 pixels |
| **Phone · 390 px** | Shows the page at a width of 390 pixels |

Drag the bar between the editors and the preview, or focus it and use the arrow keys, to resize the panes.

## Run a script

Scripts do not run until you ask.

1. Tick **Run scripts**.
2. Choose whether **Run** uses the **JavaScript** tab or the **TypeScript** tab.
3. Select **Run**, or press `Ctrl+Enter`.

- TypeScript is converted to JavaScript on your computer before it runs. It is not type-checked.
- Scripts run as classic browser scripts. `import` and `export` statements are not supported.
- An error raised while the script runs is reported in the status line.

## Export

**Export HTML** writes one standalone HTML file with the CSS included. If **Run scripts** is ticked, the selected script is included as well.

## Images and other resources

The preview blocks everything outside the page: web addresses, other files, and navigation to links. To show an image, embed it as a data URL. The **Base64 Converter** can produce one from an image file.

## Keyboard shortcuts

| Key | What it does |
| --- | --- |
| `Ctrl+O` | Opens a file in the selected tab |
| `Ctrl+S` | Saves the selected tab |
| `Ctrl+Enter` | Runs: updates the preview now, with the script if **Run scripts** is ticked |
| `Ctrl+Tab` | Moves the focus out of the editor |
| `Enter` on a problem | Jumps to the problem in the source |

## Limits

| Item | Limit |
| --- | --- |
| Each source tab | 250,000 characters |
| Problems listed | 100 |

## Privacy and safety

- Your source is not sent anywhere, and the preview cannot reach the internet or your files.
- A script in the preview is isolated from Briareus. It runs only when **Run scripts** is ticked and you select **Run**.
- Briareus asks before closing if a tab has unsaved changes.

## Troubleshooting

| Problem | What to do |
| --- | --- |
| The preview is blank | Install the Microsoft Edge WebView2 Runtime and restart Briareus |
| An image or a web font does not appear | External resources are blocked. Embed the image as a data URL |
| The script does nothing | Tick **Run scripts**, choose the right script tab, then select **Run** |
| "Use a self-contained browser script without import or export declarations" | Put all the code in one script, without `import` or `export` |
| The preview does not update | Tick **Live preview**, or select **Run** |
