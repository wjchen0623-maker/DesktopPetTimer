using System;
using System.IO;
using System.Globalization;
using System.Linq;

internal sealed partial class PetWindow
{
    private bool settingsExpandedByDefault;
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
            if (values.Length > 3 && int.TryParse(values[3], out effectValue) &&
                effectValue >= 0 && effectValue < AlertEffectsWindow.Labels.Length)
                alertEffect = (AlertEffect)effectValue;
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
            if (values.Length > 10 && bool.TryParse(values[10], out parsed)) settingsExpandedByDefault = parsed;
            if (values.Length > 11) disabledIdleActions.UnionWith(values[11].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries));
            int visibleCount;
            if (values.Length > 13 && int.TryParse(values[13], out visibleCount) &&
                visibleCount >= 0 && visibleCount <= ReminderDialog.MaxVisibleCount) reminderVisibleCount = visibleCount;
            if (values.Length > 12 && bool.TryParse(values[12],out parsed)) startupEntrance = parsed;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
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
            File.WriteAllLines(preferencesPath, new[] { alwaysOnTop.ToString(), playSound.ToString(), appearance.Id,
                ((int)alertEffect).ToString(), scalePercent.ToString(CultureInfo.InvariantCulture), wheelScalingEnabled.ToString(),
                ((int)defaultDuration.TotalSeconds).ToString(CultureInfo.InvariantCulture), idleAnimationEnabled.ToString(),
                idleMinimumMinutes.ToString(CultureInfo.InvariantCulture), idleMaximumMinutes.ToString(CultureInfo.InvariantCulture),
                settingsExpandedByDefault.ToString(), string.Join(",", disabledIdleActions.OrderBy(id => id, StringComparer.Ordinal)), startupEntrance.ToString(),
                reminderVisibleCount.ToString(CultureInfo.InvariantCulture) });
            return true;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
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

    private bool SetSettingsExpandedDefault(bool expanded)
    {
        bool previous = settingsExpandedByDefault;
        settingsExpandedByDefault = expanded;
        if (SavePreferences()) return true;
        settingsExpandedByDefault = previous;
        return false;
    }
}
