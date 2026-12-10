using System;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows;
using Forms = System.Windows.Forms;

namespace DynamicIsland;

public partial class App : Application
{
    private Mutex? _instance;
    private bool _ownsInstance;
    private Forms.NotifyIcon? _tray;
    private Forms.ContextMenuStrip? _menu;
    private Icon? _icon;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _instance = new Mutex(true, @"Local\DynamicIsland.Desktop", out _ownsInstance);
        if (!_ownsInstance)
        {
            MessageBox.Show("Dynamic Island ya está abierta. Podés encontrarla en la bandeja del sistema.",
                "Dynamic Island", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        var island = new IslandWindow();
        MainWindow = island;
        var catalog = DesktopApps.ReadCatalog();
        var preferences = IslandVisibilityPreference.Load(catalog);
        IslandVisibilityWindow? options = null;

        void ApplyPreferences()
        {
            var apps = catalog.ToDictionary(app => app.Id, StringComparer.OrdinalIgnoreCase);
            island.SetFixedApps((preferences.FixedIslandApps ?? []).Where(apps.ContainsKey).Select(id => apps[id]).ToArray());
        }

        void OpenOptions()
        {
            if (options is not null)
            {
                options.Activate();
                return;
            }

            catalog = DesktopApps.ReadCatalog();
            options = new IslandVisibilityWindow(catalog, preferences, updated =>
            {
                if (!updated.Save())
                    return false;
                preferences = updated;
                ApplyPreferences();
                return true;
            });
            options.Closed += (_, _) => options = null;
            options.Show();
            options.Activate();
        }

        ApplyPreferences();

        _menu = new Forms.ContextMenuStrip();
        _menu.Items.Add("Abrir isla", null, (_, _) => island.OpenFromKeyboard());
        _menu.Items.Add("Isla siempre visible…", null, (_, _) => OpenOptions());
        _menu.Items.Add("Salir", null, (_, _) => Shutdown());
        _icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? (Icon)SystemIcons.Application.Clone();
        _tray = new Forms.NotifyIcon
        {
            Icon = _icon,
            Text = "Dynamic Island",
            ContextMenuStrip = _menu,
            Visible = true
        };
        _tray.DoubleClick += (_, _) => island.OpenFromKeyboard();
        island.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        _menu?.Dispose();
        _icon?.Dispose();

        if (_ownsInstance)
            _instance?.ReleaseMutex();

        _instance?.Dispose();
        base.OnExit(e);
    }
}
