using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

internal sealed class ChatGroupTurn
{
    public string CharacterId { get; set; }
    public string Name { get; set; }
    public string Text { get; set; }
    public string TimeUtc { get; set; }
}

internal sealed class ChatGroupRecord
{
    public string Id { get; set; }
    public string Prompt { get; set; }
    public List<ChatGroupTurn> Turns { get; set; }
}

internal sealed class ChatGroupService
{
    private readonly ChatStorage shared;

    internal ChatGroupService(ChatStorage shared) { this.shared = shared; }

    internal async Task<ChatGroupRecord> RunAsync(ChatCharacter first, ChatCharacter second, string prompt,
        Func<ChatCharacter, IList<ChatMessage>, CancellationToken, Task<string>> reply, Action<ChatGroupTurn> progress, CancellationToken token)
    {
        prompt = (prompt ?? "").Trim();
        if (first == null || second == null || first.Id == second.Id || prompt.Length == 0 || prompt.Length > 1000)
            throw new ChatException("请选择两位不同角色，并填写 1–1000 字的互动话题。");
        var record = new ChatGroupRecord { Id = Guid.NewGuid().ToString("N"), Prompt = prompt, Turns = new List<ChatGroupTurn>() };
        string file = Path.Combine("groups", record.Id, "history.json");
        foreach (var role in new[] { first, second })
        {
            token.ThrowIfCancellationRequested();
            var messages = new List<ChatMessage> { new ChatMessage("user", "互动话题：" + prompt) };
            foreach (var turn in record.Turns)
                messages.Add(new ChatMessage("user", ChatStorage.Json().Serialize(new { role = turn.Name, text = turn.Text })));
            string text = (await reply(role, messages, token) ?? "").Trim();
            token.ThrowIfCancellationRequested();
            if (text.Length == 0 || text.Length > 4000) throw new ChatException("角色互动返回的内容为空或过长。");
            var next = new ChatGroupTurn { CharacterId = role.Id, Name = role.Name, Text = text, TimeUtc = DateTimeOffset.UtcNow.ToString("o") };
            record.Turns.Add(next);
            shared.Write(file, ChatStorage.Json().Serialize(record));
            if (progress != null) progress(next);
        }
        return record;
    }
}
