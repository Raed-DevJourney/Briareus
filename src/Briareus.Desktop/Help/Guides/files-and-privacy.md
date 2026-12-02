# Files and privacy

Briareus works on your computer. This page says which tools contact a network, what Briareus stores, and how it treats the files and secrets you give it.

## What stays on your computer

These tools never contact a network: Base64 Converter, Color Studio, Cron Schedule, GUID Generator, Hashing & Encryption, HTML/CSS Editor, Image Studio, JSON Schema, JWT Viewer, Markdown Editor, Unit Converter, XML Schema, and YAML Editor.

- Conversion, validation, hashing, encryption, and rendering all run locally.
- The previews in the HTML/CSS Editor and Markdown Editor do not load pages, images, or other resources from the internet.
- XML and SVG are read with document type definitions and external references turned off.

## Tools that contact a network

| Tool | When it connects | Where it connects |
| --- | --- | --- |
| API Client | Only when you select **Send** | The address you entered |
| MCP Inspector | When you select **Connect**, and for each request you run | The server you configured, and its sign-in provider when you use browser sign-in |
| Agent Diagnostics | When you start a session with a provider other than **Local demo** | The model or agent endpoint you entered |
| Network Monitor | While monitoring is running | The devices you registered, by ping and an optional TCP port |

Opening a draft, a profile, a trace, or an imported collection never sends anything.

## Secrets

- The API Client keeps tokens, passwords, and session variables in memory only. A saved draft contains the variable names, not their values.
- Agent Diagnostics saves endpoints and settings in a profile, and leaves the API key out.
- The MCP Inspector redacts credential fields when it exports a trace.
- Hashing & Encryption clears the key field after each operation.
- The JWT Viewer clears the token when you select **Clear** or leave the tool.

> Treat a decoded token, a server response, and any file from someone else as untrusted. Briareus displays them as text and does not run them.

## What Briareus stores

Briareus keeps its own data under `%LOCALAPPDATA%\Briareus`.

| Folder | Contents |
| --- | --- |
| `Plugins` | Tools you installed for your Windows account |
| `NetworkMonitor` | The devices, settings, alerts, and history of the Network Monitor |
| `WebView2` | Browser profile data for the embedded previews |

Everything else is saved only where you choose, through a tool's **Save** or **Export** command.

## Opening and saving files

- Tools read text files as UTF-8.
- Each tool accepts files up to a stated size and explains in its status line when a file is too large. The **Limits** section of each tool guide lists the sizes.
- Batch conversion in Image Studio never replaces an existing file. It adds a number to the name instead.

## Plug-ins

A plug-in is program code and runs with the same permissions as Briareus. Install plug-ins only from publishers you trust. See **Installing plug-ins**.
