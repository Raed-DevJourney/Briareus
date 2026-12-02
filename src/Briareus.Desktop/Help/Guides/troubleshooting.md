# Troubleshooting

Start here when Briareus or one of its tools does not behave as expected. Problems that belong to one tool are covered in the **Troubleshooting** section of that tool's guide.

## A tool is missing or will not open

| What you see | What to do |
| --- | --- |
| A tool is not in **Installed tools** | Select **Plugin diagnostics** at the bottom of the list and read the reason. If the button is not there, the tool's folder is not in either `Plugins` folder. See **Installing plug-ins** |
| "No tools are available" | The `Plugins` folder beside `Briareus.Desktop.exe` is missing or empty. Restore the complete application folder |
| "Couldn't open" followed by a tool name | The tool loaded but could not start. The message gives the reason, and **Plugin diagnostics** keeps a copy |

## A preview or embedded page is blank

The Markdown Editor, the HTML/CSS Editor preview, Agent Diagnostics, and the static App preview in the MCP Inspector use the Microsoft Edge WebView2 Runtime.

1. Read the status line of the tool. It reports when the runtime is missing.
2. Install the Microsoft Edge WebView2 Runtime from Microsoft.
3. Restart Briareus.

## Agent Diagnostics will not start

Agent Diagnostics runs a local service that needs the .NET ASP.NET Core Runtime as well as the WebView2 Runtime. Install the ASP.NET Core Runtime that matches your Briareus version, then select **Start DevUI** again.

## A file will not open

| Message or symptom | What to do |
| --- | --- |
| The file is too large | Each tool states its limit in its status line and in the **Limits** section of its guide. Split the file, or use a smaller sample |
| Text shows wrong characters | Tools read text as UTF-8. Save the file as UTF-8 in the program that created it, then open it again |
| An XML or SVG file is refused because of a DOCTYPE | Document type definitions are turned off for safety. Remove the `DOCTYPE` declaration |
| The file is in use | Close it in the other program, then try again |

## A result looks wrong

- Read the status line. Tools report what they did, and warn when they left something out.
- Expand **Workflow help** in the tool, or press `F1` for its guide.
- Inferred schemas describe only the sample you gave. Review a generated schema before you rely on it.
- Decoded tokens and server responses are shown as received. Briareus does not verify signatures or certificates of content.

## Briareus asks a question when closing

Briareus asks before it discards unsaved work in the YAML Editor, XML Schema, Markdown Editor, HTML/CSS Editor, and Image Studio. Choose **No** to go back and save.

If Briareus pauses briefly while closing, it is letting a running operation finish, such as a batch conversion or an open server connection.

## Reporting a problem

When you report a problem, include:

1. The name of the tool and what you did, step by step.
2. The exact text of the status line or message. You can select and copy the text in **Plugin diagnostics**.
3. A small sample file that shows the problem, with any secrets removed.
