using System.Windows;
using System.Windows.Interop;
using Daikon.Capture;

namespace Daikon;

/// <summary>Brings a window to the front even though another app was active a moment ago.</summary>
public static class WindowActivator
{
    public static void Show(Window window)
    {
        window.Show();
        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }

        window.Activate();
        var handle = new WindowInteropHelper(window).Handle;
        var active = Native.GetForegroundWindow();
        if (active == handle)
        {
            return;
        }

        // Windows only lets the active thread pass the focus on, so join it for a moment.
        var own = Native.GetCurrentThreadId();
        var other = Native.GetWindowThreadProcessId(active, out _);
        var attached = other != 0 && other != own && Native.AttachThreadInput(own, other, true);
        Native.SetForegroundWindow(handle);
        if (attached)
        {
            Native.AttachThreadInput(own, other, false);
        }

        window.Topmost = true;
        window.Topmost = false;
        window.Activate();
    }
}
