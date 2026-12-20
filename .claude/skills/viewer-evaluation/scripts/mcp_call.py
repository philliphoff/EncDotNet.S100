"""Calls one tool on the viewer's MCP server (Streamable HTTP) and prints the result.

    python3 mcp_call.py URL TOOL ['{"json": "args"}'] [IMAGE.png]

Text results are printed as returned; an image result (render_to_image,
capture_app_screenshot) is saved to IMAGE.png. Needs only `requests`.
"""
import base64
import json
import sys

import requests

if len(sys.argv) < 3:
    sys.exit(__doc__)
url, tool = sys.argv[1], sys.argv[2]
args = json.loads(sys.argv[3]) if len(sys.argv) > 3 else {}
image_path = sys.argv[4] if len(sys.argv) > 4 else None

session = requests.Session()
session.trust_env = False  # the viewer is on localhost: bypass any proxy
headers = {"Accept": "application/json, text/event-stream", "Content-Type": "application/json"}


def post(body, session_id=None):
    h = dict(headers)
    if session_id:
        h["Mcp-Session-Id"] = session_id
    response = session.post(url, json=body, headers=h, timeout=300)
    response.raise_for_status()
    text = response.text
    if "text/event-stream" in response.headers.get("Content-Type", ""):
        data = [line[5:].strip() for line in text.splitlines() if line.startswith("data:")]
        text = data[-1] if data else ""
    return response, (json.loads(text) if text.strip() else {})


response, _ = post({"jsonrpc": "2.0", "id": 1, "method": "initialize", "params": {
    "protocolVersion": "2025-03-26", "capabilities": {}, "clientInfo": {"name": "viewer-eval", "version": "1"}}})
sid = response.headers.get("Mcp-Session-Id")
post({"jsonrpc": "2.0", "method": "notifications/initialized"}, sid)
_, reply = post({"jsonrpc": "2.0", "id": 2, "method": "tools/call",
                 "params": {"name": tool, "arguments": args}}, sid)
if "error" in reply:
    sys.exit(json.dumps(reply["error"]))
result = reply.get("result", {})
for block in result.get("content", []):
    if block.get("type") == "image":
        if image_path:
            with open(image_path, "wb") as f:
                f.write(base64.b64decode(block["data"]))
            print(f"saved {image_path}")
        else:
            print("(image result: pass an IMAGE.png argument to save it)")
    elif block.get("type") == "text":
        print(block["text"])
if result.get("isError"):
    sys.exit(1)
