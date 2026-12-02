# Agent Diagnostics

Agent Diagnostics opens Microsoft DevUI inside Briareus so you can chat with an assistant and compare answers. It works without an account using a local demo, and it can connect to an OpenAI-compatible model, a Microsoft Foundry model, or an agent that already exists in Microsoft Foundry.

## When to use it

- Try a chat workflow without signing in to anything.
- Check how a model or a deployed agent answers a fixed prompt.
- Compare two versions of a Foundry Prompt Agent with the same input.
- Ask a local assistant to explain a JSON API response or an exported MCP trace.

## Quick start

1. Leave **Provider** set to **Local demo**.
2. Select **Start DevUI**. The **DevUI chat** tab opens when the local service is ready.
3. In DevUI, choose the API Response Assistant.
4. Type a message, or paste a JSON response, and send it.
5. Select **Stop** when you have finished.

## Choose a connection

Set these on the **Connection** tab before you start a session.

| Provider | What to enter |
| --- | --- |
| Local demo | Nothing. The sample assistants run on your computer |
| OpenAI-compatible model | **Endpoint**, **Model or deployment**, and **API key**. A model on your own computer may accept an empty key |
| Microsoft Foundry model | **Endpoint**, the deployment name, and a sign-in method |
| Existing Foundry Prompt Agent | The project **Endpoint**, **Agent name**, and optionally a **Version** |
| Deployed Foundry Hosted Agent | The hosted agent's **Endpoint** and a sign-in method |

- **System instructions** are optional and apply to a model connection.
- **Azure sign-in** offers a browser sign-in or an existing Azure CLI sign-in. Enter **Tenant ID** or **Application client ID** only if your organization requires them.
- Select **Include the local API response and MCP trace assistants** to have the two sample assistants available beside your own connection.

> Stop the session before you change the provider. Settings are read when a session starts.

## Compare two agent versions

1. Choose **Existing Foundry Prompt Agent** and enter the agent name.
2. Enter the first version in **Version** and the second in **Comparison version**.
3. Select **Start DevUI**. Both versions are registered in the same session.
4. Open **Test prompts**, write the input, and select **Copy prompt**.
5. Paste the prompt into each agent's chat in turn and compare the answers.

## Reuse a test prompt

On the **Test prompts** tab:

- **Use sample** inserts a synthetic JSON prompt for the local API Response Assistant.
- **Open** and **Save** read and write the prompt as a UTF-8 text file.
- **Copy prompt** puts it on the clipboard, ready to paste into DevUI.

## Save and open profiles

- **Save profile** writes the endpoints, agent settings, and system instructions to a JSON file.
- **Open profile** loads a profile so you can review it before you start.

> A profile never contains the API key. Enter the key again each session.

## Limits

| Item | Limit |
| --- | --- |
| Profile file | 48 KB |

## Privacy and safety

- **Local demo** sends nothing off your computer.
- With any other provider, your messages go to the endpoint you entered, under that provider's terms.
- The API key is held in memory for the session only.
- The DevUI page is served by a private service on your computer and closes when you select **Stop** or close Briareus.

## Troubleshooting

| Problem | What to do |
| --- | --- |
| Nothing happens after **Start DevUI**, or the service fails to start | Install the .NET ASP.NET Core Runtime and the Microsoft Edge WebView2 Runtime, then try again |
| The provider rejects the request | Check the endpoint, the model or deployment name, and the key. Read the status line for the provider's message |
| Sign-in does not complete | Finish the sign-in in the browser window, or switch **Azure sign-in** to the Azure CLI option after signing in there |
| A changed setting has no effect | Select **Stop**, then **Start DevUI**. Settings apply when a session starts |
