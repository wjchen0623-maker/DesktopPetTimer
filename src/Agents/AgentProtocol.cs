using System;
using System.IO;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;

// Common boundary for host-specific hooks, simple JSON events, and MCP.
// Fixed frame: phase, name byte count, opaque session (16 bytes), UTF-8 source.
internal static class AgentProtocol
{
    internal const int FrameSize = 18 + 72;
    private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
    private static readonly Regex SafeName = new Regex(@"\A[a-zA-Z0-9\u3400-\u9fff][a-zA-Z0-9\u3400-\u9fff ._-]{0,23}\z");

    internal static byte[] Frame(string source, string session, string status)
    {
        AgentPhase phase;
        switch (status)
        {
            case "working": phase = AgentPhase.Working; break;
            case "permission": phase = AgentPhase.Permission; break;
            case "finished": phase = AgentPhase.Finished; break;
            case "interrupted": phase = AgentPhase.Interrupted; break;
            case "failed": phase = AgentPhase.Failed; break;
            default: return null;
        }
        return Encode(source, session, phase);
    }

    internal static byte[] Encode(string source, string session, AgentPhase phase)
    {
        if (string.IsNullOrEmpty(source) || !SafeName.IsMatch(source) || source.EndsWith(" ", StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(session) || session.Length > 256) return null;
        var frame = new byte[FrameSize];
        frame[0] = (byte)phase;
        frame[1] = (byte)Utf8.GetBytes(source, 0, source.Length, frame, 18);
        using (var sha = SHA256.Create())
            Buffer.BlockCopy(sha.ComputeHash(Encoding.UTF8.GetBytes(source + ":" + session)), 0, frame, 2, 16);
        return frame;
    }

    internal static AgentSignal Decode(byte[] frame, int count)
    {
        if (count != FrameSize || frame[0] > (byte)AgentPhase.Failed || frame[1] > FrameSize - 18) return null;
        string name;
        try { name = Utf8.GetString(frame, 18, frame[1]); }
        catch (DecoderFallbackException) { return null; }
        if (!SafeName.IsMatch(name) || name.EndsWith(" ", StringComparison.Ordinal)) return null;
        return new AgentSignal(name, BitConverter.ToString(frame, 2, 16).Replace("-", ""), (AgentPhase)frame[0]);
    }

    internal static bool TryReport(string source, string session, string status)
    {
        return Send(Frame(source, session, status));
    }

    internal static bool Send(byte[] frame)
    {
        if (frame == null) return false;
        try
        {
            using (var pipe = new NamedPipeClientStream(".", AgentListener.PipeName, PipeDirection.InOut,
                PipeOptions.Asynchronous, TokenImpersonationLevel.Anonymous))
            {
                pipe.Connect(200);
                pipe.Write(frame, 0, frame.Length);
                var ack = new byte[1];
                var read = pipe.ReadAsync(ack, 0, 1);
                return read.Wait(350) && read.Result == 1 && ack[0] == 1;
            }
        }
        catch (IOException) { return false; }
        catch (TimeoutException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
        catch (AggregateException) { return false; }
    }
}
