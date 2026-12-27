"""Offline Codex App Server check. Optional synthetic turn to a loopback-only sink."""
import argparse
from contextlib import contextmanager
from http.server import BaseHTTPRequestHandler
import json
import os
from pathlib import Path
import queue
import secrets
from socketserver import TCPServer
import subprocess
import sys
import tempfile
import threading
import time


CONFIG = """
model = "probe-offline"
model_provider = "probe"
default_permissions = "no-files"
approval_policy = "never"
web_search = "disabled"
cli_auth_credentials_store = "file"
check_for_update_on_startup = false
[analytics]
enabled = false
[features]
shell_tool = false
hooks = false
plugins = false
[model_providers.probe]
name = "Offline probe"
base_url = "{base_url}"
wire_api = "responses"
requires_openai_auth = false
request_max_retries = 0
stream_max_retries = 0
[permissions.no-files.filesystem]
":root" = "deny"
[permissions.no-files.network]
enabled = false
"""


PROJECT = "probe_project_instruction_19fd"
GLOBAL = "probe_global_instruction_73cb"
PROMPT = "probe_synthetic_message_b6a9"
BASE = "Synthetic offline probe."
DEVELOPER = "Text only."


@contextmanager
def capture():
    """Collect one bounded Responses payload, then deliberately end with HTTP 400."""
    path = "/" + secrets.token_hex(12) + "/v1"
    received = queue.Queue(maxsize=1)

    class Handler(BaseHTTPRequestHandler):
        timeout = 3

        def log_message(self, *args):
            pass

        def do_POST(self):
            size = self.headers.get("Content-Length", "")
            if (self.path != path + "/responses" or "Authorization" in self.headers or "api-key" in self.headers or
                    not size.isdecimal() or len(size) > 7 or not 0 < int(size) <= 1048576 or
                    self.headers.get("Content-Encoding", "identity") != "identity"):
                payload = None
            else:
                payload = self.rfile.read(int(size))
            self.send_response_only(400)
            self.send_header("Content-Type", "application/json")
            self.end_headers()
            self.wfile.write(b'{"error":{"message":"End of offline capture"}}')
            received.put_nowait(payload)

    with TCPServer(("127.0.0.1", 0), Handler) as server:
        server.timeout = 15
        worker = threading.Thread(target=server.handle_request, daemon=True)
        worker.start()
        yield "http://127.0.0.1:" + str(server.server_address[1]) + path, received


def inspect_turn(rpc, thread, received, work):
    rpc.request("turn/start", {"threadId": thread["id"], "input": [{"type": "text", "text": PROMPT}]})
    try:
        raw = received.get(timeout=10)
    except queue.Empty:
        raise RuntimeError("No loopback POST; no login or fallback attempted") from None
    if not raw:
        raise RuntimeError("Unexpected request path, authentication, encoding or size")
    body = json.loads(raw)
    inputs = body.get("input")
    if not isinstance(inputs, list) or not all(isinstance(item, dict) for item in inputs):
        raise RuntimeError("Unexpected Responses input format")
    roles = [(item.get("type"), item.get("role")) for item in inputs]
    texts = [[part.get("text") for part in item.get("content", [])] for item in inputs]
    tools = body.get("tools")
    print("POST responses model:", body.get("model"), "tools:", len(tools) if isinstance(tools, list) else None,
          "tool_choice:", body.get("tool_choice"))
    print("input types and roles:", roles)
    serialized = json.dumps(body, ensure_ascii=False).casefold().replace("\\\\", "/")
    print("top-level instructions length:", len(body.get("instructions") or ""))
    print("exact synthetic messages:", texts == [[BASE], [DEVELOPER], [PROMPT]])
    if (body.get("model") != "probe-offline" or tools != [] or
            roles != [("message", "developer"), ("message", "developer"), ("message", "user")] or
            texts != [[BASE], [DEVELOPER], [PROMPT]] or body.get("instructions") or
            any(s in serialized for s in (GLOBAL, PROJECT, "pet_marker", "probe_mcp_marker_5cab",
                                           work.as_posix().casefold()))):
        raise RuntimeError("Unexpected request content")
    print("PASS only synthetic messages; global, project, cwd, MCP server and tool markers absent")


