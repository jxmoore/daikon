using System.Collections.Concurrent;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Daikon.Core;
using Interop.UIAutomationClient;

namespace Daikon.Capture;

/// <summary>
/// Watches for a right-click on selected text, a picture or a file (and, if switched on, for text being
/// highlighted), and then offers the floating "Remind me" button.
/// </summary>
internal sealed class CaptureController : IDisposable
{
    /// <summary>Time for the app to settle its selection and open its menu.</summary>
    private const int SettleDelay = 90;

    private readonly SettingsStore _settings;
    private readonly Dispatcher _ui;
    private readonly CaptureButton _button;
    private readonly BlockingCollection<Action> _work = [];
    private readonly MouseMonitor _mouse;
    private UiReader _reader = null!; // Belongs to the worker thread.
    private Click? _click; // Belongs to the worker thread.
    private int _latest;
    private Native.POINT _leftDown;
    private long _lastLeftUp;

    public CaptureController(SettingsStore settings, Dispatcher ui, Action<CaptureRequest> onCapture)
    {
        _settings = settings;
        _ui = ui;
        _button = new CaptureButton(build => Accept(build, onCapture));
        var worker = new Thread(Work) { IsBackground = true, Name = "Capture" };
        worker.SetApartmentState(ApartmentState.MTA);
        worker.Start();
        _mouse = new MouseMonitor(OnMouse);
    }

    private sealed record Click(
        int Number, Native.POINT Point, IntPtr Window, SourceApp App, IUIAutomationElement? Element, ScreenFrame? Frame);

    public void Dispose()
    {
        _mouse.Dispose();
        _work.CompleteAdding();
        _button.Close();
    }

    /// <summary>For the hotkey: whatever is selected in the active window. Null if nothing is.</summary>
    public Task<CaptureRequest?> CaptureSelectionAsync(IntPtr window)
    {
        var result = new TaskCompletionSource<CaptureRequest?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _work.Add(() =>
        {
            var app = SourceApp.Of(window);
            if (ExplorerSelection.IsExplorer(window) && ExplorerSelection.GetFiles(window) is { Count: > 0 } files)
            {
                result.TrySetResult(new() { Kind = ReminderKind.File, Files = files });
                return;
            }

            var text = _reader.SelectedText(_reader.Focused(), point: null);
            result.TrySetResult(string.IsNullOrWhiteSpace(text) ? null : TextRequest(text, app));
        });
        return result.Task;
    }

    private static CaptureRequest TextRequest(string text, SourceApp app) =>
        new() { Kind = ReminderKind.Text, Text = text, SourceApp = app.DisplayName };

    private static bool IsOwn(IntPtr window)
    {
        _ = Native.GetWindowThreadProcessId(window, out var process);
        return process == Environment.ProcessId;
    }

    private static async void Accept(Func<CaptureRequest> build, Action<CaptureRequest> onCapture)
    {
        try
        {
            onCapture(await Task.Run(build)); // Encoding a large picture takes a moment.
        }
        catch (Exception e)
        {
            Log.Error("Capture", e);
        }
    }

