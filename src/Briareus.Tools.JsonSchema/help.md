# JSON Schema

JSON Schema works in three directions, each on its own tab: it infers a schema from a JSON document, it produces a schema and sample JSON from C# types, and it generates C# classes from a schema.

## When to use it

- Document the shape of an API response or a configuration file.
- Create C# model classes for JSON you receive.
- Produce a schema and example JSON for C# types you already have.

## Quick start

1. Open **JSON to Schema**.
2. Paste JSON into **JSON input**, or select **Open JSON**.
3. Read the schema in **Generated schema**.
4. Select **Save schema**, or select **Generate C#** to turn it into classes.

## JSON to Schema

- The input is checked as you type. When it is valid, the schema on the right updates.
- **Auto-format** tidies valid JSON with two-space indentation after you paste, type, or open a file. Clear it to keep your own layout.
- **Format JSON** (`Ctrl+Shift+F`) formats on demand. `Ctrl+Z` undoes the formatting.
- When the JSON has a syntax error, the status line gives its line and column. Select **Go to error** or press `F8` to move there.
- **Save JSON** and **Save schema** write two separate files.
- **Generate C#** opens the current schema on the **JSON Schema to C#** tab.

> An inferred schema describes only the sample you gave. It cannot know which properties are optional or which other values are allowed. Review it before you use it as a contract.

## C# to Schema

1. Write or paste C# into **C# source**, or select **Add C# files** to open existing files. You can repeat this to add files from other folders.
2. Choose the **Root type**: the class, record, struct, or enum that represents the whole JSON value.
3. Read the schema, and the **Sample JSON** generated beside it.

- The workspace starts with one file. **New C# file** adds another, and the **File** list switches between them without losing edits.
- Types may refer to each other across the files in the workspace.
- **Sample JSON** is editable. Change it to make a realistic example, then select **Save JSON**.
- The status line shows the current C# error or sample JSON error. **Next error** or `F8` moves to the next C# error, and `Shift+F8` to the previous one.
- **Save source** writes the current file. Edits stay in the workspace until you save them.
- **Clear files** empties the workspace and its results.

Your C# is read, not run. Briareus does not compile or execute it.

## JSON Schema to C#

1. Type or paste a schema into **JSON Schema input**, or select **Open JSON Schema**.
2. Read the classes in **Generated C#**.
3. Select **Save C#**.

- A schema may refer to definitions inside the same document. References to other files or web addresses are not followed.
- The generated classes are for `System.Text.Json`. Where a part of the schema has no single C# type, the class uses `JsonElement`.
- If you arrived with **Generate C#**, press `Ctrl+Z` in the input to get back the schema that was there before.

> Generated classes describe the shape of the JSON. They do not enforce rules such as minimum values or patterns. Validate against the schema separately if you need those.

## Keyboard shortcuts

| Key | What it does |
| --- | --- |
| `Ctrl+Shift+F` | Formats the JSON input |
| `F8` | Goes to the JSON error, or to the next C# error |
| `Shift+F8` | Goes to the previous C# error |
| `Ctrl+F` | Finds text in the current C# file. `Enter` finds the next match, `Shift+Enter` the previous, and `Esc` closes the search |
| `Ctrl+Z` | Undoes, including automatic formatting and a schema brought in from another tab |
| `Ctrl+Tab` | Moves the focus out of an editor. `Ctrl+Shift+Tab` moves backward |

## Limits

| Item | Limit |
| --- | --- |
| Each document or file | 4 MiB |
| C# files in the workspace | 64 |

## Privacy and safety

- Everything is processed on your computer.
- C# source is analyzed as text. It is never compiled into a program or run.
- Schema references are resolved only inside the document you supply.

## Troubleshooting

| Problem | What to do |
| --- | --- |
| The schema does not update | The JSON has a syntax error. Press `F8` to go to it |
| No root type is offered | The C# has an error, or contains no class, record, struct, or enum. Read the status line |
| A type is reported as missing | Add the file that defines it with **Add C# files** |
| A schema is refused | It refers to another file or web address, or combines a reference with other keywords. Put the complete shape in the definition it refers to |
| A property became `JsonElement` | The schema allows more than one kind of value there, so no single C# type fits |
| Formatting keeps changing my layout | Clear **Auto-format** |
