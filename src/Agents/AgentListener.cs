using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading.Tasks;

internal enum AgentPhase : byte { Working, Permission, Finished, Interrupted, Failed }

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
// cross this boundary. No free-form messages, commands or approval responses.
internal sealed class AgentListener : IDisposable
{
    internal static readonly string PipeName;
    private readonly Action<AgentSignal> receive;
    private NamedPipeServerStream pipe;
    private Task loop;
    private volatile bool stopped;

    static AgentListener()
    {
        // Test drivers and their child processes use an isolated channel.
        Guid channel;
        var suffix = Guid.TryParseExact(Environment.GetEnvironmentVariable("PET_AGENT_TEST_CHANNEL"), "N", out channel)
            ? ".test." + channel.ToString("N") : "";
        using (var identity = WindowsIdentity.GetCurrent())
        using (var process = Process.GetCurrentProcess())
            PipeName = "DesktopPetTimer.Status.v2." + identity.User.Value + "." + process.SessionId + suffix;
    }

    internal AgentListener(Action<AgentSignal> receive) { this.receive = receive; }

    internal void Start()
    {
        if (stopped || loop != null) throw new InvalidOperationException();
        var acl = new PipeSecurity();
        acl.SetAccessRuleProtection(true, false);
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl, AccessControlType.Deny));
        using (var identity = WindowsIdentity.GetCurrent())
            acl.AddAccessRule(new PipeAccessRule(identity.User, PipeAccessRights.FullControl, AccessControlType.Allow));
        pipe = new NamedPipeServerStream(PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Message,
            PipeOptions.Asynchronous, 512, 512, acl);
        // Arm ConnectNamedPipe before returning. A short-lived sender can
        // otherwise connect and close before a worker has started listening.
        loop = ListenAsync();
    }

    private async Task<int> ReadBounded(byte[] buffer)
    {
        var read = pipe.ReadAsync(buffer, 0, buffer.Length);
        if (!read.IsCompleted && await Task.WhenAny(read, Task.Delay(500)).ConfigureAwait(false) != read)
            pipe.Disconnect();
        return await read.ConfigureAwait(false);
    }

    private async Task ListenAsync()
    {
        var frame = new byte[AgentProtocol.FrameSize + 1];
        while (!stopped)
        {
            bool retry = false;
            try
            {
                await pipe.WaitForConnectionAsync().ConfigureAwait(false);
                int count = await ReadBounded(frame).ConfigureAwait(false);
                var signal = AgentProtocol.Decode(frame, count);
                if (!stopped && signal != null && pipe.IsMessageComplete)
                {
                    receive(signal);
                    // Acknowledge ingestion only. Wait for the client to close
                    // so Disconnect cannot discard an unread acknowledgement.
                    await pipe.WriteAsync(new byte[] { 1 }, 0, 1).ConfigureAwait(false);
                    await ReadBounded(frame).ConfigureAwait(false);
                }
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
