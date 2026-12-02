# Installing plug-ins

Every tool in Briareus is a plug-in: a folder that holds the tool's program files. This page explains how to add, update, and remove a tool, and how to find out why a tool did not load.

> A plug-in runs with the same permissions as Briareus. Install plug-ins only from publishers you trust.

## Where tools are installed

| Folder | Who sees the tools in it |
| --- | --- |
| `Plugins`, beside `Briareus.Desktop.exe` | Everyone who runs this copy of Briareus. The included tools are here |
| `%LOCALAPPDATA%\Briareus\Plugins` | Only your Windows account |

Each tool has its own folder inside one of these.

## Add a tool

1. Close Briareus.
2. Copy the tool's folder into one of the two `Plugins` folders. Copy the whole folder, including its `tool.json` file.
3. Start Briareus. The tool appears in **Installed tools** in alphabetical order, and its guide appears under **Tools** in this window.

## Update or remove a tool

1. Close Briareus.
2. To update, replace the files in the tool's folder with the new version. To remove, delete the folder.
3. Start Briareus.

## What a tool folder contains

| File | Purpose |
| --- | --- |
| `tool.json` | Names the tool's identifier, its program file, and its entry point. Required |
| The tool's `.dll` and `.deps.json` | The program itself and the list of what it needs |
| Other `.dll` files | Libraries the tool depends on |
| `help.md` | The tool's guide, shown in this window. Optional |

## Give your own tool a guide

Add a UTF-8 text file named `help.md` to the tool's folder. It may be up to 512 KB. Briareus shows it as the tool's topic and uses the tool's own name as the title.

A guide may use this formatting:

| Write | To get |
| --- | --- |
| `## Section` and `### Subsection` | Headings. Sections appear in **Jump to section** |
| A line starting with `- ` | A bullet |
| A line starting with `1. ` | A numbered step |
| A line starting with `> ` | A highlighted note |
| Rows of cells between `\|` characters, with a `---` row under the first | A table |
| Two asterisks around words | Strong text, for the names of controls |
| Backquotes around words | Exact text, for keys, values, and file names |

A tool without `help.md` still gets a topic, which shows its description and points to its **Workflow help**.

## Rules Briareus enforces

- The folder must be on a local drive. Network drives and network shares are refused.
- The folder and its files must be real files. Shortcuts, junctions, and symbolic links are refused.
- The program file named in `tool.json` must be inside the tool's own folder.
- Each tool identifier may be used once. If two folders declare the same identifier, the copy beside the application wins and the other is reported.

## When a tool does not appear

1. Look for **Plugin diagnostics** at the bottom of **Installed tools**. It appears only when something failed to load.
2. Select it to read which folder failed and why. You can select and copy the text.
3. Correct the folder, then restart Briareus.

A tool that loads but cannot open its workspace shows a message in the workspace area and is added to **Plugin diagnostics**. The other tools keep working.
