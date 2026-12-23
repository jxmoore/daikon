using System.ComponentModel;
using System.Diagnostics;

namespace Daikon.Capture;

/// <summary>The program a window belongs to.</summary>
internal sealed record SourceApp(string ProcessName, string? DisplayName)
{
    private static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "brave", "comet", "firefox", "opera", "vivaldi", "arc", "zen", "chromium",
    };

    public bool IsBrowser => Browsers.Contains(ProcessName);

    public static SourceApp Of(IntPtr window)
    {
        _ = Native.GetWindowThreadProcessId(window, out var id);
        try
        {
            using var process = Process.GetProcessById((int)id);
            string? name = null;
            try
            {
                name = process.MainModule?.FileVersionInfo.FileDescription;
            }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException)
            {
                // Protected or elevated process: the plain name has to do.
            }

            name = string.IsNullOrWhiteSpace(name) ? process.ProcessName : name.Trim();
            return new(
                process.ProcessName,
                name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return new("", null);
        }
    }
}
