using System;
using System.IO;

// A transport holds an exclusive update session, or must reject a stale publish.
internal interface IChatSyncTransport : IDisposable
{
    Stream OpenSnapshot();
    void Publish(Stream snapshot);
}

internal sealed class ChatSyncStaleSnapshotException : Exception { }

internal sealed class ChatFolderSyncTransport : IChatSyncTransport
{
    internal const string FileName = "sparxie-chat-sync.zip";
    private readonly string directory, path;
    private readonly FileStream lease;

    internal static string FileNameFor(string characterId)
    {
        return characterId == ChatCharacter.DefaultId ? FileName : "sparxie-chat-sync-" + characterId + ".zip";
    }

    internal ChatFolderSyncTransport(string directory, string characterId = ChatCharacter.DefaultId)
    {
        this.directory = Path.GetFullPath(directory);
        if (!Directory.Exists(this.directory)) throw new ChatException("请选择已存在、可写入的同步中转目录。");
        string fileName = FileNameFor(characterId);
        path = Path.Combine(this.directory, fileName);
        string lockName = "." + Path.GetFileNameWithoutExtension(fileName) + ".lock";
        lease = new FileStream(Path.Combine(this.directory, lockName), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
    }

    public Stream OpenSnapshot() { return File.Exists(path) ? File.OpenRead(path) : null; }

    public void Publish(Stream snapshot)
    {
        string staged = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var file = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                snapshot.CopyTo(file);
                file.Flush(true);
            }
            if (File.Exists(path)) File.Replace(staged, path, null, true);
            else File.Move(staged, path);
        }
        finally { if (File.Exists(staged)) File.Delete(staged); }
    }

    public void Dispose() { lease.Dispose(); }
}
