# Markdown Editor

The Markdown Editor lets you write formatted documents without typing Markdown, edit the Markdown itself when you want to, and preview the finished page, including Mermaid diagrams.

## When to use it

- Write a README, notes, or documentation with a toolbar, as in a word processor.
- Fix or fine-tune the Markdown of an existing document.
- Preview a document with tables, images, and diagrams before you publish it.

## Quick start

1. Type in **Write** mode and use the toolbar to format.
2. Switch to **Preview** to read the result.
3. Select **Save** (`Ctrl+S`) to write a `.md` file.

## Three ways to see a document

| Mode | Use it to |
| --- | --- |
| **Write** | Format text with the toolbar. Briareus writes the Markdown for you |
| **Source** | Edit the Markdown directly, for anything the toolbar does not offer |
| **Preview** | Read the rendered document, with Mermaid diagrams drawn |

All three show the same document. A change in one appears in the others.

## Format text

The **Write** toolbar offers:

- **Bold**, **Italic**, and **Inline code**.
- **Insert or edit link**.
- **Bulleted list** and **Numbered list**.
- **Block quote**, **Code block**, and **Horizontal rule**.
- Font family, size, and color, for the selection or for the text you type next.
- **Undo** and **Redo**.

## Tables

1. Select **Table** to insert a table, or place the caret in a table and select **Table** to change it.
2. Set the number of rows and columns, the overall width, and the border thickness.
3. Drag the boundary between two columns to resize them.

To make a table smaller, first clear the cells that would be removed. Briareus does not delete cells that contain text.

## Images

1. Select **Image** and choose a PNG, JPEG, GIF, or WebP file.
2. Enter alternative text that describes the image for people who cannot see it.

The image is stored inside the Markdown file, so the document stays in one piece when you move it.

## Margins

Drag a marker on the ruler to change a margin. From the keyboard, move the focus to a marker and use the arrow keys.

## Diagrams

In **Source** mode, write a diagram in a fenced code block whose language is `mermaid`. Switch to **Preview** to see it drawn.

## Files

| Command | Key | What it does |
| --- | --- | --- |
| **New** | `Ctrl+N` | Starts an empty document |
| **Open** | `Ctrl+O` | Opens a `.md` or `.markdown` file |
| **Save** | `Ctrl+S` | Saves the document |
| **Save As** | `Ctrl+Shift+S` | Saves it under another name |

Files are read and written as UTF-8.

> Margins, table sizes, and font styles are saved as extra information inside the file. Other Markdown viewers ignore it, so the text and structure appear everywhere, and those refinements appear only in Briareus.

## Keyboard shortcuts

| Key | What it does |
| --- | --- |
| `Ctrl+B` | Bold |
| `Ctrl+I` | Italic |
| `Ctrl+K` | Inserts or edits a link |
| `Ctrl+Z` and `Ctrl+Y` | Undo and redo |
| `Ctrl+N`, `Ctrl+O`, `Ctrl+S`, `Ctrl+Shift+S` | New, Open, Save, and Save As |

## Limits

| Item | Limit |
| --- | --- |
| Document | 2,000,000 characters |
| Embedded image | 900 KiB, and 8,192 pixels on a side |

## Privacy and safety

- Documents are rendered on your computer.
- The preview does not load images or pages from the internet. An image that points to a web address is shown as its description.
- HTML written inside the Markdown is not run.
- Briareus asks before closing if the document has unsaved changes.

## Troubleshooting

| Problem | What to do |
| --- | --- |
| The editor stays on "Starting the Markdown editor" | Install the Microsoft Edge WebView2 Runtime and restart Briareus |
| An image is refused | It is larger than 900 KiB or is not PNG, JPEG, GIF, or WebP. Reduce it with **Image Studio** |
| A web image shows only its description | External images are not loaded. Embed the image with **Image** instead |
| A table will not shrink | Clear the cells in the rows or columns that would be removed |
| A diagram shows as code | Check that the block's language is exactly `mermaid` and that the diagram text is valid |
| Font or margin changes are missing in another viewer | Those are Briareus refinements that other viewers ignore |
