using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string, object>;

internal static class AgentMcpCheck
{
    const string Init = @"{""jsonrpc"":""2.0"",""id"":1,""method"":""initialize"",""params"":{""protocolVersion"":""2025-11-25"",""capabilities"":{},""clientInfo"":{""name"":""probe"",""version"":""1""}}}";
    const string Ready = @"{""jsonrpc"":""2.0"",""method"":""notifications/initialized""}";
    const string List = @"{""jsonrpc"":""2.0"",""method"":""tools/list"",""id"":2}";
    const string Ping = @"{""jsonrpc"":""2.0"",""id"":""a"",""method"":""ping""}";
    const string Call = @"{""jsonrpc"":""2.0"",""id"":3,""method"":""tools/call"",""params"":{""name"":""report_agent_status"",""arguments"":{""source"":""本地 Agent"",""session"":""private-task"",""status"":""failed""}}}";
    const string Meta = @"""_meta"":{""io.modelcontextprotocol/protocolVersion"":""2026-07-28"",""io.modelcontextprotocol/clientCapabilities"":{}}";
    static void Require(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
        Console.WriteLine("PASS " + label);
    }
    static Map[] Run(params string[] lines)
    {
        var input = new MemoryStream(Encoding.UTF8.GetBytes(string.Join("\r\n", lines) + "\n"));
        var output = new MemoryStream();
        AgentMcp.Serve(input, output);
        string text = new UTF8Encoding(false, true).GetString(output.ToArray());
        if (text.StartsWith("\uFEFF", StringComparison.Ordinal) || text.Contains("private-task") ||
            text.Contains("\r") || !text.EndsWith("\n")) throw new Exception("Invalid wire output");
        var json = new JavaScriptSerializer();
        return text.TrimEnd('\n').Split('\n').Select(line => (Map)json.DeserializeObject(line)).ToArray();
    }
    static Map Result(Map r) { return (Map)r["result"]; }
    static int Code(Map r) { return (int)((Map)r["error"])["code"]; }

    static void Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--agent-mcp") { AgentMcp.Run(); return; }
        Environment.SetEnvironmentVariable("PET_AGENT_TEST_CHANNEL", Guid.NewGuid().ToString("N"));
        Require(AgentListener.PipeName.EndsWith(".test." + Environment.GetEnvironmentVariable("PET_AGENT_TEST_CHANNEL")),
            "Isolated pipe");
        var r = Run(Ready, List, Ping, Init, List, Ready, List, Ready, Init, Ping.Replace("ping","missing"));
        Require(r.Length == 7 && Code(r[0]) == -32002 && Result(r[1]).Count == 0 && (string)r[1]["id"] == "a" &&
            (string)Result(r[2])["protocolVersion"] == "2025-11-25" && Code(r[3]) == -32002 &&
            Code(r[5]) == -32600 && Code(r[6]) == -32601, "Handshake, ping, notification silence and unknown method");
        var tools = (object[])Result(r[4])["tools"];
        var tool = (Map)tools.Single();
        var schema = (Map)tool["inputSchema"];
        Require((string)tool["name"] == "report_agent_status" && !(bool)schema["additionalProperties"] &&
            ((object[])schema["required"]).Length == 3, "Exactly one strict status tool");
        r = Run(Init, Ready, List.Replace("tools/list","resources/list"), List.Replace("tools/list","resources/templates/list"));
        Require(((object[])Result(r[1])["resources"]).Length == 0 &&
            ((object[])Result(r[2])["resourceTemplates"]).Length == 0, "Client probes see empty resource lists");
        r = Run("{", "[]", new string('x', 70000), new string('[',60) + new string(']',60),
            Ping.Replace("\"a\"","null"), Init.Replace("clientInfo","other"), Init.Replace("2025-11-25","future"), Ping);
        Require(r.Length == 8 && Code(r[0]) == -32700 && Code(r[1]) == -32600 && Code(r[2]) == -32700 &&
            Code(r[3]) == -32700 && Code(r[4]) == -32600 && Code(r[5]) == -32602 &&
            (string)Result(r[6])["protocolVersion"] == "2025-11-25" && Result(r[7]).Count == 0,
            "Malformed, oversized and deeply nested messages recover; version fallback");
        r = Run(Ping.Replace('"','\''), Ping.Replace("\"method\"","method"), Ready, Ping);
        Require(r.Length == 3 && Code(r[0]) == -32700 && Code(r[1]) == -32700 && Result(r[2]).Count == 0,
            "Reject non-JSON JavaScript literals");
        r = Run(Init, Ready, Call.Replace("report_agent_status","exec"), Call.Replace("\"failed\"","1"),
            Call.Replace("\"source\":","\"more\":\"x\",\"source\":"), Call.Replace("session","missing"),
            Call.Replace("failed","approve"), Call.Replace("本地 Agent","bad/path"), Call);
        Require(r.Length == 8 && r.Skip(1).Take(4).All(x => Code(x) == -32602) &&
            r.Skip(5).All(x => (bool)Result(x)["isError"]), "Unknown tool, wrong arguments, bad values and offline receiver");
        var modern = List.Replace("\"id\":2","\"id\":2,\"params\":{" + Meta + "}");
        r = Run(modern.Replace("tools/list","server/discover"), modern.Replace("2026-07-28","future"), modern, List);
        Require(Result(r[0]).ContainsKey("supportedVersions") && Code(r[1]) == -32022 &&
            (string)Result(r[2])["resultType"] == "complete" && Code(r[3]) == -32002, "Stateless discovery and version checks");
        r = Run(modern.Replace("tools/list","server/discover"), modern, modern.Replace("tools/list","resources/list"),
            modern.Replace("tools/list","resources/templates/list"), Call.Replace("\"arguments\":", Meta + ",\"arguments\":"));
        Require(r.Length == 5 && r.Take(4).All(x => (int)Result(x)["ttlMs"] >= 0 &&
            (string)Result(x)["cacheScope"] == "private") && !Result(r[4]).ContainsKey("ttlMs") &&
            !Result(r[4]).ContainsKey("cacheScope"), "Desktop discovery and lists include cache metadata; calls stay uncached");
        var received = new BlockingCollection<AgentSignal>();
        using (var listener = new AgentListener(received.Add))
        {
            listener.Start();
            var exe = Environment.GetEnvironmentVariable("PET_CHECK_AGENT_EXE") ?? System.Reflection.Assembly.GetExecutingAssembly().Location;
            var info = new ProcessStartInfo(exe, "--agent-mcp") {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            using (var child = Process.Start(info))
            {
                var notice = Call.Replace("\"id\":3,","").Replace("failed","permission");
                byte[] bytes = Encoding.UTF8.GetBytes(Init + "\n" + Ready + "\n" + notice + "\n" + Call + "\n");
                child.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
                child.StandardInput.BaseStream.Close();
                if (!child.WaitForExit(5000)) { child.Kill(); throw new TimeoutException("stdio EOF"); }
                Require(child.ExitCode == 0 && child.StandardError.ReadToEnd() == "", "Quiet stdio process exit");
                var json = new JavaScriptSerializer();
                r = child.StandardOutput.ReadToEnd().TrimEnd('\n').Split('\n').Select(x => (Map)json.DeserializeObject(x)).ToArray();
            }
            AgentSignal signal;
            Require(r.Length == 2 && !(bool)Result(r[1])["isError"], "Tool reported pipe delivery");
            Require(received.TryTake(out signal, 3000), "Listener received frame");
            Require(signal.Source == "本地 Agent" && signal.Phase == AgentPhase.Failed && signal.Session.Length == 32,
                "Only the request delivers a pseudonymous status to the real local pipe");
        }
    }
}
