using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

// A short-lived entry point in the existing EXE. Never initialize WPF, touch
// chat settings, print hook output, or tell a host how to decide permissions.
internal static class AgentHook
{
    private const int MaxInput = 512 * 1024;
    private static readonly Dictionary<string, AgentPhase> Events = new Dictionary<string, AgentPhase>
    {
        { "UserPromptSubmit", AgentPhase.Working },
        { "PermissionRequest", AgentPhase.Permission },
        { "Stop", AgentPhase.Finished },
        { "Interrupt", AgentPhase.Interrupted }
    };

    internal static bool TryHandle(string[] args)
    {
        if (args.Length == 0 || args[0] != "--agent-hook") return false;
        if (args.Length == 2 && (args[1] == "Codex" || args[1] == "Qoder"))
        {
            // A missing EOF or an unavailable receiver must not hold up the agent.
            try { Task.Run(() => Forward(args[1], Console.OpenStandardInput())).Wait(900); }
            catch (AggregateException) { }
        }
        return true;
    }

    internal static string Configuration(string source)
    {
        if (source != "Codex" && source != "Qoder") throw new ArgumentException("source");
        var path = Assembly.GetExecutingAssembly().Location.Replace('\\', '/');
        if (path.IndexOfAny(new[] { '%', '!', '$', (char)96 }) >= 0)
            throw new InvalidOperationException("请使用路径中不含 %、!、$ 或反引号的安装目录。");
        var command = "\"" + path + "\" --agent-hook " + source;
        var events = new Dictionary<string, object>();
        foreach (var pair in Events)
        {
            if (source == "Qoder" && pair.Value == AgentPhase.Interrupted) continue;
            events.Add(pair.Key, new[] { new { hooks = new[] { new { type = "command", command, timeout = 3 } } } });
        }
        return new JavaScriptSerializer().Serialize(new { hooks = events });
    }

    internal static byte[] Frame(string source, Stream input)
    {
        if (source != "Codex" && source != "Qoder") return null;
        string json;
        using (var buffer = new MemoryStream())
        {
            var block = new byte[4096];
            int count;
            while ((count = input.Read(block, 0, block.Length)) > 0)
            {
                if (buffer.Length + count > MaxInput) return null;
                buffer.Write(block, 0, count);
            }
            json = new UTF8Encoding(false, true).GetString(buffer.GetBuffer(), 0, (int)buffer.Length).TrimStart('\uFEFF');
        }
        var data = new JavaScriptSerializer { MaxJsonLength = MaxInput, RecursionLimit = 32 }
            .DeserializeObject(json) as Dictionary<string, object>;
        object eventName, session, subagent;
        AgentPhase phase;
        if (data == null || !data.TryGetValue("hook_event_name", out eventName) || !(eventName is string) ||
            !Events.TryGetValue((string)eventName, out phase) ||
            !data.TryGetValue("session_id", out session) || string.IsNullOrWhiteSpace(session as string) ||
            ((string)session).Length > 256 ||
            (data.TryGetValue("agent_id", out subagent) && !string.IsNullOrEmpty(subagent as string)) ||
            (source == "Qoder" && phase == AgentPhase.Interrupted)) return null;

        var frame = new byte[AgentListener.FrameSize];
        frame[0] = source == "Codex" ? (byte)0 : (byte)1;
        frame[1] = (byte)phase;
        using (var sha = SHA256.Create())
            Buffer.BlockCopy(sha.ComputeHash(Encoding.UTF8.GetBytes(source + ":" + session)), 0, frame, 2, 16);
        return frame;
    }

    internal static void Forward(string source, Stream input)
    {
        var frame = Frame(source, input);
        if (frame == null) return;
        using (var pipe = new NamedPipeClientStream(".", AgentListener.PipeName, PipeDirection.Out,
            PipeOptions.None, TokenImpersonationLevel.Anonymous))
        {
            pipe.Connect(120);
            pipe.Write(frame, 0, frame.Length);
        }
    }
}
