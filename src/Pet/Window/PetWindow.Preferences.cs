using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Threading;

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
            string[] values = ReadPreferences();
            bool parsed;
            if (values.Length > 0 && bool.TryParse(values[0], out parsed)) alwaysOnTop = parsed;
            if (values.Length > 1 && bool.TryParse(values[1], out parsed)) playSound = parsed;
            if (values.Length > 15) ReadRoleChoices(values[15], lastLooks);
            if (values.Length > 2) appearance = characters.Find(values[2], lastLooks);
            int effectValue;
            // 新版按角色保存，旧数字槽的占位 0 并不代表用户选过固定特效。
            if (values.Length <= 14 && values.Length > 3 && int.TryParse(values[3], out effectValue) &&
                effectValue >= 0 && effectValue < legacyEffects.Length)
                selectedEffects["sparxie"] = legacyEffects[effectValue];
            if (values.Length > 14) ReadRoleChoices(values[14], selectedEffects);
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
            ReadInterval(values);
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

    // An atomic replacement can complete even while another instance is loading the old file.
    private string[] ReadPreferences()
    {
        var lines = new List<string>();
        using (var stream = new FileStream(preferencesPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
        using (var reader = new StreamReader(stream))
        {
            string line;
            while ((line = reader.ReadLine()) != null) lines.Add(line);
        }
        return lines.ToArray();
    }

    private void ReadInterval(string[] values)
    {
        int minimum, maximum;
        if (values.Length <= 9 || !int.TryParse(values[8], NumberStyles.Integer, CultureInfo.InvariantCulture, out minimum) ||
            !int.TryParse(values[9], NumberStyles.Integer, CultureInfo.InvariantCulture, out maximum) ||
            !PetIdleAnimator.IsValidInterval(minimum, maximum) ||
            (idleMinimumMinutes == minimum && idleMaximumMinutes == maximum)) return;
        idleMinimumMinutes = minimum;
        idleMaximumMinutes = maximum;
        if (idleAnimator != null)
        {
            idleAnimator.Configure(idleAnimationEnabled, minimum, maximum);
            UpdateIdleChecks();
        }
    }

    private void RefreshIdleInterval()
    {
        try { if (File.Exists(preferencesPath)) ReadInterval(ReadPreferences()); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private bool SavePreferences() { return PersistPreferences(false); }

    private bool PersistPreferences(bool editingInterval)
    {
        try
        {
            using (var gate = new Mutex(false, @"Local\DesktopPetTimer.Preferences"))
            {
                try { if (!gate.WaitOne(500)) return false; }
                catch (AbandonedMutexException) { } // Ownership transferred from an interrupted writer.
                try { WritePreferences(editingInterval); }
                finally { gate.ReleaseMutex(); }
            }
            return true;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return false;
    }

    private void WritePreferences(bool editingInterval)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(preferencesPath));
        bool exists = File.Exists(preferencesPath);
        // Only an explicit interval edit may replace a newer range saved by another instance.
        if (exists && !editingInterval) ReadInterval(ReadPreferences());
        string temp = preferencesPath + ".tmp";
        try
        {
            string legacy;
            selectedEffects.TryGetValue("sparxie", out legacy);
            File.WriteAllLines(temp, new[] { alwaysOnTop.ToString(), playSound.ToString(), appearance.Id,
                Math.Max(0, Array.IndexOf(legacyEffects, legacy)).ToString(CultureInfo.InvariantCulture), scalePercent.ToString(CultureInfo.InvariantCulture), wheelScalingEnabled.ToString(),
                ((int)defaultDuration.TotalSeconds).ToString(CultureInfo.InvariantCulture), idleAnimationEnabled.ToString(),
                idleMinimumMinutes.ToString(CultureInfo.InvariantCulture), idleMaximumMinutes.ToString(CultureInfo.InvariantCulture),
                // Keep the retired expansion flag slot so older preferences and role choices stay aligned.
                bool.FalseString, string.Join(",", disabledIdleActions.OrderBy(id => id, StringComparer.Ordinal)), startupEntrance.ToString(),
                reminderVisibleCount.ToString(CultureInfo.InvariantCulture),
                WriteRoleChoices(selectedEffects), WriteRoleChoices(lastLooks), alertHoldSeconds.ToString(CultureInfo.InvariantCulture) });
            if (exists) File.Replace(temp, preferencesPath, null);
            else File.Move(temp, preferencesPath);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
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
