using System;
using System.IO;
using System.Globalization;

internal sealed partial class PetWindow
{
    private void LoadPreferences()
    {
        try
        {
            if (!File.Exists(preferencesPath)) return;
            string[] values = File.ReadAllLines(preferencesPath);
            bool parsed;
            if (values.Length > 0 && bool.TryParse(values[0], out parsed)) alwaysOnTop = parsed;
            if (values.Length > 1 && bool.TryParse(values[1], out parsed)) playSound = parsed;
            if (values.Length > 2) appearance = PetAppearance.Find(values[2]);
            int effectValue;
            if (values.Length > 3 && int.TryParse(values[3], out effectValue) &&
                effectValue >= 0 && effectValue < AlertEffectsWindow.Labels.Length)
                alertEffect = (AlertEffect)effectValue;
            int size;
            if (values.Length > 4 && int.TryParse(values[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out size))
                scalePercent = PetScale.Normalize(size);
            if (values.Length > 5 && bool.TryParse(values[5], out parsed)) wheelScalingEnabled = parsed;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private void SavePreferences()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(preferencesPath));
            File.WriteAllLines(preferencesPath, new[] { alwaysOnTop.ToString(), playSound.ToString(), appearance.Id,
                ((int)alertEffect).ToString(), scalePercent.ToString(CultureInfo.InvariantCulture), wheelScalingEnabled.ToString() });
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
