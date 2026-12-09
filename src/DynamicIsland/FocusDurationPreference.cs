using System;
using System.Globalization;
using System.IO;

namespace DynamicIsland;

internal static class FocusDurationPreference
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DynamicIsland", "focus-minutes.txt");

    public static bool TryParse(string text, out int minutes) =>
        int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out minutes) && minutes > 0;

    public static int Load()
    {
        try
        {
            if (TryParse(File.ReadAllText(FilePath), out int minutes))
                return minutes;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Without a usable preference, keep the default duration.
        }

        return FocusTimer.DefaultMinutes;
    }

    public static bool Save(int minutes)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            string temporaryPath = FilePath + ".tmp";
            File.WriteAllText(temporaryPath, minutes.ToString(CultureInfo.InvariantCulture));
            File.Move(temporaryPath, FilePath, overwrite: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
