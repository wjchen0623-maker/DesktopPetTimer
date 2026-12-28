using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string, object>;

internal static class AgentBridgeCheck
{
    private static readonly BlockingCollection<AgentSignal> Received = new BlockingCollection<AgentSignal>();
    private static void Require(bool result, string message)
    {
        if (!result) throw new Exception(message);
        Console.WriteLine("PASS " + message);
    }

    private static string Payload(string name)
    {
        return new JavaScriptSerializer().Serialize(new {
            session_id = "session-private", hook_event_name = name,
            prompt = "private prompt", cwd = "private directory", last_assistant_message = "private answer",
            tool_input = new { command = "private command", hook_event_name = "Stop" }
        });
    }

    private static byte[] Parse(string source, string payload)
    {
        return AgentHook.Frame(source, new MemoryStream(Encoding.UTF8.GetBytes(payload)));
    }

    private static void Run(string source, string input)
    {
        var exe = Environment.GetEnvironmentVariable("PET_CHECK_AGENT_EXE") ?? Assembly.GetExecutingAssembly().Location;
        var info = new ProcessStartInfo(exe, source.StartsWith("--") ? source : "--agent-hook " + source) {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        using (var child = Process.Start(info))
        {
            if (input != null)
            {
                child.StandardInput.Write(input);
                child.StandardInput.Close();
            }
            if (!child.WaitForExit(3500) || child.ExitCode != 0 ||
                child.StandardOutput.ReadToEnd() != "" || child.StandardError.ReadToEnd() != "")
                throw new Exception("Unexpected host response");
        }
    }

    private static string ExportFromQuotedPath()
    {
        // Use the actual entry assembly path, including PowerShell's single-quote escape.
        var folder = Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "O'Brien Test"));
        var copy = Path.Combine(folder.FullName, "Desktop Pet.exe");
        File.Copy(Assembly.GetExecutingAssembly().Location, copy);
        var start = new ProcessStartInfo(copy, "--export-test-hooks") {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            StandardOutputEncoding = Encoding.UTF8, RedirectStandardError = true
        };
        using (var child = Process.Start(start))
        {
            var output = child.StandardOutput.ReadToEndAsync();
            if (!child.WaitForExit(5000) || child.ExitCode != 0 || !output.Wait(2000))
                throw new Exception("Cannot export hooks from the relocated test executable");
            return output.Result;
        }
    }

    private static void CheckCodexShell(string configuration, bool relocated)
    {
        // Launch the exported command exactly as PowerShell receives it. Calling
        // the EXE directly would miss quoting and stdin forwarding regressions.
        var config = (Map)new JavaScriptSerializer().DeserializeObject(configuration);
        var events = (Map)config["hooks"];
        var names = new[] { "UserPromptSubmit", "PermissionRequest", "Stop", "Interrupt" };
        var phases = new[] { AgentPhase.Working, AgentPhase.Permission, AgentPhase.Finished, AgentPhase.Interrupted };
        var shell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        for (int i = 0; i < names.Length; i++)
        {
            var rule = (Map)((object[])events[names[i]])[0];
            var handler = (Map)((object[])rule["hooks"])[0];
            if (relocated && !((string)handler["command"]).Contains("/O''Brien Test/Desktop Pet.exe' --agent-hook Codex"))
                throw new Exception("The exported command did not quote the relocated executable");
            var start = new ProcessStartInfo(shell, "-NoProfile -NonInteractive -Command \"" + handler["command"] + "\"") {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            using (var child = Process.Start(start))
            {
                child.StandardInput.WriteLine(Payload(names[i]));
                child.StandardInput.Close();
                AgentSignal signal;
                Require(child.WaitForExit(5000) && child.ExitCode == 0 &&
                    Received.TryTake(out signal, 2000) && signal.Phase == phases[i] && signal.Source == "Codex",
                    (relocated ? "Spaces and apostrophe" : "Standard path") +
                    " - exported PowerShell hook receives stdin: " + names[i]);
            }
        }
    }

    private static AgentSignal Receive(string source, string name, AgentPhase phase)
    {
        Run(source, Payload(name));
        AgentSignal signal;
        Require(Received.TryTake(out signal, 2500) && signal.Phase == phase &&
            signal.Source == source && signal.Session.Length == 32, source + " " + name);
        return signal;
    }

    private static void Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--export-test-hooks")
        {
            Console.Write(AgentHook.Configuration("Codex"));
            return;
        }
        if (AgentHook.TryHandle(args)) return;
        Environment.SetEnvironmentVariable("PET_AGENT_TEST_CHANNEL", Guid.NewGuid().ToString("N"));
        Require(!AgentHook.TryHandle(new[] { "--resume-until" }), "ordinary startup unaffected");
        var working = Parse("Codex", Payload("UserPromptSubmit"));
        Require(working.Length == AgentProtocol.FrameSize && working.SequenceEqual(Parse("Codex",
            Payload("UserPromptSubmit").Replace("private ", "different "))), "only status and pseudonymous id forwarded");
        Require(Parse("Codex", Payload("SubagentStop")) == null && Parse("Other\nTool", Payload("Stop")) == null &&
            Parse("Codex", Payload("Stop").Replace("session_id", "missing")) == null &&
            Parse("Codex", Payload("Stop").Replace("private prompt", new string('x', 524288))) == null,
            "unrecognized, incomplete and oversized events ignored");
        Require(AgentProtocol.Frame("自建助手", "id", "failed") != null &&
            AgentProtocol.Frame("bad|name", "id", "finished") == null &&
            AgentProtocol.Frame("ok", "id", "approve") == null &&
            Parse(null, "{\"source\":\"MyAgent\",\"session\":\"A\",\"status\":\"working\",\"command\":\"ignored\"}") == null,
            "safe custom names; no commands, extra fields or approval decisions");
        foreach (var source in new[] { "Codex", "Qoder" })
        {
            string json = AgentHook.Configuration(source);
            Require(new JavaScriptSerializer().DeserializeObject(json) != null && json.Contains("--agent-hook " + source) &&
                json.Contains("Interrupt") == (source == "Codex"), source + " hook configuration");
        }
        using (var listener = new AgentListener(Received.Add))
        {
            listener.Start();
            CheckCodexShell(AgentHook.Configuration("Codex"), false);
            CheckCodexShell(ExportFromQuotedPath(), true);
            for (int i = 0; i < 50; i++)
            {
                AgentSignal signal;
                if (!AgentProtocol.TryReport("FastClient", "round-" + i, "working") ||
                    !Received.TryTake(out signal, 500) || signal.Source != "FastClient")
                    throw new Exception("Missing acknowledged status " + i);
            }
            Require(Received.Count == 0, "50 consecutive short-lived clients acknowledged exactly once");
            Run("Codex", "{invalid");
            Run("--agent-event", "{\"source\":\"LabBot-7\",\"session\":\"job-42\",\"status\":\"working\"}");
            AgentSignal custom, nextEvent;
            Require(Received.TryTake(out custom, 2500) && custom.Source == "LabBot-7" &&
                custom.Phase == AgentPhase.Working, "unknown agent via stdin");
            Run("--agent-event LabBot-7 job-42 failed", "");
            Require(Received.TryTake(out nextEvent, 2500) && nextEvent.Phase == AgentPhase.Failed &&
                nextEvent.Session == custom.Session, "same custom task via command line");
            Receive("ThirdParty", "Stop", AgentPhase.Finished);
            var first = Receive("Codex", "UserPromptSubmit", AgentPhase.Working);
            var second = Receive("Codex", "PermissionRequest", AgentPhase.Permission);
            var other = Receive("Qoder", "UserPromptSubmit", AgentPhase.Working);
            Require(first.Session == second.Session && first.Session != other.Session, "stable separated session keys");
            Receive("Qoder", "PermissionRequest", AgentPhase.Permission);
            Receive("Qoder", "Stop", AgentPhase.Finished);
            Receive("Codex", "Stop", AgentPhase.Finished);
            Receive("Codex", "Interrupt", AgentPhase.Interrupted);
            using (var stalled = new NamedPipeClientStream(".", AgentListener.PipeName, PipeDirection.Out))
            {
                stalled.Connect(1000);
                // Recovery is observable when a new client can connect and be read.
                using (var invalid = new NamedPipeClientStream(".", AgentListener.PipeName, PipeDirection.Out))
                {
                    invalid.Connect(2500);
                    invalid.Write(new byte[AgentProtocol.FrameSize + 1], 0, AgentProtocol.FrameSize + 1);
                }
                Receive("Codex", "Stop", AgentPhase.Finished);
            }
        }
        Run("Codex", Payload("Stop"));
        Run("Codex", null);
        using (var next = new AgentListener(Received.Add))
        {
            next.Start();
            Receive("Codex", "UserPromptSubmit", AgentPhase.Working);
        }
        Require(Received.Count == 0, "bad inputs, absent listener and missing EOF safe; listener restart");
    }
}
