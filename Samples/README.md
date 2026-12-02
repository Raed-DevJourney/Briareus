# Briareus samples

Each tool has its own sample folder. [JWT Viewer](JwtViewer/README.md) includes a synthetic token you can paste into the viewer.

The [Agent Diagnostics samples](AgentDiagnostics/README.md) include a local DevUI profile, an API response, and an MCP trace.

The [API Client samples](ApiClient/README.md) demonstrate local request and response inspection.

The [Hashing & Encryption samples](Cryptography/README.md) demonstrate digests and local authenticated encryption.

The [Image Studio samples](ImageStudio/README.md) provide artwork to edit, convert, and use for icon packaging.

The [GUID Generator samples](GuidGenerator/README.md) show how to generate and export a batch in text and JSON.

The [Unit Converter samples](UnitConverter/README.md) provide reference conversions for weight, distance, temperature, volume, and data size.

The [Cron Schedule samples](CronSchedule/README.md) show how to generate and interpret Unix cron expressions, including schedules with both date and weekday rules.

The [Base64 Converter samples](Base64Converter/README.md) demonstrate text, image, and file conversion.

The [Color Studio examples](ColorStudio/README.md) include color codes to try and a CSS theme with a gradient and a text contrast pair.

The [HTML/CSS Editor samples](HtmlEditor/README.md) include a simple component and a responsive page to try at different viewport widths.

The [Network Monitor samples](NetworkMonitor/README.md) include a local device setup and example Syslog records.

The [Markdown Editor examples](MarkdownEditor/README.md) include a short editable note and a more detailed release guide with Mermaid diagrams.

The [MCP Inspector sample](McpInspector/README.md) provides a local stdio server with an echo tool, a resource, and a prompt.

The [JSON Schema examples](JsonSchema/) pair C# model files with JSON documents and [Draft 2020-12 schemas](https://json-schema.org/draft/2020-12).

The [YAML Editor samples](YamlEditor/README.md) cover a basic mapping, multiple documents and aliases, and an invalid mapping for practicing diagnostic navigation.

The [XML Schema samples](XmlSchema/README.md) demonstrate inferring an XSD and checking XML against a schema.

| Example | C# root type (short name) | What it demonstrates |
| --- | --- | --- |
| [01 Getting Started](JsonSchema/01-GettingStarted/) | `ServiceStatus` | A single model with scalar fields and explicit JSON property names. |
| [02 Nested Order](JsonSchema/02-NestedOrder/) | `PurchaseOrder` | Nested objects, an array of line items, a nullable field, and reusable schema definitions. |
| [03 Deployment Manifest](JsonSchema/03-DeploymentManifest/) | `DeploymentManifest` | Related C# files, validation attributes, a date-time field, and a dictionary of deployment services. |
| [04 Recursive Catalog](JsonSchema/04-RecursiveCatalog/) | `AssetCatalog` | A tree of children, a string dictionary, and a local schema reference that points back to the node definition. |

## Use an example in Briareus

1. In **JSON to Schema**, open the example’s `.json` document. Compare Briareus’s inferred shape with the matching `.schema.json` contract.
2. In **C# to Schema**, select all the `.cs` files for one example together. Choose the root type from the table to see the schema and example JSON generated from the C# model.
3. In **JSON Schema to C#**, open the matching `.schema.json` file. Review the generated classes and save them as a `.cs` file.

The sample models use `System.Text.Json` attributes to keep their JSON field names stable. JSON inference describes the values present in each example. The authored schemas also show what a date-time string, a dictionary with new keys, or a deeper tree may contain. [System.Text.Json property naming](https://learn.microsoft.com/en-us/dotnet/standard/serialization/system-text-json/customize-properties) · [Structuring JSON Schema](https://json-schema.org/understanding-json-schema/structuring)
