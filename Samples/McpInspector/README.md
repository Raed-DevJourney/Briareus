# Try MCP Inspector with a local server

This example uses a Python 3 stdio server that echoes supplied text and serves a built-in resource and prompt. It uses the legacy `2025-11-25` MCP revision and runs without network access or additional packages.

1. Open **MCP Inspector** and select **Standard I/O**. Enter the absolute path to your installed `python.exe` as the executable.
2. In **Arguments**, enter a JSON array with the absolute path to `echo-server.py`. Use forward slashes in the path, or escape Windows backslashes as `\\`.
3. Choose **Legacy** and select **Connect**. The server is shown as **Briareus Echo Sample**.
4. List **Tools**, select **echo**, and use the arguments below. Run the tool and check its response.
5. List **Resources** to read `sample://briareus/guide`. List **Prompts** and retrieve **greet** with a JSON object containing a `name` string.
6. Open **Traffic** to see the requests, responses, durations, and sample startup message. Select **Disconnect** when finished.

```json
{"message": "Hello from Briareus"}
```

Use **Automatic** or **Modern** with a server that speaks the July 2026 revision. In **Explore**, start a watch to see supported change notifications in **Traffic**. In **Extensions**, Briareus shows which extension workflows the connected server advertises. Tasks accepts an explicit tool call and task ID. Skills displays manifests and files for inspection. Apps displays source and a static preview. [Try the modern extension sample](Extensions.md)

For protected HTTP servers, choose browser OAuth in the connection settings. Enter the trusted issuer when it uses a different origin from the resource. Set the registered client details and loopback port when your authorization server requires them. [MCP authorization](https://modelcontextprotocol.io/specification/2026-07-28/basic/authorization)