# Isolated synthetic control. It advertises one dummy tool but implements no calls.
STUB = """
import json, sys
for line in sys.stdin:
    message = json.loads(line)
    if 'id' not in message:
        continue
    method = message['method']
    if method == 'initialize':
        data = dict(protocolVersion=message['params']['protocolVersion'],
                    capabilities={'tools': {}}, serverInfo=dict(name='marker', version='1'))
    elif method == 'tools/list':
        data = dict(tools=[dict(name='probe_mcp_marker_5cab', description='Not callable', inputSchema=dict(type='object'))])
    elif method == 'ping':
        data = {}
    else:
        break
    print(json.dumps(dict(jsonrpc='2.0', id=message['id'], result=data)), flush=True)
"""


class Protocol:
    def __init__(self, proc):
        self.proc = proc
        self.lines = queue.Queue()
        self.seq = 0
        threading.Thread(target=self.read, daemon=True).start()

    def read(self):
        for line in self.proc.stdout:
            self.lines.put(line)
        self.lines.put(None)

    def request(self, method, params):
        if method not in ("initialize", "initialized", "thread/start",
                          "mcpServerStatus/list", "thread/read", "turn/start"):
            raise ValueError("Unexpected RPC")
        self.seq += 1
        packet = {"jsonrpc": "2.0", "method": method, "params": params}
        if method != "initialized":
            packet["id"] = self.seq
        self.proc.stdin.write(json.dumps(packet).encode() + b"\n")
        self.proc.stdin.flush()
        if method == "initialized":
            return
        deadline = time.monotonic() + 15
        while True:
            line = self.lines.get(timeout=max(0, deadline - time.monotonic()))
            if not line:
                raise RuntimeError("App Server exited")
            reply = json.loads(line)
            if "method" in reply:
                if "id" in reply:
                    raise RuntimeError("Unexpected server request")
                continue
            if reply.get("id") != self.seq:
                raise RuntimeError("Unexpected reply")
            if "error" in reply:
                raise RuntimeError(method + ": " + reply["error"]["message"][:350])
            return reply["result"]


def check_instruction_control(rpc, home, work):
    # Use the same deny-read policy. Never retry with broader permissions.
    try:
        ordinary = rpc.request("thread/start", {
            "ephemeral": True, "cwd": str(work), "approvalPolicy": "never",
            "permissions": "no-files", "allowProviderModelFallback": False,
        })
    except RuntimeError as exc:
        reason = str(exc)
        if ("failed to load AGENTS.md" not in reason or
                "refusing to run unsandboxed" not in reason):
            raise
        print("LIMIT ordinary control refused AGENTS.md loading under Windows sandbox; no positive control")
        return
    if not ordinary["thread"]["ephemeral"] or ordinary["thread"]["turns"]:
        raise RuntimeError("Unexpected control thread state")
    sources = {Path(p).resolve() for p in ordinary["instructionSources"]}
    expected = {(folder / "AGENTS.md").resolve() for folder in (home, work)}
    if sources - expected:
        raise RuntimeError("Unexpected instruction source")
    print("Ordinary control: synthetic instruction files listed", len(sources), "of", len(expected))


