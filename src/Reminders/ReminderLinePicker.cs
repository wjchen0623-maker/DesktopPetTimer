using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

/// <summary>各角色、场景独立轮换。反复绘制、切回原卡、重新检查聊天邀请都沿用同一选择。</summary>
internal sealed class ReminderLinePicker
{
    private sealed class Rotation
    {
        internal int Next;
        internal readonly Dictionary<Tuple<string, long>, int> Seen = new Dictionary<Tuple<string, long>, int>();
        internal readonly Queue<Tuple<string, long>> Order = new Queue<Tuple<string, long>>();
    }

    private readonly ConditionalWeakTable<ReminderVoice, Dictionary<string, Rotation>> roles =
        new ConditionalWeakTable<ReminderVoice, Dictionary<string, Rotation>>();

    internal string Pick(ReminderVoice role, string scene, string id, long ticks, string[] lines)
    {
        if (lines.Length == 1) return lines[0];
        var scenes = roles.GetOrCreateValue(role);
        Rotation state;
        if (!scenes.TryGetValue(scene, out state)) scenes[scene] = state = new Rotation();
        var key = Tuple.Create(id, ticks);
        int index;
        if (!state.Seen.TryGetValue(key, out index))
        {
            index = state.Next;
            state.Next = (index + 1) % lines.Length;
            state.Seen.Add(key, index);
            state.Order.Enqueue(key);
            if (state.Order.Count > 2 * ReminderStore.MaxEvents) state.Seen.Remove(state.Order.Dequeue());
        }
        return lines[index];
    }
}
