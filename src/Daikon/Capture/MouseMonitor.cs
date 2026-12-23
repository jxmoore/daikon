using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Daikon.Capture;

public enum MouseAction
{
    LeftDown,
    LeftUp,
    RightDown,
    RightUp,
}

/// <summary>
/// Reports mouse buttons pressed anywhere. Uses raw input rather than a hook: Windows sends us a copy after
/// the fact, so Daikon can never delay or swallow a click.
/// </summary>
internal sealed class MouseMonitor : IDisposable
{
    private readonly Action<MouseAction, Native.POINT> _onAction;
    private readonly Thread _thread;
    private Dispatcher? _dispatcher;

    /// <param name="onAction">Runs on the monitor's own thread and should return quickly.</param>
    public MouseMonitor(Action<MouseAction, Native.POINT> onAction)
    {
        _onAction = onAction;
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() => Run(ready)) { IsBackground = true, Name = "Mouse monitor" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        ready.Wait();
    }

    public void Dispose()
    {
        _dispatcher?.InvokeShutdown();
        _thread.Join(TimeSpan.FromSeconds(2));
    }

    private void Run(ManualResetEventSlim ready)
    {
        var messageOnly = new IntPtr(-3);
        using var source = new HwndSource(new HwndSourceParameters("DaikonMouse") { ParentWindow = messageOnly, WindowStyle = 0 });
        source.AddHook(OnMessage);
        const uint inputSink = 0x100; // Also while another app has the focus.
        var mouse = new Native.RAWINPUTDEVICE { UsagePage = 1, Usage = 2, Flags = inputSink, Target = source.Handle };
        if (!Native.RegisterRawInputDevices([mouse], 1, Marshal.SizeOf<Native.RAWINPUTDEVICE>()))
        {
            Log.Info($"Raw input is not available: error {Marshal.GetLastWin32Error()}");
        }

        _dispatcher = Dispatcher.CurrentDispatcher;
        ready.Set();
        Dispatcher.Run();
    }

    private IntPtr OnMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != Native.WM_INPUT)
        {
            return IntPtr.Zero;
        }

        const uint readInput = 0x10000003;
        var size = Marshal.SizeOf<Native.RAWINPUT>();
        if (Native.GetRawInputData(lParam, readInput, out var data, ref size, Marshal.SizeOf<Native.RAWINPUTHEADER>()) <= 0
            || data.Header.Type != 0
            || data.Mouse.ButtonFlags == 0
            || !Native.GetCursorPos(out var point))
        {
            return IntPtr.Zero;
        }

        Report(0x1, MouseAction.LeftDown);
        Report(0x2, MouseAction.LeftUp);
        Report(0x4, MouseAction.RightDown);
        Report(0x8, MouseAction.RightUp);
        return IntPtr.Zero;

        void Report(int flag, MouseAction action)
        {
            if ((data.Mouse.ButtonFlags & flag) == 0)
            {
                return;
            }

            try
            {
                _onAction(action, point);
            }
            catch (Exception e)
            {
                Log.Error("Mouse action", e);
            }
        }
    }
}
