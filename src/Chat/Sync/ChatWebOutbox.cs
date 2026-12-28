using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

internal sealed class ChatWebRequest
{
    public int Version { get; set; }
    public string Id { get; set; }
    public string CharacterId { get; set; }
    public string ConversationId { get; set; }
    public string Text { get; set; }
    public string CreatedUtc { get; set; }
    public string Assistant { get; set; }
    public string RepliedUtc { get; set; }

    internal bool Completed
    {
        get
        {
            DateTimeOffset sent, replied;
            return Version == 2 && !string.IsNullOrWhiteSpace(Assistant) && Assistant.Length <= 16000 &&
                DateTimeOffset.TryParse(CreatedUtc, out sent) && DateTimeOffset.TryParse(RepliedUtc, out replied) && replied >= sent;
        }
    }
}

internal static class ChatWebOutbox
{
    internal static IList<ChatWebRequest> Pending(string directory, string characterId, string conversationId, IEnumerable<ChatTurn> history, IEnumerable<string> deleted)
    {
        var result = new List<ChatWebRequest>();
        string folder = Path.Combine(directory, "web-outbox");
        if (!Directory.Exists(folder)) return result;
        var processed = new HashSet<string>(history.Select(turn => turn.Id).Concat(deleted), StringComparer.Ordinal);
        foreach (string path in Directory.EnumerateFiles(folder, "*.json"))
        {
            string id = Path.GetFileNameWithoutExtension(path);
            if (!ChatBackupArchive.IsId(id) || processed.Contains(id) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0 || new FileInfo(path).Length > 128 * 1024) continue;
            ChatWebRequest request;
            try { request = ChatStorage.Json().Deserialize<ChatWebRequest>(File.ReadAllText(path)); }
            catch (ArgumentException) { continue; }
            catch (InvalidOperationException) { continue; }
            if (request == null || (request.Version != 1 && !request.Completed) || request.Id != id || request.CharacterId != characterId || request.ConversationId != conversationId ||
                string.IsNullOrWhiteSpace(request.Text) || request.Text.Length > 4000) continue;
            result.Add(request);
        }
        return result.OrderBy(request => request.CreatedUtc, StringComparer.Ordinal).ThenBy(request => request.Id, StringComparer.Ordinal).ToList();
    }

    internal static FileStream Lock(string directory, string requestId)
    {
        if (!ChatBackupArchive.IsId(requestId)) throw new ArgumentException("Invalid request ID");
        return new FileStream(Path.Combine(directory, "web-outbox", requestId + ".lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
    }
}
