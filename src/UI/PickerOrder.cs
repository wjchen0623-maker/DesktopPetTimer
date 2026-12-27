using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;

// Reorder by stable IDs, never by the translated name or the position in a pack.
internal sealed class PickerOrder
{
    private readonly ChatStorage storage;
    private readonly string file;
    private readonly PetCharacterPack role;

    internal PickerOrder(ChatStorage storage, PetCharacterPack role = null)
    {
        this.storage = storage;
        this.role = role;
        file = role == null ? "sidebar-role-order.json" :
            Path.Combine("characters", "role-" + role.id, "pose-order.json");
    }

    internal PickerOrder ForPoses(PetCharacterPack pack) { return new PickerOrder(storage, pack); }
    internal string[] Load() { return storage.Read<string[]>(file) ?? new string[0]; }

    private void Save(List<string> ids)
    {
        // Only one style is visible. Keep the order of the others and discard retired IDs.
        if (role != null)
        {
            var other = new HashSet<string>(role.Appearances.Select(p => p.Id));
            other.ExceptWith(ids);
            foreach (string id in Load()) if (other.Remove(id)) ids.Add(id);
        }
        storage.Write(file, ChatStorage.Json().Serialize(ids));
    }

    internal void Restore<T>(ObservableCollection<T> items, Func<T,string> key)
    {
        var available = items.ToDictionary(key);
        int next = 0;
        foreach (string id in Load())
        {
            T role;
            if (id == null || !available.TryGetValue(id, out role)) continue;
            int index = items.IndexOf(role);
            if (index != next) items.Move(index, next);
            available.Remove(id);
            next++;
        }
    }

    internal bool Move<T>(ObservableCollection<T> items, Func<T,string> key, int from, int to, Window owner)
    {
        if (from < 0 || to < 0 || from == to || from >= items.Count || to >= items.Count) return false;
        var ids = items.Select(key).ToList();
        var id = ids[from];
        ids.RemoveAt(from);
        ids.Insert(to, id);
        try { Save(ids); }
        catch (Exception error)
        {
            if (!(error is IOException || error is UnauthorizedAccessException)) throw;
            DialogTheme.Message(owner, "保存排序", "未能保存顺序，请检查本地数据目录的写入权限。");
            return false;
        }
        items.Move(from, to);
        return true;
    }
}
