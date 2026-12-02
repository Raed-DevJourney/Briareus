"""Serve a local, synthetic Tasks, Skills, and Apps example over MCP stdio."""

import hashlib
import json
import sys
from datetime import datetime, timezone


APP_URI = "ui://briareus-sample/example.html"
APP_HTML = """<h1>MCP Apps sample</h1>
<p>This response comes from a local stdio fixture.</p>
<style>h1 {color: var(--color-text-info, #18706c);}</style>"""
SKILL_URI = "skill://briareus-sample/SKILL.md"
SKILL_TEXT = "---\nname: briareus-sample\ndescription: Local synthetic skill\n---\nUse the echo tool on fixture text."
TASK_EXTENSION = "io.modelcontextprotocol/tasks"
TASKS = {}


def timestamp():
    """Return the current UTC time for task metadata."""
    return datetime.now(timezone.utc).isoformat()


def tool_result(message):
    """Return one plain-text echo result."""
    return {"resultType": "complete", "content": [{"type": "text", "text": message}]}


def skill_manifest():
    """Describe the exact bytes returned by the example skill file."""
    content = SKILL_TEXT.encode("utf-8")
    return {
        "uri": SKILL_URI,
        "frontmatter": {"name": "briareus-sample", "description": "Local synthetic skill"},
        "resources": [{
            "uri": SKILL_URI,
            "size": len(content),
            "digest": "sha256:" + hashlib.sha256(content).hexdigest(),
        }],
    }


def call_tool(parameters):
    """Echo inline or create a bounded synthetic task when the client opts in."""
    arguments = parameters.get("arguments", {})
    message = arguments.get("message", "")
    if not isinstance(message, str) or len(message) > 256:
        raise ValueError("Use a message of up to 256 characters.")
    extensions = parameters.get("_meta", {}).get("io.modelcontextprotocol/clientCapabilities", {}).get("extensions", {})
    if TASK_EXTENSION not in extensions:
        return tool_result(message)
    if len(TASKS) >= 64:
        raise ValueError("Reconnect to reset the sample's 64-task limit.")

    task_id = f"sample-{len(TASKS) + 1}"
    stamp = timestamp()
    TASKS[task_id] = {"message": message, "createdAt": stamp, "cancelled": False}
    return {
        "resultType": "task", "taskId": task_id, "status": "working",
        "createdAt": stamp, "lastUpdatedAt": stamp, "pollIntervalMs": 500,
    }


def task_status(parameters, cancel):
    """Return the selected task or mark it cancelled in memory."""
    task_id = parameters["taskId"]
    task = TASKS[task_id]
    task["cancelled"] = task["cancelled"] or cancel
    result = {
        "resultType": "complete", "taskId": task_id, "createdAt": task["createdAt"],
        "lastUpdatedAt": timestamp(), "status": "cancelled" if task["cancelled"] else "completed",
    }
    if not task["cancelled"]:
        result["result"] = tool_result(task["message"])
    return result


def respond(method, parameters):
    """Build a supported MCP response. The fixture exercises only synthetic data."""
    if method == "server/discover":
        return {
            "resultType": "complete",
            "supportedVersions": ["2026-07-28"],
            "_meta": {"io.modelcontextprotocol/serverInfo": {"name": "Briareus Extension Sample", "version": "1"}},
            "capabilities": {
                "tools": {}, "resources": {},
                "extensions": {TASK_EXTENSION: {}, "io.modelcontextprotocol/skills": {}, "io.modelcontextprotocol/ui": {}},
            },
        }
    if method == "tools/list":
        return {"resultType": "complete", "tools": [{
            "name": "echo",
            "description": "Echo a synthetic message.",
            "inputSchema": {"type": "object", "properties": {"message": {"type": "string"}}, "required": ["message"]},
            "_meta": {"ui": {"resourceUri": APP_URI}},
        }]}
    if method == "tools/call" and parameters["name"] == "echo":
        return call_tool(parameters)
    if method in {"tasks/get", "tasks/cancel"}:
        return task_status(parameters, cancel=method == "tasks/cancel")
    if method == "skills/list":
        return {"resultType": "complete", "skills": [skill_manifest()]}
    if method == "skills/get" and parameters["uri"] == SKILL_URI:
        return {"resultType": "complete", "skill": skill_manifest()}
    if method == "resources/list":
        return {"resultType": "complete", "resources": [
            {"uri": SKILL_URI, "name": "Sample skill text", "mimeType": "text/markdown"},
            {"uri": APP_URI, "name": "Sample App preview", "mimeType": "text/html;profile=mcp-app"},
        ]}
    if method == "resources/read" and parameters["uri"] in {SKILL_URI, APP_URI}:
        uri = parameters["uri"]
        text, mime = (SKILL_TEXT, "text/markdown") if uri == SKILL_URI else (APP_HTML, "text/html;profile=mcp-app")
        return {"resultType": "complete", "contents": [{"uri": uri, "text": text, "mimeType": mime}]}
    if method == "ping":
        return {"resultType": "complete"}
    return None


def serve():
    """Read newline-delimited messages and write protocol responses to stdout."""
    for line in sys.stdin:
        try:
            message = json.loads(line)
            if not isinstance(message, dict) or "id" not in message:
                continue
            response = {"jsonrpc": "2.0", "id": message["id"]}
            try:
                result = respond(message.get("method"), message.get("params", {}))
                if result is None:
                    response["error"] = {"code": -32601, "message": "Unsupported fixture request."}
                else:
                    response["result"] = result
            except (KeyError, TypeError, ValueError):
                response["error"] = {"code": -32602, "message": "Invalid fixture parameters."}
            print(json.dumps(response), flush=True)
        except json.JSONDecodeError:
            continue


if __name__ == "__main__":
    serve()
