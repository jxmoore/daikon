using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Daikon.Core;

namespace Daikon.Capture;

/// <summary>The floating button. It never takes the focus, so the menu and the selection beside it survive.</summary>
public partial class CaptureButton : Window
{
    private readonly Action<Func<CaptureRequest>> _onAccept;
    private readonly DispatcherTimer _timeout = new() { Interval = TimeSpan.FromSeconds(12) };
    private readonly object _gate = new();
    private Func<CaptureRequest>? _build;
    private Native.RECT _bounds; // Guarded by _gate: the mouse thread reads it.
    private bool _shown; // Guarded by _gate.

    public CaptureButton(Action<Func<CaptureRequest>> onAccept)
    {
        _onAccept = onAccept;
        InitializeComponent();
        _timeout.Tick += (_, _) =>
        {
            if (!IsMouseOver)
            {
                Dismiss();
            }
        };
        MouseLeftButtonUp += (_, _) => Accept();
        MouseEnter += (_, _) => Pill.SetResourceReference(BackgroundProperty, "SolidBackgroundFillColorTertiaryBrush");
        MouseLeave += (_, _) => Pill.SetResourceReference(BackgroundProperty, "SolidBackgroundFillColorQuarternaryBrush");
    }

    internal void Offer(Native.POINT point, Func<CaptureRequest> build)
    {
        _build = build;
        var handle = new WindowInteropHelper(this).EnsureHandle();
        var work = Native.MonitorAt(point).Work;

        // Move to the target monitor first, so that the size is measured at that monitor's scale.
        Native.SetWindowPos(handle, Native.HWND_TOPMOST, point.X, point.Y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        Show();
        UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(this);
        var width = (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX);
        var height = (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY);

        // Menus open below and to the right of the mouse, or above it near the bottom of the screen.
        var roomBelow = work.Bottom - point.Y;
        var x = point.X;
        var y = point.Y - height;
        if (roomBelow < 420 * dpi.DpiScaleY || y < work.Top)
        {
            x = point.X - width;
            y = point.Y - (height / 2);
        }

        x = Math.Max(work.Left, Math.Min(x, work.Right - width));
        y = Math.Max(work.Top, Math.Min(y, work.Bottom - height));
        Native.SetWindowPos(
            handle, Native.HWND_TOPMOST, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);

        lock (_gate)
        {
            var margin = (int)(8 * dpi.DpiScaleX); // Room for the shadow.
            _bounds = new Native.RECT
            {
                Left = x + margin,
                Top = y + margin,
                Right = x + width - margin,
                Bottom = y + height - margin,
            };
            _shown = true;
        }

        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(90)));
        _timeout.Stop();
        _timeout.Start();
    }

    /// <summary>Safe from any thread.</summary>
    internal bool IsOver(Native.POINT point)
    {
        lock (_gate)
        {
            return _shown && _bounds.Contains(point);
        }
    }

    internal void Accept()
    {
        var build = _build; // Taken once: a click can arrive both from the window and from the mouse monitor.
        Dismiss();
        if (build is not null)
        {
            _onAccept(build);
        }
    }

    internal void Dismiss()
    {
        _build = null;
        _timeout.Stop();
        lock (_gate)
        {
            _shown = false;
        }

        if (IsVisible)
        {
            Hide();
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        var style = Native.GetWindowLongPtr(handle, Native.GWL_EXSTYLE).ToInt64();
        Native.SetWindowLongPtr(
            handle, Native.GWL_EXSTYLE, new IntPtr(style | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW));
        HwndSource.FromHwnd(handle)!.AddHook(NeverActivate);
    }

    private static IntPtr NeverActivate(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != Native.WM_MOUSEACTIVATE)
        {
            return IntPtr.Zero;
        }

        handled = true;
        return new IntPtr(3); // MA_NOACTIVATE
    }
}
