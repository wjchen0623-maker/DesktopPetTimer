using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading.Tasks;

internal enum AgentPhase : byte { Working, Permission, Finished, Interrupted }

internal sealed class AgentSignal
{
    internal readonly string Source, Session;
    internal readonly AgentPhase Phase;

    internal AgentSignal(string source, string session, AgentPhase phase)
    {
        Source = source;
        Session = session;
        Phase = phase;
    }
}

// One local Windows login, one listener. Only a fixed-size status message can
// cross this boundary. No text, commands, or approval responses on this pipe.
internal sealed class AgentListener : IDisposable
{
    internal const int FrameSize = 18;
    internal static readonly string PipeName;
    private readonly Action<AgentSignal> receive;
    private NamedPipeServerStream pipe;
    private volatile bool stopped;

    static AgentListener()
    {
        // Test drivers and their child processes use an isolated channel.
        Guid channel;
        var suffix = Guid.TryParseExact(Environment.GetEnvironmentVariable("PET_AGENT_TEST_CHANNEL"), "N", out channel)
            ? ".test." + channel.ToString("N") : "";
        using (var identity = WindowsIdentity.GetCurrent())
        using (var process = Process.GetCurrentProcess())
            PipeName = "DesktopPetTimer.Status.v1." + identity.User.Value + "." + process.SessionId + suffix;
    }

    internal AgentListener(Action<AgentSignal> receive) { this.receive = receive; }

    internal void Start()
    {
        if (stopped || pipe != null) throw new InvalidOperationException();
        var acl = new PipeSecurity();
        acl.SetAccessRuleProtection(true, false);
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl, AccessControlType.Deny));
        using (var identity = WindowsIdentity.GetCurrent())
            acl.AddAccessRule(new PipeAccessRule(identity.User, PipeAccessRights.FullControl, AccessControlType.Allow));
        pipe = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Message,
            PipeOptions.Asynchronous, 512, 0, acl);
        Task.Run((Func<Task>)ListenAsync);
    }

    private async Task ListenAsync()
    {
        var frame = new byte[FrameSize + 1];
        while (!stopped)
        {
            bool retry = false;
            try
            {
                await pipe.WaitForConnectionAsync().ConfigureAwait(false);
                var read = pipe.ReadAsync(frame, 0, frame.Length);
                if (!read.IsCompleted && await Task.WhenAny(read, Task.Delay(500)).ConfigureAwait(false) != read)
                {
                    // Disconnect a stalled writer before accepting another event.
                    pipe.Disconnect();
                    try { await read.ConfigureAwait(false); } catch (IOException) { }
                    continue;
                }
                int count = await read.ConfigureAwait(false);
                if (!stopped && count == FrameSize && pipe.IsMessageComplete &&
                    frame[0] <= 1 && frame[1] <= (byte)AgentPhase.Interrupted)
                    receive(new AgentSignal(frame[0] == 0 ? "Codex" : "Qoder",
                        BitConverter.ToString(frame, 2, 16).Replace("-", ""), (AgentPhase)frame[1]));
            }
            catch (ObjectDisposedException) { return; }
            catch (IOException) { }
            catch (OperationCanceledException) { }
            catch (InvalidOperationException) { retry = true; }
            finally
            {
                try { if (!stopped) pipe.Disconnect(); }
                catch (IOException) { }
                catch (InvalidOperationException) { }
            }
            if (retry && !stopped) await Task.Delay(100).ConfigureAwait(false);
        }
    }

    public void Dispose()
    {
        stopped = true;
        if (pipe != null) pipe.Dispose();
    }
}
