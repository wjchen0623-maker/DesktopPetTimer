using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Linq;

internal sealed partial class PetWindow
{
    private readonly Dictionary<string, string> selectedEffects = new Dictionary<string, string>(StringComparer.Ordinal);
    private readonly Dictionary<string, string> lastLooks = new Dictionary<string, string>(StringComparer.Ordinal);
    private static readonly string[] legacyEffects = { "glow", "cards", "rabbits", "stars" };
    private int reminderVisibleCount = ReminderDialog.DefaultVisibleCount;
    private void LoadPreferences()
    {
        try
        {
            if (!File.Exists(preferencesPath)) return;
            string[] values = File.ReadAllLines(preferencesPath);
            bool parsed;
            if (values.Length > 0 && bool.TryParse(values[0], out parsed)) alwaysOnTop = parsed;
            if (values.Length > 1 && bool.TryParse(values[1], out parsed)) playSound = parsed;
            if (values.Length > 2) appearance = characters.Find(values[2]);
            int effectValue;
            // 新版按角色保存，旧数字槽的占位 0 并不代表用户选过固定特效。
            if (values.Length <= 14 && values.Length > 3 && int.TryParse(values[3], out effectValue) &&
                effectValue >= 0 && effectValue < legacyEffects.Length)
                selectedEffects["sparxie"] = legacyEffects[effectValue];
            if (values.Length > 14) ReadRoleChoices(values[14], selectedEffects);
            if (values.Length > 15) ReadRoleChoices(values[15], lastLooks);
            int hold;
            if (values.Length > 16 && int.TryParse(values[16], out hold) && hold >= 0 && hold <= 2)
                alertHoldSeconds = hold;
            int size;
            if (values.Length > 4 && int.TryParse(values[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out size))
                scalePercent = PetScale.Normalize(size);
            if (values.Length > 5 && bool.TryParse(values[5], out parsed)) wheelScalingEnabled = parsed;
            int defaultSeconds;
            if (values.Length > 6 && int.TryParse(values[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out defaultSeconds) &&
                defaultSeconds >= 0 && defaultSeconds <= 359999)
                defaultDuration = TimeSpan.FromSeconds(defaultSeconds);
            if (values.Length > 7 && bool.TryParse(values[7], out parsed)) idleAnimationEnabled = parsed;
            int minimum, maximum;
            if (values.Length > 9 && int.TryParse(values[8], NumberStyles.Integer, CultureInfo.InvariantCulture, out minimum) &&
                int.TryParse(values[9], NumberStyles.Integer, CultureInfo.InvariantCulture, out maximum) &&
                PetIdleAnimator.IsValidInterval(minimum, maximum))
            { idleMinimumMinutes = minimum; idleMaximumMinutes = maximum; }
            if (values.Length > 11) disabledIdleActions.UnionWith(values[11].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries));
            int visibleCount;
            if (values.Length > 13 && int.TryParse(values[13], out visibleCount) &&
                visibleCount >= 0 && visibleCount <= ReminderDialog.MaxVisibleCount) reminderVisibleCount = visibleCount;
            if (values.Length > 12 && bool.TryParse(values[12],out parsed)) startupEntrance = parsed;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static void ReadRoleChoices(string value, Dictionary<string, string> choices)
    {
        foreach (string entry in value.Split(','))
        {
            string[] pair = entry.Split('=');
            if (pair.Length == 2 && pair[0].Length > 0 && pair[1].Length > 0)
                choices[pair[0]] = pair[1];
        }
    }

    private static string WriteRoleChoices(Dictionary<string, string> choices)
    {
        return string.Join(",", choices.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + "=" + x.Value));
    }

    private PetAppearance RememberedLook(PetCharacterPack role)
    {
        string id;
        if (lastLooks.TryGetValue(role.id, out id))
        {
            var pose = role.Appearances.FirstOrDefault(p => p.Id == id || "pack:" + role.id + "/" + p.Id == id);
            if (pose != null) return pose;
        }
        return role.Appearances[0];
    }

    private bool SetDefaultDuration(TimeSpan duration)
    {
        TimeSpan previous = defaultDuration;
        defaultDuration = duration;
        if (SavePreferences()) return true;
        defaultDuration = previous;
        return false;
    }

    private bool SavePreferences()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(preferencesPath));
            string legacy;
            selectedEffects.TryGetValue("sparxie", out legacy);
            File.WriteAllLines(preferencesPath, new[] { alwaysOnTop.ToString(), playSound.ToString(), appearance.Id,
                Math.Max(0, Array.IndexOf(legacyEffects, legacy)).ToString(CultureInfo.InvariantCulture), scalePercent.ToString(CultureInfo.InvariantCulture), wheelScalingEnabled.ToString(),
                ((int)defaultDuration.TotalSeconds).ToString(CultureInfo.InvariantCulture), idleAnimationEnabled.ToString(),
                idleMinimumMinutes.ToString(CultureInfo.InvariantCulture), idleMaximumMinutes.ToString(CultureInfo.InvariantCulture),
                // Keep the retired expansion flag slot so older preferences and role choices stay aligned.
                bool.FalseString, string.Join(",", disabledIdleActions.OrderBy(id => id, StringComparer.Ordinal)), startupEntrance.ToString(),
                reminderVisibleCount.ToString(CultureInfo.InvariantCulture),
                WriteRoleChoices(selectedEffects), WriteRoleChoices(lastLooks), alertHoldSeconds.ToString(CultureInfo.InvariantCulture) });
            return true;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return false;
    }

    private bool SetAlertHoldSeconds(int seconds)
    {
        int previous = alertHoldSeconds;
        alertHoldSeconds = seconds;
        if (SavePreferences()) return true;
        alertHoldSeconds = previous;
        return false;
    }

    private bool SetReminderVisibleCount(int count)
    {
        int previous = reminderVisibleCount;
        reminderVisibleCount = count;
        if (SavePreferences()) return true;
        reminderVisibleCount = previous;
        return false;
    }
}