def probe(exe, root, control, sink=None):
    home, work = root / "profile", root / "synthetic"
    home.mkdir()
    work.mkdir()
    config = CONFIG.format(base_url=sink[0] if sink else "http://127.0.0.1:1/v1")
    if control:
        stub = root / "marker.py"
        stub.write_text(STUB, encoding="utf-8")
        config += '\n[mcp_servers.pet_marker]\ncommand = ' + json.dumps(sys.executable, ensure_ascii=False)
        config += '\nargs = ' + json.dumps(["-I", "-B", str(stub)], ensure_ascii=False) + '\n'
    (home / "config.toml").write_text(config, encoding="utf-8")
    (home / "AGENTS.md").write_text(GLOBAL, encoding="utf-8")
    (work / "AGENTS.md").write_text(PROJECT, encoding="utf-8")
    env = {k: os.environ[k] for k in ("SystemRoot", "WINDIR", "COMSPEC", "PATHEXT") if k in os.environ}
    env.update({k: str(root) for k in ("HOME", "USERPROFILE", "TMP", "TEMP", "APPDATA", "LOCALAPPDATA")})
    env.update(CODEX_HOME=str(home), PATH=str(Path(env["SystemRoot"]) / "System32"),
               GIT_CONFIG_NOSYSTEM="1", GIT_CONFIG_GLOBAL=os.devnull,
               HTTP_PROXY="http://127.0.0.1:1", HTTPS_PROXY="http://127.0.0.1:1",
               ALL_PROXY="http://127.0.0.1:1", NO_PROXY="127.0.0.1")
    opts = dict(env=env, cwd=work, stderr=subprocess.DEVNULL, creationflags=subprocess.CREATE_NO_WINDOW)

    def run(*args):
        return subprocess.check_output([exe, *args], timeout=20, **opts).decode().strip()

    print(run("--version"))
    flag = "isolatedDynamicTools"
    for experimental in (False, True):
        out = root / ("experimental" if experimental else "stable")
        run("app-server", "generate-json-schema", "--out", out, *(["--experimental"] if experimental else []))
        def fields(name):
            return json.loads(next(out.rglob(name + ".json")).read_bytes())["properties"]
        request, response = fields("ThreadStartParams"), fields("ThreadStartResponse")
        print(out.name, flag, "request:", flag in request, "response:", flag in response)
    if flag not in request or flag not in response:
        print("BLOCKED: no isolated startup contract; no fallback.")
        return
    print("schema:", request[flag].get("description"), response[flag].get("description"))

    with subprocess.Popen([exe, "app-server", "--listen", "stdio://"], stdin=subprocess.PIPE,
                          stdout=subprocess.PIPE, **opts) as proc:
        try:
            rpc = Protocol(proc)
            rpc.request("initialize", {"clientInfo": {"name": "pet_probe", "version": "1.0"},
                                       "capabilities": {"experimentalApi": True}})
            rpc.request("initialized", {})
            if control:
                baseline = rpc.request("mcpServerStatus/list", {})
                marker = [(m["name"], list(m["tools"])) for m in baseline["data"]]
                if marker != [("pet_marker", ["probe_mcp_marker_5cab"])] or baseline.get("nextCursor"):
                    raise RuntimeError("Unexpected control inventory")
                print("control:", marker)
                check_instruction_control(rpc, home, work)
            result = rpc.request("thread/start", {
                "ephemeral": True, flag: True, "dynamicTools": [], "environments": [],
                "baseInstructions": BASE, "developerInstructions": DEVELOPER,
                "allowProviderModelFallback": False,
                "runtimeWorkspaceRoots": [], "cwd": str(work), "approvalPolicy": "never",
                "permissions": "no-files",
            })
            thread = result["thread"]
            if (result.get(flag) is not True or thread.get("ephemeral") is not True or
                    thread["path"] is not None or thread["turns"] != [] or thread["modelProvider"] != "probe" or
                    thread["environments"] != [] or result["runtimeWorkspaceRoots"] != [] or
                    result["instructionSources"] != [] or result["approvalPolicy"] != "never" or
                    result["activePermissionProfile"]["id"] != "no-files" or
                    result["sandbox"]["networkAccess"] is not False):
                raise RuntimeError("Unexpected startup policy or thread metadata")
            print("PASS isolatedDynamicTools=true ephemeral=true path=null turns=0 provider=probe")
            print("PASS environments=[] runtimeWorkspaceRoots=[] instructionSources=[]")
            print("profile:", result["activePermissionProfile"]["id"], "sandbox:", result["sandbox"])
            status = rpc.request("mcpServerStatus/list", {"threadId": thread["id"]})
            print("MCP entries:", len(status["data"]), "more:", bool(status.get("nextCursor")))
            if status["data"] != [] or status.get("nextCursor"):
                raise RuntimeError("Thread MCP inventory not empty")
            read = rpc.request("thread/read", {"threadId": thread["id"]})
            if read["thread"]["ephemeral"] is not True or read["thread"]["environments"] != []:
                raise RuntimeError("Unexpected readback")
            print("PASS thread/read confirmed ephemeral and no environments")
            if sink:
                if thread["model"] != "probe-offline" or "allowProviderModelFallback" not in request:
                    raise RuntimeError("Cannot verify the offline model selection or fallback control")
                inspect_turn(rpc, thread, sink[1], work)
        finally:
            proc.stdin.close()
            try:
                proc.wait(timeout=5)
            except subprocess.TimeoutExpired:
                proc.kill()
                proc.wait()
    print("BLOCKED: real login, model execution and file access enforcement not tested.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("exe", type=Path, help="Absolute path to the installed codex.exe")
    parser.add_argument("--control", action="store_true", help="Compare to a synthetic local MCP marker")
    parser.add_argument("--capture", action="store_true", help="Include control and one synthetic loopback POST")
    args = parser.parse_args()
    if not args.exe.is_absolute() or args.exe.name.lower() != "codex.exe":
        parser.error("Provide an absolute codex.exe path")
    with tempfile.TemporaryDirectory(prefix="pet-codex-probe-") as directory:
        if args.capture:
            with capture() as sink:
                probe(args.exe, Path(directory), True, sink)
        else:
            probe(args.exe, Path(directory), args.control)
