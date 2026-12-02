# YAML Editor

The YAML Editor is a text editor made for YAML. It indents with spaces, shows line numbers, and checks the document for syntax and structure errors as you type.

## When to use it

- Edit a configuration file, a pipeline definition, or a manifest.
- Find out why a YAML file is rejected by the program that reads it.
- Catch a duplicated key or a broken reference before you deploy.

## Quick start

1. Type or paste into **YAML source**, or select **Open**.
2. Watch the status line. It reports how many errors the document has.
3. Select **Validate**, or press `F7`, to see every problem on the **Validation** tab.
4. Select **Save** (`Ctrl+S`).

## Edit

- `Tab` inserts two spaces. YAML does not allow tab characters for indentation.
- The line and column of the caret are shown below the editor.
- `Ctrl+F` finds text.
- Your layout, comments, and blank lines are kept exactly as you write them. The editor never reformats the document.

> If you paste text that is indented with tab characters, the tabs are kept and reported as an error. Replace them with spaces.

## Validate

Validation runs by itself as you edit.

1. Select **Validate** or press `F7` to open the **Validation** tab.
2. Read **Validation results**. Each problem gives its line, column, and a description.
3. Select a problem and press `Enter`, double-click it, or select **Go to source**, to move to it in the editor.

### What is checked

| Checked | Example |
| --- | --- |
| YAML syntax | A missing colon, bad indentation, or an unclosed quote |
| Duplicate keys | The same key written twice in one mapping |
| Aliases | An alias, such as `*defaults`, that refers to an anchor that does not exist |

### What is not checked

The editor does not know the rules of the program that will read your file. A document can be valid YAML and still be wrong for Kubernetes, a pipeline, or an application. Use that program's own validator for those rules.

## Files

| Command | Key | What it does |
| --- | --- | --- |
| **New** | `Ctrl+N` | Starts an empty document |
| **Open** | `Ctrl+O` | Opens a `.yaml` or `.yml` file |
| **Save** | `Ctrl+S` | Saves the document |
| **Save As** | `Ctrl+Shift+S` | Saves it under another name |

Files are read and written as UTF-8. You can save a document that still has errors.

## Keyboard shortcuts

| Key | What it does |
| --- | --- |
| `F7` | Validates and opens the **Validation** tab |
| `Enter` on a problem | Goes to the problem in the editor |
| `Tab` | Inserts two spaces |
| `Ctrl+Tab` | Moves the focus out of the editor |
| `Ctrl+F` | Finds text |
| `Ctrl+N`, `Ctrl+O`, `Ctrl+S`, `Ctrl+Shift+S` | New, Open, Save, and Save As |

## Limits

| Item | Limit |
| --- | --- |
| Document | 2 MiB |
| Nesting depth | 128 levels |
| Problems listed | 100 |

## Privacy and safety

- The document is checked on your computer and is never sent anywhere.
- Briareus asks before closing if the document has unsaved changes.

## Troubleshooting

| Problem | What to do |
| --- | --- |
| An indentation error on a line that looks right | The line may contain a tab character. Delete the indentation and press `Tab` or the space bar to retype it |
| A key is reported as a duplicate | Remove or rename one of the two keys. Programs that read YAML either reject such a file or keep only one of the values |
| An alias is reported as missing | Define the anchor, such as `&defaults`, before the line that uses `*defaults` |
| The file is valid here and rejected elsewhere | The other program has its own rules beyond YAML syntax. Use its validator |
| `Tab` moves the focus instead of indenting | The focus is not in the editor. Click in **YAML source** first |
