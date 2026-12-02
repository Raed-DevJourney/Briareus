# MCP Inspector

The MCP Inspector connects to a Model Context Protocol server so you can see what it offers, call its tools, read its resources, and examine every message that passes between the two sides.

## When to use it

- Test an MCP server you are building, before you connect it to an assistant.
- Check which tools, resources, and prompts a server advertises, and with what schemas.
- Reproduce a single call with exact arguments.
- Diagnose a failure by reading the protocol traffic.

## Quick start

1. On the **Connection** tab, choose a **Transport** and enter the server's executable path or address.
2. Select **Connect**. **Server information** fills in with the protocol version, capabilities, and instructions.
3. Open **Explore**, choose **Tools**, and select **List**.
4. Select a tool, enter its arguments as a JSON object, and select **Execute**.
5. Open **Traffic** to see the request and the response.

## Connect

### Choose a transport

| Transport | Use it for | What to enter |
| --- | --- | --- |
| **Standard I/O** | A server that runs as a program on your computer | **Executable path**, and its arguments as a JSON array of strings, such as `["--port", "8080"]` |
| **Streamable HTTP** | A current remote server | The server's address |
| **Legacy HTTP + SSE** | An older remote server | The server's address |

### Connection and client options

- **Protocol behavior**: **Automatic** detects what the server speaks. Choose **Legacy** or **Modern** to force one.
- **Request timeout (seconds)**: from 1 to 300.
- **Working directory** and **Environment overrides (JSON object)** apply to a local program.
- **HTTP headers (JSON object)** adds headers, such as an API key, to a remote connection.
- **Simulate roots** and **Mock sampling response** let the Inspector answer when the server asks the client for roots or for a model reply.
- **Server input requests** decides what happens when the server asks the user a question: **Off**, **Automatically decline**, or **Review form requests**, which shows you the form.

### Sign in with OAuth

1. Tick **Browser OAuth**.
2. Fill in the optional fields only if your provider needs them: a trusted issuer, a client ID and secret, a client ID metadata document URL, and fallback scopes.
3. Select **Connect** and finish signing in in your browser.

If your provider requires a fixed redirect address, set **Loopback redirect port** and register `http://127.0.0.1:PORT/briareus/mcp/oauth`, with your port number in place of `PORT`.

**Disconnect** closes the connection. **Cancel operation** stops a connection attempt or a request that is still waiting.

## Explore the server

On the **Explore** tab:

1. Choose **Tools**, **Resources**, **Resource templates**, or **Prompts**.
2. Select **List**. All pages of the list are fetched.
3. Select an item to read its **Definition**, including its schemas and annotations.
4. Enter **Arguments (JSON object)** and select **Execute** to call the tool, read the resource, or fetch the prompt.

- **Validate input** checks tool arguments against the tool's schema before sending.
- **Subscribe** and **Unsubscribe** follow changes to the selected resource.
- **Watch list changes** follows changes to the lists themselves on a current server. **Stop watching** ends it.
- **Result** shows a summary of the returned content and the complete JSON.

## Send a request by hand

On the **Request** tab, enter a **Method**, such as `ping`, and its **Parameters (JSON object)**, then select **Send request**.

- **Prepare completion** fills in a completion request for the prompt or template selected on **Explore**.
- **Prepare log level** fills in a request to change the server's log level.
- **Send as notification** sends the method without an ID, so no response is expected.

## Extensions: Tasks, Skills, and Apps

The **Extensions** tab covers optional capabilities. Connect first.

| Area | What you can do |
| --- | --- |
| **Tasks** | Start a tool call as a task, get its status by task ID, send input it asks for, and cancel it. **Run and wait** calls the tool and waits for the result |
| **Skills** | List the skills a server advertises, fetch a skill's manifest, and **Verify and read file** to fetch one of its files and check its size and digest |
| **Apps** | **Find UI links** to list the UI resources that tools refer to, **Read UI source** to see the HTML, and **Static preview** to see it drawn |

> **Static preview** shows the page with scripts and all network access turned off. It shows the layout, not the working app.

## Read the traffic

The **Traffic** tab lists every message and every line of server log output.

- Type in the search box to match a method, an ID, a direction, a diagnostic, or text inside a message.
- Filter by type: **Requests**, **Responses**, **Notifications**, **Logs**, or **Problems**.
- Select a message to read it in full under **Message**.
- **Load into composer** copies a sent request to the **Request** tab so you can change it and send it again.
- **Export trace** saves the traffic to a JSON file with credential fields removed. **Open trace** loads a saved trace for review without connecting to anything.
- **Clear traffic** empties the list.

## Limits

| Item | Limit |
| --- | --- |
| Request timeout | 1 to 300 seconds |
| Arguments or parameters | 256 KiB |
| Items listed for one capability | 2,048 |
| Trace file to open | 40 MiB |

## Privacy and safety

- The Inspector contacts only the server you configure, and its sign-in provider when you use **Browser OAuth**.
- A local server is a program on your computer and runs with your permissions. Start only programs you trust.
- A tool call can change things on the server. Read a tool's definition before you execute it.
- Credential fields are removed from exported traces. Check a trace for other sensitive content before you share it.
- Server text is shown as received. Invisible and text-direction characters in results are shown as `\u` codes.

## Troubleshooting

| Problem | What to do |
| --- | --- |
| The connection fails at once for a local server | Check **Executable path**, and that the arguments are a JSON array of strings. Open **Traffic** and filter by **Logs** to read what the program printed |
| The connection times out | Raise **Request timeout (seconds)**, or check the address and your network |
| The server answers but lists nothing | Its capabilities may not include that list. Read **Server information** |
| An old server does not respond properly | Set **Protocol behavior** to **Legacy**, or choose **Legacy HTTP + SSE** |
| Sign-in fails with a redirect error | Register the redirect address shown above with your provider and set the same port |
| **Execute** is refused | The arguments are not a valid JSON object, or **Validate input** found that they do not match the tool's schema |
| The static preview shows an error or is blank | Install the Microsoft Edge WebView2 Runtime. Pages that depend on scripts show little in a static preview |
