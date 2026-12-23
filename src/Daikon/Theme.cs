using System.Windows;
using Microsoft.Win32;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace Daikon;

/// <summary>Follows the light or dark mode and the accent colour of Windows.</summary>
public static class Theme
{
    /// <summary>"Light" or "Dark", to check one of them during development without changing Windows.</summary>
    public const string OverrideVariable = "DAIKON_THEME";

    public static void Start()
    {
        Apply();
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color)
            {
                Application.Current?.Dispatcher.BeginInvoke(Apply);
            }
        };
    }

    private static void Apply()
    {
        if (Enum.TryParse<ApplicationTheme>(Environment.GetEnvironmentVariable(OverrideVariable), out var forced))
        {
            ApplicationThemeManager.Apply(forced);
        }
        else
        {
            SystemThemeManager.UpdateSystemThemeCache();
            ApplicationThemeManager.ApplySystemTheme(updateAccent: true);
        }

        foreach (var window in Application.Current.Windows.OfType<FluentWindow>())
        {
            WindowBackgroundManager.UpdateBackground(
                window, ApplicationThemeManager.GetAppTheme(), window.WindowBackdropType);
        }
    }
}
