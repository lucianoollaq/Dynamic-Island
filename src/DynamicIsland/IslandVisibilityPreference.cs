using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace DynamicIsland;

internal sealed record IslandVisibilityPreference(string[]? FixedIslandApps = null)
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DynamicIsland", "desktop.json");

    public static IslandVisibilityPreference Load(IReadOnlyList<DesktopApp> catalog)
    {
        try
        {
            var saved = JsonSerializer.Deserialize<IslandVisibilityPreference>(File.ReadAllText(FilePath));
            if (saved?.FixedIslandApps is not null)
                return saved;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            // Missing or unreadable preferences use defaults.
        }

        return new IslandVisibilityPreference(catalog.Where(IsVisibleByDefault).Select(app => app.Id).ToArray());
    }

    private static bool IsVisibleByDefault(DesktopApp app) =>
        app.IsChatGpt || app.Id.Equals(DesktopApp.ExplorerId, StringComparison.OrdinalIgnoreCase) ||
        app.Id.StartsWith("Microsoft.WindowsTerminal_", StringComparison.OrdinalIgnoreCase) ||
        app.Name.Equals("Terminal", StringComparison.OrdinalIgnoreCase) ||
        Path.GetFileName(app.Executable)?.Equals("zen.exe", StringComparison.OrdinalIgnoreCase) == true ||
        app.Name.Equals("Zen", StringComparison.OrdinalIgnoreCase);

    public bool Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            string temporaryPath = FilePath + ".tmp";
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(this));
            File.Move(temporaryPath, FilePath, overwrite: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
