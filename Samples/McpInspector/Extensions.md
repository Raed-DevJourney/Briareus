# Try SDK extensions with a local MCP server

The [extensions-server.py](extensions-server.py) fixture uses Python 3 and the 2026-07-28 MCP revision. It serves synthetic data over standard I/O.

1. In **Connection**, choose **Standard I/O** and browse to the installed Python executable.
2. In the arguments field, enter a JSON array with the absolute path to the fixture. Use forward slashes or escape each Windows backslash as `\\`.
3. Choose **Modern**, connect, and open **Extensions**.

| Tab | Try |
| --- | --- |
| **Tasks** | Enter `echo` and `{"message":"Hello from Briareus"}`. Select **Start task**, then **Get status** with the populated task ID. Try **Run and wait** to use the SDK poller. |
| **Skills** | Select **List skills**, pick the listed `SKILL.md`, and select **Verify and read file**. The Inspector checks the fetched bytes against the server-provided size and SHA-256 digest. |
| **Apps** | Select **Find UI links**, pick `echo`, and select **Read UI source**. Open **Static preview** to see the fetched HTML. |

The digest check establishes consistency between the manifest and the downloaded bytes. Skill text stays in the inspector. The Apps preview runs in a private sandbox without scripts, networking, or a bridge to call MCP tools. [MCP SDK extension documentation](https://csharp.sdk.modelcontextprotocol.io/v2/)
