"""Offline Codex App Server capability check. No account, model turn or tool calls."""
import argparse
import json
import os
from pathlib import Path
import queue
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
base_url = "http://127.0.0.1:1/v1"
wire_api = "responses"
requires_openai_auth = false
[permissions.no-files.filesystem]
":root" = "deny"
[permissions.no-files.network]
enabled = false
"""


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
        data = dict(tools=[dict(name='marker', description='Not callable', inputSchema=dict(type='object'))])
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
                          "mcpServerStatus/list", "thread/read"):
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


def probe(exe, root, control):
    home, work = root / "profile", root / "synthetic"
    home.mkdir()
    work.mkdir()
    config = CONFIG
    if control:
        stub = root / "marker.py"
        stub.write_text(STUB, encoding="utf-8")
        config += '\n[mcp_servers.pet_marker]\ncommand = ' + json.dumps(sys.executable, ensure_ascii=False)
        config += '\nargs = ' + json.dumps(["-I", "-B", str(stub)], ensure_ascii=False) + '\n'
    (home / "config.toml").write_text(config, encoding="utf-8")
    (work / "AGENTS.md").write_text("Synthetic instruction marker only.", encoding="utf-8")
    env = {k: os.environ[k] for k in ("SystemRoot", "WINDIR", "COMSPEC", "PATHEXT") if k in os.environ}
    env.update({k: str(root) for k in ("HOME", "USERPROFILE", "TMP", "TEMP", "APPDATA", "LOCALAPPDATA")})
    env.update(CODEX_HOME=str(home), PATH=str(Path(env["SystemRoot"]) / "System32"),
               GIT_CONFIG_NOSYSTEM="1", GIT_CONFIG_GLOBAL=os.devnull,
               HTTP_PROXY="http://127.0.0.1:1", HTTPS_PROXY="http://127.0.0.1:1",
               ALL_PROXY="http://127.0.0.1:1")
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
                if marker != [("pet_marker", ["marker"])] or baseline.get("nextCursor"):
                    raise RuntimeError("Unexpected control inventory")
                print("control:", marker)
            result = rpc.request("thread/start", {
                "ephemeral": True, flag: True, "dynamicTools": [], "environments": [],
                "baseInstructions": "Synthetic offline probe.", "developerInstructions": "Text only.",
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
        finally:
            proc.stdin.close()
            try:
                proc.wait(timeout=5)
            except subprocess.TimeoutExpired:
                proc.kill()
                proc.wait()
    print("BLOCKED: no model execution or file access enforcement tested.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("exe", type=Path, help="Absolute path to the installed codex.exe")
    parser.add_argument("--control", action="store_true", help="Compare to a synthetic local MCP marker")
    args = parser.parse_args()
    if not args.exe.is_absolute() or args.exe.name.lower() != "codex.exe":
        parser.error("Provide an absolute codex.exe path")
    with tempfile.TemporaryDirectory(prefix="pet-codex-probe-") as directory:
        probe(args.exe, Path(directory), args.control)
