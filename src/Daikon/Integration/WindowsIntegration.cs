using System.Text.Json;
using Daikon.Core;
using Microsoft.Win32;

namespace Daikon.Integration;

/// <summary>Everything Daikon writes to the registry. All of it is per user and removed by --unregister.</summary>
public static class WindowsIntegration
{
    /// <summary>Follows from the public "key" in extension/manifest.json.</summary>
    public const string ExtensionId = "hgekdjaabomiaohbjofpfdmhpioojmjl";

    private const string HostName = "com.daikon.reminders";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupApprovedKey =
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    private static readonly string[] MenuKeys =
    [
        @"Software\Classes\*\shell\Daikon",
        @"Software\Classes\Directory\shell\Daikon",
    ];

    // Brave, Comet and other Chromium browsers also look at the Chrome or Chromium key.
    private static readonly string[] BrowserKeys =
    [
        @"Software\Google\Chrome\NativeMessagingHosts\" + HostName,
        @"Software\Microsoft\Edge\NativeMessagingHosts\" + HostName,
        @"Software\Chromium\NativeMessagingHosts\" + HostName,
        @"Software\BraveSoftware\Brave-Browser\NativeMessagingHosts\" + HostName,
    ];

    private static string HostManifest => Path.Combine(AppPaths.Data, "native-host.json");

    /// <summary>Brings the registry in line with the settings. Also repairs paths after the app moved.</summary>
    public static void Apply(AppSettings settings)
    {
        if (AppPaths.IsCustom)
        {
            return;
        }

        Try("startup", () =>
        {
            using var run = Registry.CurrentUser.CreateSubKey(RunKey);
            if (settings.RunAtStartup)
            {
                run.SetValue("Daikon", $"\"{AppPaths.Exe}\" --background");
            }
            else
            {
                run.DeleteValue("Daikon", throwOnMissingValue: false);
            }
        });

        Try("file menu", () =>
        {
            foreach (var path in MenuKeys)
            {
                if (!settings.FileMenu)
                {
                    Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
                    continue;
                }

                using var verb = Registry.CurrentUser.CreateSubKey(path);
                verb.SetValue("", "Remind me");
                verb.SetValue("Icon", $"\"{AppPaths.Exe}\"");
                using var command = verb.CreateSubKey("command");
                command.SetValue("", $"\"{AppPaths.Exe}\" --file \"%1\"");
            }
        });

        Try("browsers", () =>
        {
            AtomicFile.Write(HostManifest, JsonSerializer.SerializeToUtf8Bytes(new
            {
                name = HostName,
                description = "Daikon reminders",
                path = AppPaths.Exe,
                type = "stdio",
                allowed_origins = new[] { $"chrome-extension://{ExtensionId}/" },
            }));
            foreach (var path in BrowserKeys)
            {
                using var key = Registry.CurrentUser.CreateSubKey(path);
                key.SetValue("", HostManifest);
            }
        });
    }

    /// <summary>Whether Task Manager or Windows Settings has switched Daikon's startup entry off.</summary>
    public static bool IsStartupBlocked()
    {
        using var key = Registry.CurrentUser.OpenSubKey(StartupApprovedKey);
        return key?.GetValue("Daikon") is byte[] { Length: > 0 } state && (state[0] & 1) == 1;
    }

    /// <summary>For when the user turns startup on in Daikon after switching it off in Task Manager.</summary>
    public static void ClearStartupBlock() => Try("startup approval", () =>
    {
        using var key = Registry.CurrentUser.OpenSubKey(StartupApprovedKey, writable: true);
        key?.DeleteValue("Daikon", throwOnMissingValue: false);
    });

    /// <summary>
    /// Windows 11 hides new tray icons behind the arrow. This switches on the same setting as
    /// Settings > Taskbar > Other system tray icons. Returns false while Windows has not listed the icon yet.
    /// </summary>
    public static bool TryPromoteTrayIcon()
    {
        using var root = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings");
        if (root is null)
        {
            return true; // Windows 10: the user drags the icon.
        }

        foreach (var name in root.GetSubKeyNames())
        {
            using var icon = root.OpenSubKey(name, writable: true);
            if (icon?.GetValue("ExecutablePath") is string path
                && string.Equals(path, AppPaths.Exe, StringComparison.OrdinalIgnoreCase))
            {
                icon.SetValue("IsPromoted", 1, RegistryValueKind.DWord);
                return true;
            }
        }

        return false;
    }

    public static void RemoveAll()
    {
        Try("remove startup", () =>
        {
            using var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            run?.DeleteValue("Daikon", throwOnMissingValue: false);
        });
        ClearStartupBlock();
        foreach (var path in MenuKeys.Concat(BrowserKeys))
        {
            Try("remove " + path, () => Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false));
        }

        Try("remove host manifest", () => File.Delete(HostManifest));
    }

    private static void Try(string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Log.Error($"Windows integration ({what})", e);
        }
    }
}