    private void Work()
    {
        _reader = new UiReader();
        foreach (var action in _work.GetConsumingEnumerable())
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                Log.Error("Capture worker", e);
            }
        }
    }

    // Runs on the mouse thread.
    private void OnMouse(MouseAction action, Native.POINT point)
    {
        if (action is MouseAction.LeftDown or MouseAction.RightDown)
        {
            // A context menu can swallow the click before it reaches the button, so test the position here.
            if (action == MouseAction.LeftDown && _button.IsOver(point))
            {
                _ui.BeginInvoke(_button.Accept);
                return;
            }

            _ui.BeginInvoke(_button.Dismiss);
        }

        var settings = _settings.Current;
        switch (action)
        {
            case MouseAction.RightDown when settings.ButtonOnRightClick:
                var number = Interlocked.Increment(ref _latest);
                _work.TryAdd(() => Begin(number, point));
                break;
            case MouseAction.RightUp when settings.ButtonOnRightClick:
                _work.TryAdd(() => Finish(point));
                break;
            case MouseAction.LeftDown:
                _leftDown = point;
                break;
            case MouseAction.LeftUp when settings.ButtonOnHighlight:
                var dragged = Math.Abs(point.X - _leftDown.X) + Math.Abs(point.Y - _leftDown.Y) > 8;
                var doubleClick = Environment.TickCount64 - _lastLeftUp < 500;
                _lastLeftUp = Environment.TickCount64;
                if (dragged || doubleClick)
                {
                    var highlight = Interlocked.Increment(ref _latest);
                    _work.TryAdd(() => Highlighted(highlight, point));
                }

                break;
        }
    }

    private void Begin(int number, Native.POINT point)
    {
        _click?.Frame?.Dispose();
        _click = null;
        if (number != _latest)
        {
            return;
        }

        var window = Native.Root(Native.WindowFromPoint(point));
        if (window == IntPtr.Zero || IsOwn(window))
        {
            return;
        }

        // The picture first: the menu may open while the app is still answering the next question.
        var frame = ExplorerSelection.IsExplorer(window) ? null : ScreenFrame.Take(Native.MonitorAt(point).Monitor);
        var app = SourceApp.Of(window);
        if (app.IsBrowser && !_settings.Current.ButtonInBrowsers)
        {
            frame?.Dispose();
            return;
        }

        _click = new Click(number, point, window, app, _reader.ElementAt(point), frame);
    }

    private void Finish(Native.POINT releasedAt)
    {
        if (_click is not { } click)
        {
            return;
        }

        _click = null;
        try
        {
            var moved = Math.Abs(releasedAt.X - click.Point.X) + Math.Abs(releasedAt.Y - click.Point.Y) > 20;
            if (moved || click.Number != _latest)
            {
                return; // A right-button drag or gesture, or already an old click.
            }

            Thread.Sleep(SettleDelay);
            if (TryOffer(click, click.Element))
            {
                return;
            }

            // Chromium apps (Slack, Teams, browsers) only start describing their contents once asked. Look
            // again just beside the point, because the menu now covers the point itself.
            if (Native.ClassName(click.Window) != "Chrome_WidgetWin_1")
            {
                return;
            }

            foreach (var delay in new[] { 200, 450 })
            {
                Thread.Sleep(delay);
                if (click.Number != _latest)
                {
                    return;
                }

                var beside = new Native.POINT { X = click.Point.X - 4, Y = click.Point.Y - 4 };
                if (TryOffer(click, _reader.ElementAt(beside)))
                {
                    return;
                }
            }
        }
        finally
        {
            click.Frame?.Dispose();
        }
    }

    private bool TryOffer(Click click, IUIAutomationElement? element)
    {
        if (ExplorerSelection.IsExplorer(click.Window))
        {
            if (element is null || !_reader.IsListItem(element)
                || ExplorerSelection.GetFiles(click.Window) is not { Count: > 0 } files)
            {
                return false;
            }

            Offer(click, () => new() { Kind = ReminderKind.File, Files = files });
            return true;
        }

        if (element is not null
            && _reader.PictureAt(element, click.Point) is { } bounds
            && Native.GetWindowRect(click.Window, out var window)
            && click.Frame?.Crop(bounds.Intersect(window)) is { } picture)
        {
            Offer(click, () => PictureRequest(picture, click.App));
            return true;
        }

        var text = _reader.SelectedText(element, click.Point);
        if (text is null && Native.GetForegroundWindow() == click.Window)
        {
            text = _reader.SelectedText(_reader.Focused(), click.Point);
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        Offer(click, () => TextRequest(text, click.App));
        return true;
    }

    private static CaptureRequest PictureRequest(BitmapSource picture, SourceApp app) => new()
    {
        Kind = ReminderKind.Image,
        Image = Images.ToPng(picture),
        SourceApp = app.DisplayName,
    };

    private void Highlighted(int number, Native.POINT point)
    {
        Thread.Sleep(SettleDelay);
        var window = Native.Root(Native.WindowFromPoint(point));
        if (number != _latest || window == IntPtr.Zero || IsOwn(window) || ExplorerSelection.IsExplorer(window))
        {
            return;
        }

        var app = SourceApp.Of(window);
        if (app.IsBrowser && !_settings.Current.ButtonInBrowsers)
        {
            return;
        }

        var text = _reader.SelectedText(_reader.ElementAt(point), point) ?? _reader.SelectedText(_reader.Focused(), point);
        if (!string.IsNullOrWhiteSpace(text) && number == _latest)
        {
            _ui.BeginInvoke(() => _button.Offer(point, () => TextRequest(text, app)));
        }
    }

    private void Offer(Click click, Func<CaptureRequest> build)
    {
        if (click.Number == _latest)
        {
            _ui.BeginInvoke(() => _button.Offer(click.Point, build));
        }
    }
}
