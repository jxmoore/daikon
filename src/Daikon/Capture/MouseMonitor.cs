using System.Runtime.InteropServices;
using System.Windows.Interop;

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
    private uint _threadId;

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
        Native.PostThreadMessage(_threadId, Native.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _thread.Join(TimeSpan.FromSeconds(2));
    }

    private void Run(ManualResetEventSlim ready)
    {
        var messageOnly = new IntPtr(-3);
        using var source = new HwndSource(new HwndSourceParameters("DaikonMouse") { ParentWindow = messageOnly, WindowStyle = 0 });
        const uint inputSink = 0x100; // Also while another app has the focus.
        var mouse = new Native.RAWINPUTDEVICE { UsagePage = 1, Usage = 2, Flags = inputSink, Target = source.Handle };
        if (!Native.RegisterRawInputDevices([mouse], 1, Marshal.SizeOf<Native.RAWINPUTDEVICE>()))
        {
            Log.Info($"Raw input is not available: error {Marshal.GetLastWin32Error()}");
        }

        _threadId = Native.GetCurrentThreadId();
        ready.Set();

        // A gaming mouse sends thousands of messages a second while it moves, so they are read right here
        // instead of taking the long way through WPF.
        while (Native.GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
        {
            if (message.Id == Native.WM_INPUT)
            {
                OnInput(message.LParam);
                Native.DefWindowProc(message.Window, message.Id, message.WParam, message.LParam); // Frees the input.
            }
            else
            {
                Native.DispatchMessage(message);
            }
        }
    }

    private void OnInput(IntPtr input)
    {
        const uint readInput = 0x10000003;
        var size = Marshal.SizeOf<Native.RAWINPUT>();
        if (Native.GetRawInputData(input, readInput, out var data, ref size, Marshal.SizeOf<Native.RAWINPUTHEADER>()) <= 0
            || data.Header.Type != 0
            || data.Mouse.ButtonFlags == 0
            || !Native.GetCursorPos(out var point))
        {
            return;
        }

        Report(0x1, MouseAction.LeftDown);
        Report(0x2, MouseAction.LeftUp);
        Report(0x4, MouseAction.RightDown);
        Report(0x8, MouseAction.RightUp);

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
