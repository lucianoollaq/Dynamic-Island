using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace DynamicIsland;

public partial class IslandVisibilityWindow : Window
{
    private readonly IReadOnlyList<AppOption> _options;
    private readonly Func<IslandVisibilityPreference, bool> _onSave;

    internal IslandVisibilityWindow(IReadOnlyList<DesktopApp> apps, IslandVisibilityPreference preferences,
        Func<IslandVisibilityPreference, bool> onSave)
    {
        _onSave = onSave;
        var exceptions = new HashSet<string>(preferences.FixedIslandApps ?? [], StringComparer.OrdinalIgnoreCase);
        _options = apps.Select(app => new AppOption(app, exceptions.Contains(app.Id))).ToArray();
        InitializeComponent();
        AppList.ItemsSource = _options;
        CollectionViewSource.GetDefaultView(_options).Filter = MatchesSearch;
        Loaded += (_, _) => AppSearch.Focus();
    }

    private bool MatchesSearch(object entry) => entry is AppOption option &&
        CultureInfo.CurrentCulture.CompareInfo.IndexOf(option.App.Name, AppSearch.Text.Trim(),
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        if (AppList?.ItemsSource is { } items)
            CollectionViewSource.GetDefaultView(items).Refresh();
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        var fixedApps = _options.Where(option => option.KeepVisible).Select(option => option.App.Id).ToArray();
        if (!_onSave(new IslandVisibilityPreference(fixedApps)))
        {
            Status.Text = "No se pudieron guardar los cambios.";
            return;
        }

        Close();
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Close();

    private sealed class AppOption(DesktopApp app, bool keepVisible)
    {
        public DesktopApp App { get; } = app;
        public bool KeepVisible { get; set; } = keepVisible;
        public string VisibleLabel => $"Mantener la isla visible en {App.Name}";
    }
}
