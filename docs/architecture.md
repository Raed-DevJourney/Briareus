# Architecture and design decisions

## Microkernel

```text
Briareus.Desktop ──► Briareus.PluginHost ──► Briareus.Contracts
                                                   ▲
                                                   │
                        Briareus.Tools.JsonSchema ─┘
                                  │
                                  ▼
                        Briareus.JsonSchema.Core
```

| Project | Responsibility |
| --- | --- |
| `Briareus.Desktop` | Owns the WPF shell, navigation, diagnostics, and shared theme. |
| `Briareus.PluginHost` | Finds local packages, validates manifests, and loads the tool and its private dependencies. |
| `Briareus.Contracts` | Defines `IDeveloperTool`, the shared interface for registering a tool and supplying its WPF view. |
| `Briareus.Tools.JsonSchema` | Owns editors, state, file dialogs, contextual help, and accessibility for the JSON workflows. |
| `Briareus.JsonSchema.Core` | Implements file-independent JSON inference, static C# inspection, and C# generation. |

Each tool has a separate assembly load context. The host shares its contract assembly with each tool to preserve type identity. The Desktop project builds and packages the bundled tool through a build-only project reference. The running host finds it through the same manifest mechanism as other tools. [.NET plugin architecture](https://learn.microsoft.com/en-us/dotnet/core/tutorials/creating-app-with-plugin-support)

## Startup and Windows identity

The WPF startup window renders before the shell discovers plugins and closes when the shell is shown. It displays the mythological artwork alongside native text. Windows High Contrast hides the illustration and uses the system palette for the text. The shell header and startup window share the scalable WPF brand mark. A multi-resolution `.ico` of the same mark is embedded in the executable and applied to the shell window. [WPF application management](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/app-development/application-management-overview) · [Windows icon construction](https://learn.microsoft.com/en-us/windows/apps/design/iconography/app-icon-construction)

<details>
<summary>Splash artwork prompt used with built-in ImageGen</summary>

Use case: stylized-concept. Asset: premium landscape startup splash artwork for Briareus, a Windows developer toolbox. Create a dignified cinematic fine-art illustration of Briareus, the Hundred-Handed One from Greek mythology, from the waist up. He is an ancient obsidian-and-bronze sculpture brought to life. In silhouette many real sculptural arms and clearly readable open hands fan out in layers behind his shoulders in a symmetrical sunburst of branching forms, with fainter concentric lines carrying the motif outward. Include one frontal face and balanced limbs, several distinct foreground hands and numerous shadowed arm layers evoking a hundred hands. Calm inventor and maker energy, no violence, no weapons. Palette: ink black, deep slate navy, patinated bronze, restrained luminous sea-glass mint/teal rim lighting. High contrast with finely textured surfaces and lots of dark negative space. Position the entire Titan and radiating hands on the RIGHT 60 percent of a wide landscape 16:10 composition, hero center at about 73 percent horizontal and 47 percent vertical, filling the right side. Keep the LEFT 40 percent a nearly black matte navy gradient with no objects and no bright details, for real WPF typography later. The transition should feel natural. Frame-filling continuous artwork, art only. No text, no letters, no graphics, no UI controls, no logos, no watermark, no borders. Sophisticated balanced high-end desktop product artwork, sculptural depth, cinematic light, controlled fine detail.

</details>

## Install or update a tool

1. Build a Windows class library against `Briareus.Contracts`. Implement `IDeveloperTool` in a public nongeneric class with a public parameterless constructor. Keep `Id` stable across releases and use `EnableDynamicLoading` for the tool project. Set `Private="false"` and `ExcludeAssets="runtime"` on the contract reference so its assembly stays with the host.
2. Put the DLL, its `.deps.json`, and its private runtime dependencies in a dedicated folder. Add a `tool.json` with the stable ID, the relative DLL filename, and the fully qualified entry type.
3. Close Briareus and put the folder directly under `Plugins` beside the executable or `%LOCALAPPDATA%\Briareus\Plugins`. Restart Briareus. If two packages declare the same ID, the application directory takes precedence over the per-user directory and Briareus reports the duplicate.
4. To update a tool, close Briareus and replace its DLL. If its dependencies or manifest changed, replace those files as well. Restart to activate the new version. The host executable can stay in place when the contract remains compatible.

```json
{
  "id": "example-tool",
  "assembly": "Example.Tool.dll",
  "entryType": "Example.Tool.ExampleDeveloperTool"
}
```

Use the dynamic `Briareus.*` resources in `WorkspaceTheme.xaml` for editor surfaces, text, buttons, tabs, borders, and focus states. Include visible workflow help, button and editor tooltips, accessible control names, and durable automation IDs. Avalon's WPF editor supports syntax highlighting for JSON, C#, XML, HTML, and other languages. WPF provides the complete interaction for this release. A future tool can use Blazor Hybrid when it needs a web UI component. [AvalonEdit](https://github.com/icsharpcode/AvalonEdit) · [Windows UI Automation](https://learn.microsoft.com/en-us/windows/win32/winauto/uiauto-uiautomationoverview)

## Trust and file handling

Installing a local plugin grants it the app's Windows process permissions. Install DLLs from sources you trust. Package validation checks paths and entry points, and the load context isolates dependency resolution. Process isolation would be required to run untrusted plugin binaries safely. [Microsoft .NET plugin guidance](https://learn.microsoft.com/en-us/dotnet/core/tutorials/creating-app-with-plugin-support)

JSON and JSON Schema are parsed as data. C# source is parsed and inspected with Roslyn. The app does not run the submitted source, resolve a supplied project, or load custom runtime code from it. Schema references are resolved within the input document, and the tool does not fetch external schemas. [JSON Schema draft 2020-12](https://json-schema.org/draft/2020-12)

## Conversion semantics

- JSON inference combines all observed array items. It marks a property as required when it occurs in every sampled object of the same shape. Empty arrays provide no evidence for an item type.
- C# inspection uses .NET framework metadata and the selected source files. It accounts for nullability, local DTOs, partial declarations, common `System.Text.Json` attributes such as `JsonPropertyName`, `JsonIgnore`, `JsonInclude`, and `JsonRequired`, and common data annotations such as `Range` and `StringLength`. Add the source for referenced types. Project settings, third-party dependencies, and behavior implemented by custom converters are outside this workflow. The editable sample is a starting point when building real test data.
- Code generation supports object models, arrays, local references, nullable types, and string enums. Shapes with no single CLR representation can use `JsonElement`. The generated models preserve JSON property names for `System.Text.Json`. Validate the original schema separately when the application needs to enforce schema constraints.

## Development workflow

Use `main` as the trunk and keep topic branches short-lived. Deliver one story at a time. Review code and run the relevant unit, integration, and desktop automation tests before merging. Use an interactive Windows session to check keyboard navigation, file dialogs, visual layout, and how failure messages appear. Record changes to the tool contract and architecture here as they are made.
