using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.CSharp.RuntimeBinder;

namespace DynamicIsland;

internal sealed record DesktopApp(string Id, string Name, string? Executable)
{
    public const string ExplorerId = "Microsoft.Windows.Explorer";
    public bool IsChatGpt => Name.Equals("ChatGPT", StringComparison.OrdinalIgnoreCase) ||
        Id.StartsWith("OpenAI.ChatGPT", StringComparison.OrdinalIgnoreCase) ||
        Id.Equals("OpenAI.Codex_2p2nqsd0c76g0!App", StringComparison.OrdinalIgnoreCase);

    public bool Matches(DesktopProcess process) =>
        process.AppId?.Equals(Id, StringComparison.OrdinalIgnoreCase) == true ||
        process.PackagedId?.Equals(Id, StringComparison.OrdinalIgnoreCase) == true ||
        (Executable is not null && process.Path is not null &&
         (Executable.Equals(process.Path, StringComparison.OrdinalIgnoreCase) ||
          SameVersionedExecutable(Executable, process.Path)));

    private static bool SameVersionedExecutable(string shortcut, string running)
    {
        // A Squirrel app's shortcut can point to its launcher above its versioned executable.
        var directory = Path.GetDirectoryName(shortcut);
        return directory is not null &&
               Path.GetFileName(shortcut).Equals(Path.GetFileName(running), StringComparison.OrdinalIgnoreCase) &&
               running.StartsWith(Path.TrimEndingDirectorySeparator(directory) + Path.DirectorySeparatorChar + "app-",
                   StringComparison.OrdinalIgnoreCase);
    }
}

internal static class DesktopApps
{
    private const string AppsFolder = "shell:AppsFolder";
    private static readonly string ExplorerExecutable =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

    public static IReadOnlyList<DesktopApp> ReadCatalog()
    {
        var apps = new Dictionary<string, DesktopApp>(StringComparer.OrdinalIgnoreCase)
        {
            [DesktopApp.ExplorerId] = new(DesktopApp.ExplorerId, "Explorador de archivos", ExplorerExecutable)
        };
        object? shell = null;
        object? folder = null;
        object? items = null;
        try
        {
            var shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType is null || (shell = Activator.CreateInstance(shellType)) is null)
                return apps.Values.ToArray();

            folder = ((dynamic)shell).NameSpace(AppsFolder);
            if (folder is null)
                return apps.Values.ToArray();

            items = ((dynamic)folder).Items();
            if (items is null)
                return apps.Values.ToArray();

            int count = ((dynamic)items).Count;
            for (int index = 0; index < count; index++)
            {
                object? item = ((dynamic)items).Item(index);
                if (item is null)
                    continue;

                try
                {
                    dynamic entry = item;
                    string id = entry.Path;
                    string name = entry.Name;
                    if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name))
                        continue;

                    string? target = entry.ExtendedProperty("System.Link.TargetParsingPath") as string;
                    string? executable = target is not null && Path.IsPathFullyQualified(target) &&
                        target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? target : null;
                    apps.TryAdd(id, new DesktopApp(id, name, executable));
                }
                catch (Exception error) when (error is COMException or RuntimeBinderException)
                {
                    // A shell item can disappear while the Start menu is enumerated.
                }
                finally
                {
                    Release(item);
                }
            }
        }
        catch (Exception error) when (error is COMException or RuntimeBinderException)
        {
            // Explorer can still be starting when the island starts at logon.
        }
        finally
        {
            Release(items);
            Release(folder);
            Release(shell);
        }

        return apps.Values.OrderBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    private static void Release(object? comObject)
    {
        if (comObject is not null && Marshal.IsComObject(comObject))
            Marshal.ReleaseComObject(comObject);
    }

}
