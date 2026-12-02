using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

internal static class ChatStorageMigration
{
    private static readonly string[] RoleFiles =
    {
        "history.json", "draft.json", "draft.txt", "title.json", "conversation-settings.json", "sync-state.json",
        "default-transfer-id.json", "active-conversation.json", "shared-memory.json", "chat-backup.lock"
    };
    private static readonly string[] RoleFolders = { "conversations", "stickers" };

    internal static void MoveLegacySparxie(string root, string target)
    {
        if (!LegacyEntries(root).Any()) return;
        string roles = Path.GetDirectoryName(target);
        Directory.CreateDirectory(roles);
        using (var migration = new FileStream(Path.Combine(roles, ".sparxie-migration.lock"), FileMode.OpenOrCreate,
            FileAccess.Write, FileShare.None, 4096, FileOptions.DeleteOnClose))
        {
            string backupLock = Path.Combine(root, "chat-backup.lock");
            using (var backup = File.Exists(backupLock) ? new FileStream(backupLock, FileMode.Open, FileAccess.ReadWrite, FileShare.Delete) : null)
            {
                var entries = LegacyEntries(root).ToList();
                foreach (string source in entries)
                {
                    string destination = Path.Combine(target, Path.GetFileName(source));
                    if (File.Exists(destination) || Directory.Exists(destination))
                        throw new ChatException("火花的新旧聊天目录里存在同名数据。请保留两份文件，处理冲突后再打开火花聊天。");
                }
                if (entries.Count == 0) return;
                Directory.CreateDirectory(target);
                // Each rename preserves the original bytes. A retry resumes with the entries still at the old location.
                foreach (string source in entries.OrderBy(path => string.Equals(path, backupLock, StringComparison.OrdinalIgnoreCase)))
                {
                    string destination = Path.Combine(target, Path.GetFileName(source));
                    if (Directory.Exists(source)) Directory.Move(source, destination);
                    else File.Move(source, destination);
                }
            }
        }
    }

    // Preserve existing global values. For split layouts, import the most recently saved
    // copy of each preference independently. The encrypted password stays encrypted.
    internal static void RestoreSharedSyncSetting(string root, string name)
    {
        string target = Path.Combine(root, name);
        string roles = Path.Combine(root, "characters");
        if (File.Exists(target) || !Directory.Exists(roles)) return;
        var source = Directory.EnumerateDirectories(roles, "role-*")
            .Select(folder => new FileInfo(Path.Combine(folder, name))).Where(file => file.Exists)
            .OrderByDescending(file => file.LastWriteTimeUtc).ThenBy(file => file.FullName, StringComparer.Ordinal)
            .FirstOrDefault();
        if (source == null) return;
        string pending = Path.Combine(root, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.Copy(source.FullName, pending);
            try { File.Move(pending, target); }
            catch (IOException) { if (!File.Exists(target)) throw; }
        }
        finally { if (File.Exists(pending)) File.Delete(pending); }
    }

    private static IEnumerable<string> LegacyEntries(string root)
    {
        if (!Directory.Exists(root)) yield break;
        foreach (string name in RoleFolders)
        {
            string folder = Path.Combine(root, name);
            if (Directory.Exists(folder)) yield return folder;
        }
        foreach (string file in Directory.EnumerateFiles(root))
        {
            string name = Path.GetFileName(file);
            if (RoleFiles.Any(roleFile => string.Equals(name, roleFile, StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith(roleFile + ".unreadable-", StringComparison.OrdinalIgnoreCase)))
                yield return file;
        }
    }
}
