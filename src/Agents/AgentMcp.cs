using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string, object>;

// One JSON-RPC message per line. No console text, host commands or approval decisions.
internal static class AgentMcp
{
    const int Limit = 65536;
    // Only static discovery/list metadata is cacheable, never a status delivery.
    const int MetadataTtlMs = 60000;
    const string MetadataScope = "private";
    // JavaScriptSerializer also accepts JavaScript literals, single quotes and bare keys.
    static readonly Regex JsonTokens = new Regex(
        @"\A(?>[ \t\r{}\[\],:]|true|false|null|-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?|""(?>[^""\\\x00-\x1f]|\\(?:[""\\/bfnrt]|u[0-9a-fA-F]{4}))*"")+\z",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250));
    const string Tool = "report_agent_status", Modern = "2026-07-28", Prefix = "io.modelcontextprotocol/";
    static readonly string[] Versions = { Modern, "2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05" };
    static readonly object Info = new { name = "desktop-pet", version = "1.0.0" };
    static readonly object Capabilities = new { tools = new { listChanged = false } };
    static readonly object Definition = new {
        name = Tool, description = "Report local task status only. Does not approve actions or confirm user visibility.",
        inputSchema = new {
            type = "object", additionalProperties = false, required = new[] { "source", "session", "status" },
            properties = new {
                source = new { type = "string", minLength = 1, maxLength = 24,
                    description = "Short agent name. Start with a letter, number or Han character. Spaces, . _ - allowed inside." },
                session = new { type = "string", minLength = 1, maxLength = 256,
                    description = "Stable opaque task ID. Do not include prompts or secrets." },
                status = new { type = "string", @enum = new[] { "working", "permission", "finished", "interrupted", "failed" } }
            }
        }
    };

    internal static void Run()
    {
        try { Serve(Console.OpenStandardInput(), Console.OpenStandardOutput()); }
        catch (IOException) { } // Host closed its pipes.
        catch (ObjectDisposedException) { }
    }

    internal static void Serve(Stream input, Stream output)
    {
        var utf8 = new UTF8Encoding(false, true);
        var json = new JavaScriptSerializer { MaxJsonLength = Limit * 8, RecursionLimit = 32 };
        var reader = new BufferedStream(input, 4096);
        var writer = new StreamWriter(output, utf8) { NewLine = "\n", AutoFlush = true };
        var line = new byte[Limit];
        int length = 0;
        var state = new Connection();
        for (int b; (b = reader.ReadByte()) >= 0; )
        {
            if (b != '\n')
            {
                if (length < Limit) line[length] = (byte)b;
                if (length <= Limit) length++;
                continue;
            }
            object reply;
            try
            {
                if (length > Limit) throw new FormatException();
                string text = utf8.GetString(line, 0, length);
                if (!JsonTokens.IsMatch(text)) throw new FormatException();
                reply = state.Handle(json.DeserializeObject(text) as Map);
            }
            catch (Exception) { reply = Error(null, -32700, "Parse error"); }
            length = 0;
            if (reply != null) writer.WriteLine(json.Serialize(reply));
        }
    }

    static object Field(Map map, string key)
    {
        object value;
        return map != null && map.TryGetValue(key, out value) ? value : null;
    }
    static object Error(object id, int code, string message)
    {
        return new { jsonrpc = "2.0", id, error = new { code, message } };
    }
    static object Result(object id, object result) { return new { jsonrpc = "2.0", id, result }; }

    sealed class Connection
    {
        bool initialized, ready;
        internal object Handle(Map request)
        {
            var method = Field(request, "method") as string;
            var id = Field(request, "id");
            if (method == null && request != null && !request.ContainsKey("method") &&
                (request.ContainsKey("result") || request.ContainsKey("error"))) return null;
            if (Field(request, "jsonrpc") as string != "2.0" || method == null ||
                request.ContainsKey("error") || request.ContainsKey("result"))
                return Error(null, -32600, "Invalid request");
            var p = Field(request, "params") as Map;
            bool badParams = request.ContainsKey("params") && p == null;
            if (!request.ContainsKey("id"))
            {
                if (!badParams && initialized && method == "notifications/initialized") ready = true;
                return null; // In particular, never execute tools/call notifications.
            }
            if (!(id is string || id is int || id is long)) return Error(null, -32600, "Invalid request");
            var invalid = Error(id, -32602, "Invalid params");
            if (badParams) return invalid;
            var meta = Field(p, "_meta") as Map;
            bool modern = meta != null && meta.ContainsKey(Prefix + "protocolVersion");
            if (modern)
            {
                var version = Field(meta, Prefix + "protocolVersion") as string;
                if (version == null || !(Field(meta, Prefix + "clientCapabilities") is Map)) return invalid;
                if (version != Modern)
                    return new { jsonrpc = "2.0", id, error = new { code = -32022, message = "Unsupported protocol version",
                        data = new { supported = Versions, requested = version } } };
            }
            if (method == "server/discover")
                return modern ? Result(id, new { resultType = "complete", supportedVersions = Versions,
                    ttlMs = MetadataTtlMs, cacheScope = MetadataScope,
                    capabilities = Capabilities, _meta = new Map { { Prefix + "serverInfo", Info } } }) : invalid;
            if (method == "ping") return Result(id, new { });
            if (method == "initialize" && !modern)
            {
                if (initialized) return Error(id, -32600, "Already initialized");
                var version = Field(p,"protocolVersion") as string;
                var client = Field(p,"clientInfo") as Map;
                if (string.IsNullOrEmpty(version) || !(Field(p,"capabilities") is Map) ||
                    !(Field(client,"name") is string) || !(Field(client,"version") is string)) return invalid;
                initialized = true;
                return Result(id, new { protocolVersion = Array.IndexOf(Versions, version) > 0 ? version : Versions[1],
                    capabilities = Capabilities, serverInfo = Info });
            }
            // Some clients probe for resources even though we advertise only tools.
            if (method != "tools/list" && method != "tools/call" &&
                method != "resources/list" && method != "resources/templates/list")
                return Error(id, -32601, "Method not found");
            if (!modern && !ready) return Error(id, -32002, "Not initialized");
            var result = new Map();
            if (modern)
            {
                result["resultType"] = "complete";
                if (method != "tools/call")
                {
                    result["ttlMs"] = MetadataTtlMs;
                    result["cacheScope"] = MetadataScope;
                }
            }
            if (method == "resources/list") result["resources"] = new object[0];
            else if (method == "resources/templates/list") result["resourceTemplates"] = new object[0];
            else if (method == "tools/list") result["tools"] = new[] { Definition };
            else
            {
                if (Field(p, "name") as string != Tool) return Error(id, -32602, "Unknown tool");
                var args = Field(p, "arguments") as Map;
                if (args == null || args.Count != 3 || !(Field(args,"source") is string) ||
                    !(Field(args,"session") is string) || !(Field(args,"status") is string)) return invalid;
                bool sent;
                try { sent = AgentProtocol.TryReport((string)args["source"], (string)args["session"], (string)args["status"]); }
                catch (Exception) { return Error(id, -32603, "Internal error"); }
                result["isError"] = !sent;
                result["content"] = new[] { new { type = "text", text = sent
                    ? "Sent to the local pipe. User visibility is unknown." : "Invalid fields or no local receiver." } };
            }
            return Result(id, result);
        }
    }
}
