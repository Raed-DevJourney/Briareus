"""Run a loopback test fixture for the Briareus API Client samples."""

from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
from urllib.parse import urlsplit


class EchoHandler(BaseHTTPRequestHandler):
    """Handles the sample health and echo requests."""

    def do_GET(self):
        """Respond with a small health document."""
        if urlsplit(self.path).path == "/health":
            self.write_json(200, {"state": "ready", "service": "Briareus sample"})
        else:
            self.write_json(404, {"error": "Unknown sample endpoint"})

    def do_POST(self):
        """Echo a bounded JSON object without persisting it."""
        if urlsplit(self.path).path != "/echo":
            self.write_json(404, {"error": "Unknown sample endpoint"})
            return

        try:
            length = int(self.headers.get("Content-Length", "0"))
            if not 0 < length <= 65536:
                raise ValueError("Use a JSON body up to 64 KiB")
            body = json.loads(self.rfile.read(length))
            if not isinstance(body, dict):
                raise ValueError("Use a JSON object")
        except (ValueError, UnicodeDecodeError):
            self.write_json(400, {"error": "The sample expects a JSON object up to 64 KiB"})
            return

        self.write_json(201, body)

    def write_json(self, status, value):
        """Return the specified status with an encoded JSON value."""
        body = json.dumps(value).encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)


if __name__ == "__main__":
    with ThreadingHTTPServer(("127.0.0.1", 8765), EchoHandler) as server:
        print("Briareus API sample at http://127.0.0.1:8765")
        try:
            server.serve_forever()
        except KeyboardInterrupt:
            pass
