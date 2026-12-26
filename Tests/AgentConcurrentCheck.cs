using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Map = System.Collections.Generic.Dictionary<string, object>;

// Two independent stdio bridges feed a WPF receiver on the private test desktop.
internal static class AgentConcurrentCheck
{
    const BindingFlags Fields = BindingFlags.NonPublic | BindingFlags.Instance;
    const string Channel = "PET_AGENT_TEST_CHANNEL";
    static object Get(object target, string field) { return target.GetType().GetField(field, Fields).GetValue(target); }
    static void Require(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException(label);
        Console.WriteLine("PASS " + label);
    }

    sealed class Bridge : IDisposable
    {
        readonly JavaScriptSerializer json = new JavaScriptSerializer();
        readonly Process child;
        int seq;

        internal Bridge()
        {
            var start = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--agent-mcp") {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            child = Process.Start(start);
        }

        Map Request(string method, object args)
        {
            int id = ++seq;
            child.StandardInput.WriteLine(json.Serialize(new { jsonrpc = "2.0", method, id, @params = args }));
            var read = child.StandardOutput.ReadLineAsync();
            if (!read.Wait(5000) || read.Result == null) throw new Exception("No MCP response");
            var reply = (Map)json.DeserializeObject(read.Result);
            if ((int)reply["id"] != id || reply.ContainsKey("error")) throw new Exception("Unexpected MCP response");
            return (Map)reply["result"];
        }

        internal void Initialize()
        {
            Request("initialize", new { protocolVersion = "2025-11-25", capabilities = new { },
                clientInfo = new { name = "batch-probe", version = "1" } });
            child.StandardInput.WriteLine(@"{""jsonrpc"":""2.0"",""method"":""notifications/initialized""}");
        }

        internal void Send(string session, string status, string source = "BatchLab")
        {
            var result = Request("tools/call", new { name = "report_agent_status", arguments = new { source, session, status } });
            if ((bool)result["isError"]) throw new Exception("No pipe acknowledgement for " + status);
        }

        public void Dispose()
        {
            child.StandardInput.Close();
            if (!child.WaitForExit(3000)) child.Kill();
            child.Dispose();
        }
    }

    // A pipe acknowledgement follows dispatch. Process the queued events before negative assertions.
    static void Drain()
    {
        var marker = Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate {}));
        CheckRunner.Until(() => marker.Status == DispatcherOperationStatus.Completed, "Pending status callbacks");
    }

    static object Update(PetWindow pet, string session, string source = "BatchLab")
    {
        var frame = AgentProtocol.Frame(source, session, "working");
        string key = source + "|" + AgentProtocol.Decode(frame, frame.Length).Session;
        return ((IDictionary)Get(pet, "agentUpdates"))[key];
    }

    static void Run(PetWindow pet)
    {
        const string A = "session-A/build", B = "session-B/build";
        var status = (MenuItem)Get(pet, "agentStatus");
        var summary = (MenuItem)Get(pet, "agentSummary");
        var toggle = (MenuItem)Get(pet, "agentToggle");
        toggle.IsChecked = true;
        toggle.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Require(Get(pet, "agentListener") != null, "Test receiver listening");
        using (var first = new Bridge())
        using (var second = new Bridge())
        {
            first.Initialize();
            second.Initialize();
            Task.WaitAll(Task.Run(() => first.Send(A, "working")), Task.Run(() => second.Send(B, "working")));
            Drain();
            Require(summary.Header.ToString().Contains("工作中 2") && Update(pet, A) != null &&
                Update(pet, B) != null && Update(pet, A) != Update(pet, B),
                "Concurrent same-name jobs have independent session records");
            second.Send(B, "permission");
            first.Send(A, "interrupted");
            Drain();
            Require(summary.Header.ToString().Contains("工作中 0 · 待授权 1") &&
                status.Header.ToString().Contains("本轮中断"), "Cancel A while B awaits permission");
            var cancelled = Update(pet, A);
            Task.WaitAll(Task.Run(() => first.Send(A, "finished")), Task.Run(() => second.Send(A, "finished")));
            Drain();
            Require(Update(pet, A) == cancelled && status.Header.ToString().Contains("本轮中断"),
                "Late duplicate finishes do not overwrite cancellation");
            CheckRunner.Until(() => Get(pet,"agentShowing") != null &&
                ((AgentSignal)Get(pet,"agentShowing")).Phase == AgentPhase.Permission,
                "B lost its permission cue", 6000);
            var waiting = (AgentSignal)Get(pet,"agentShowing");
            var frame = AgentProtocol.Frame("BatchLab", B, "permission");
            Require(waiting.Session == AgentProtocol.Decode(frame, frame.Length).Session,
                "The visible permission cue still belongs to B");
            second.Send(B, "finished");
            Drain();
            var finished = Update(pet, B);
            Require(summary.Visibility == Visibility.Collapsed && status.Header.ToString().Contains("本轮结束"),
                "Only B ends normally");
            // Age this in-memory fixture beyond the ordinary ten-second debounce, never the system clock.
            finished.GetType().GetField("Time", Fields).SetValue(finished, DateTime.UtcNow.AddSeconds(-15));
            second.Send(B, "finished");
            Drain();
            Require(Update(pet, B) == finished, "Delayed duplicate does not refresh the finished record");
            first.Send(A, "working");
            second.Send(A, "working", "OtherLab");
            Drain();
            Require(summary.Header.ToString().Contains("工作中 2") && Update(pet, A, "OtherLab") != null,
                "New work reopens A; same task key in another source stays independent");
            first.Send(A, "failed");
            first.Send(A, "finished");
            Drain();
            Require(status.Header.ToString().Contains("执行失败") && summary.Header.ToString().Contains("工作中 1"),
                "Generic cleanup cannot mask failure or close another source");
            first.Send(A, "working");
            first.Send(A, "finished");
            Drain();
            Require((AgentPhase)Get(Update(pet, A), "Phase") == AgentPhase.Finished &&
                summary.Header.ToString().Contains("工作中 1"), "Next round can finish normally");
            var prior = Update(pet, A);
            prior.GetType().GetField("Time", Fields).SetValue(prior, DateTime.UtcNow.AddMinutes(-31));
            first.Send(A, "finished");
            Drain();
            Require(Update(pet, A) != prior, "Expired history does not suppress a standalone finish");
        }
    }

    [STAThread] static void Main(string[] args)
    {
        if (args.Length == 0) Environment.SetEnvironmentVariable(Channel, Guid.NewGuid().ToString("N"));
        Guid id;
        if (!Guid.TryParseExact(Environment.GetEnvironmentVariable(Channel), "N", out id) ||
            !AgentListener.PipeName.EndsWith(".test." + id.ToString("N"), StringComparison.Ordinal))
            throw new Exception("Refusing a non-test pipe");
        if (AgentHook.TryHandle(args)) return;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            var dir = Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "concurrent"));
            var pet = new PetWindow(Path.Combine(dir.FullName, "prefs.txt"));
            pet.Show();
            CheckRunner.Until(() => pet.IsLoaded && pet.IsVisible, "Test pet unavailable");
            Run(pet);
            pet.Close();
        }
        finally { app.Shutdown(); }
    }
}
