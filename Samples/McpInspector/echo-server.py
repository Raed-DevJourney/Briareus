"""Serve a local MCP echo tool, resource, and prompt using newline-delimited JSON."""

import json
import sys


def handle(method, parameters):
    """Return the result for one supported MCP request."""
    if method == "initialize":
        return {
            "protocolVersion": "2025-11-25",
            "serverInfo": {"name": "Briareus Echo Sample", "version": "1.0.0"},
            "capabilities": {"tools": {}, "resources": {}, "prompts": {}},
        }
    if method == "ping":
        return {}
    if method == "tools/list":
        return {"tools": [{
            "name": "echo",
            "description": "Return the message you pass.",
            "inputSchema": {
                "type": "object",
                "properties": {"message": {"type": "string"}},
                "required": ["message"],
            },
            "annotations": {"readOnlyHint": True, "destructiveHint": False},
        }]}
    if method == "tools/call" and parameters.get("name") == "echo":
        text = parameters.get("arguments", {}).get("message")
        if not isinstance(text, str):
            return {"isError": True, "content": [{"type": "text", "text": "A message is required."}]}
        return {"content": [{"type": "text", "text": text}]}
    if method == "resources/list":
        return {"resources": [{"name": "Guide", "uri": "sample://briareus/guide", "mimeType": "text/plain"}]}
    if method == "resources/templates/list":
        return {"resourceTemplates": []}
    if method == "resources/read" and parameters.get("uri") == "sample://briareus/guide":
        return {"contents": [{
            "uri": "sample://briareus/guide",
            "mimeType": "text/plain",
            "text": "Try the echo tool, then review your request on the Traffic tab.",
        }]}
    if method == "prompts/list":
        return {"prompts": [{"name": "greet", "arguments": [{"name": "name", "required": True}]}]}
    if method == "prompts/get" and parameters.get("name") == "greet":
        name = parameters.get("arguments", {}).get("name", "developer")
        return {"messages": [{"role": "user", "content": {"type": "text", "text": f"Say hello to {name}."}}]}
    return None


def serve():
    """Read requests from stdin and write JSON-RPC replies to stdout."""
    sys.stdin.reconfigure(encoding="utf-8")
    sys.stdout.reconfigure(encoding="utf-8")
    print("Briareus Echo Sample ready", file=sys.stderr, flush=True)
    for line in sys.stdin:
        try:
            request = json.loads(line)
        except json.JSONDecodeError:
            continue
        if not isinstance(request, dict) or "id" not in request:
            continue
        result = handle(request.get("method"), request.get("params") or {})
        response = {"jsonrpc": "2.0", "id": request["id"]}
        if result is None:
            response["error"] = {"code": -32601, "message": "Method not found"}
        else:
            response["result"] = result
        print(json.dumps(response, ensure_ascii=False), flush=True)


if __name__ == "__main__":
    serve()
