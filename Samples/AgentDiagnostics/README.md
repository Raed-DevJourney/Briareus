# Agent Diagnostics samples

1. Choose **Agent Diagnostics** in Briareus and leave **Provider** set to **Local demo**.
2. Select **Start DevUI**. Choose the bundled mock chat to try a conversation with no account.
3. Choose **API Response Assistant** and send `sample`, or paste the contents of [api-response.json](api-response.json). Review the inferred schema and suggested response checks.
4. Choose **MCP Trace Assistant** and paste [mcp-trace.json](mcp-trace.json) or a redacted export from MCP Inspector. The assistant summarizes metadata and timings locally.
5. Use **Test prompts** to save a prompt and repeat it with another agent.
6. To test an existing Foundry Prompt Agent, stop DevUI, select the corresponding provider, and enter your project endpoint and agent name. Add the version and a comparison version if you want to run the same prompt against both. Choose Microsoft Entra browser sign-in or an existing Azure CLI sign-in.

You can open [local-demo.profile.json](local-demo.profile.json) as a connection profile. Briareus saves connection metadata and instructions. API keys remain in the session. [Microsoft DevUI](https://learn.microsoft.com/en-us/agent-framework/integrations/by-component/ui/devui/) · [Connect to a Foundry agent](https://learn.microsoft.com/en-us/agent-framework/integrations/by-component/agent-services/foundry)
