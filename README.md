# Briareus

Briareus brings everyday developer tools into one Windows desktop workspace. Choose **JSON Schema** or **JWT Viewer** in the sidebar.

## JSON Schema

| Workflow | What you can do |
| --- | --- |
| JSON → Schema | Open a JSON file or type or paste JSON. The input editor formats valid JSON, locates syntax errors, and updates the read-only schema. Save the JSON and its schema separately. |
| C# → Schema | Write, paste, or open C# in the source editor. Choose a root type, save the read-only schema, and edit or save the generated sample JSON. |
| JSON Schema → C# | Type, paste, or open a JSON Schema. Inspect the read-only C# preview and save it as a `.cs` file. |

Each workflow includes contextual help. Sample inference describes the shape present in the input. Review the generated schema before treating it as an API contract.

The JSON input uses two-space indentation. Turn off **Auto-format** to keep your own layout, or press **Ctrl+Shift+F** to format on demand. If a document has a syntax problem, the editor marks the first error and shows its line and column. Press **F8** or select **Go to error** to jump there.

Select **Generate C#** beside a generated schema to open it directly in **JSON Schema to C#**. Press **Ctrl+Z** in the schema input to restore the previous draft after a transfer.

The C# workspace starts with `Model.cs`. Use **New C# file** to create another draft or **Add C# files** to open existing sources. Switch between files without losing their edits. Use **Ctrl+F** to find text and **F8** or **Shift+F8** to navigate inline errors. The status below the editors reports the current C# error or sample JSON error. **Tab** indents, and **Ctrl+Tab** moves focus out of the editor. Use **Save source** to write a draft to disk.

The [sample catalog](Samples/README.md) provides matching C#, JSON, and JSON Schema files for trying each workflow.

## JWT Viewer

Paste a compact JWT to inspect its protected header and readable claims locally. The viewer labels the signature as unverified and identifies payloads encrypted as JWE. Try the [synthetic token](Samples/JwtViewer/README.md) to see the layout. [JWT specification](https://www.rfc-editor.org/rfc/rfc7519.html) · [JWT security practices](https://www.rfc-editor.org/rfc/rfc8725.html)

## Run on Windows

Install the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0), then run these commands from the repository root.

```powershell
dotnet build Briareus.slnx
dotnet run --project .\src\Briareus.Desktop --no-build
```

For a distributable folder, publish for Windows and give users the complete output directory. A framework-dependent build requires the .NET 11 Desktop Runtime on the destination machine.

```powershell
dotnet publish .\src\Briareus.Desktop -c Release -r win-x64 --self-contained false -o .\artifacts\Briareus
```

## Verify changes

```powershell
dotnet test .\tests\Briareus.Tests
$env:BRIAREUS_DESKTOP_EXE = (Resolve-Path .\src\Briareus.Desktop\bin\Debug\net11.0-windows\Briareus.Desktop.exe).Path
dotnet test .\tests\Briareus.UiTests
```

The first suite checks schema validity, compiles and round-trips a generated C# model, exercises local file imports and exports, and loads an independently built plugin. The second opens the real app through FlaUI and uses the Windows file dialogs. Run it in an unlocked Windows desktop session after building the app.

See [Architecture and plugin packaging](docs/architecture.md) for project responsibilities, the trust model, and instructions for adding or updating a tool.
