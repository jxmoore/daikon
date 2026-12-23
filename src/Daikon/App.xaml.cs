using System.Windows;
using System.Windows.Threading;
using Daikon.Capture;
using Daikon.Core;
using Daikon.Integration;
using Daikon.Views;
using Microsoft.Win32;

namespace Daikon;

/// <summary>Creates the parts and connects them. Everything here runs on the UI thread unless noted.</summary>
public partial class App : Application
{
    private readonly AppMessage? _startMessage;
    private readonly List<CaptureRequest> _pendingFiles = [];
    private readonly DispatcherTimer _fileTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private SettingsStore _settings = null!;
    private ReminderService _reminders = null!;
    private Notifier _notifier = null!;
    private ReminderScheduler _scheduler = null!;
    private CaptureController _capture = null!;
    private Hotkey _hotkey = null!;
    private InstancePipe _pipe = null!;
    private TrayIcon _tray = null!;
    private MainWindow? _main;
    private bool _capturing;
    private volatile bool _locked;

    public App(AppMessage? startMessage)
    {
        _startMessage = startMessage;
        DispatcherUnhandledException += (_, e) =>
        {
            // Losing one click is better than losing every reminder until the next sign-in.
            Log.Error("Unhandled", e.Exception);
            e.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Log.Error("Fatal", e.ExceptionObject as Exception ?? new Exception("Unknown"));
        TaskScheduler.UnobservedTaskException += (_, e) => Log.Error("Task", e.Exception);
    }

    /// <summary>False if another app already uses the combination.</summary>
    public bool HotkeyAvailable { get; private set; } = true;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Theme.Start();

        _settings = new SettingsStore(AppPaths.Data);
        var store = new ReminderStore(AppPaths.Data);
        _notifier = new Notifier(store);
        _reminders = new ReminderService(store, _notifier);
        _notifier.CompleteRequested += id => OnUi(() => _reminders.Complete(id));
        _notifier.SnoozeRequested += (id, wait) => OnUi(() => _reminders.Snooze(id, DateTime.Now + wait));
        _notifier.OpenRequested += id => OnUi(() => OpenEditor(id));
        _notifier.OpenContentRequested += id => OnUi(() => _reminders.OpenContent(id));

        _tray = new TrayIcon(ShowMain, () => OpenEditor(new CaptureRequest()), () => ShowMain(settings: true), Shutdown);
        store.Changed += () => OnUi(() => _tray.Update(store.All()));
        _tray.Update(store.All());

        _pipe = new InstancePipe(message => OnUi(() => Handle(message)));
        _pipe.Start();
        _capture = new CaptureController(_settings, Dispatcher, OpenEditor);
        _hotkey = new Hotkey(OnHotkey);
        _settings.Changed += ApplySettings;
        ApplySettings();

        _fileTimer.Tick += (_, _) => OpenPendingFiles();

        _scheduler = new ReminderScheduler(
            store, TimeProvider.System, _notifier.Show, ex => Log.Error("Show reminder", ex));
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.TimeChanged += OnTimeChanged;

        if (_startMessage is not null)
        {
            Handle(_startMessage);
        }

        // The rest can wait until the first window is on screen.
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            _scheduler.Start();
            EnsureMain();
            EditorWindow.WarmUp(_reminders);
            PromoteTrayIconOnce();
        });
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.TimeChanged -= OnTimeChanged;
        _scheduler.Dispose();
        _capture.Dispose();
        _hotkey.Dispose();
        _pipe.Dispose();
        _tray.Dispose();
        base.OnExit(e);
    }

    private void OnUi(Action action) => Dispatcher.BeginInvoke(action);

    private void Handle(AppMessage message)
    {
        switch (message.Command)
        {
            case AppCommand.ShowWindow:
                ShowMain();
                break;
            case AppCommand.NewReminder:
                OpenEditor(new CaptureRequest());
                break;
            case AppCommand.Capture when message.Capture is { Kind: ReminderKind.File } files:
                // Explorer starts one process for each selected file; collect them into one reminder.
                _pendingFiles.Add(files);
                _fileTimer.Stop();
                _fileTimer.Start();
                break;
            case AppCommand.Capture when message.Capture is not null:
                OpenEditor(message.Capture);
                break;
            case AppCommand.Quit:
                Shutdown();
                break;
        }
    }

    private void OpenPendingFiles()
    {
        _fileTimer.Stop();
        var files = _pendingFiles.SelectMany(f => f.Files).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        _pendingFiles.Clear();
        if (files.Length > 0)
        {
            OpenEditor(new CaptureRequest { Kind = ReminderKind.File, Files = files });
        }
    }

    private void OpenEditor(CaptureRequest request) => WindowActivator.Show(new EditorWindow(_reminders, request));

    private void OpenEditor(Guid id)
    {
        if (Windows.OfType<EditorWindow>().FirstOrDefault(w => w.ReminderId == id) is { } open)
        {
            WindowActivator.Show(open);
        }
        else if (_reminders.Store.Find(id) is { } reminder)
        {
            WindowActivator.Show(new EditorWindow(_reminders, reminder));
        }
    }

    private MainWindow EnsureMain() =>
        _main ??= new MainWindow(this, _reminders, _settings, OpenEditor, () => OpenEditor(new CaptureRequest()));

    private void ShowMain() => ShowMain(settings: false);

    private void ShowMain(bool settings)
    {
        var window = EnsureMain();
        window.ShowPage(settings);
        WindowActivator.Show(window);
    }

    private async void OnHotkey()
    {
        if (_capturing)
        {
            return;
        }

        _capturing = true;
        try
        {
            var window = Native.GetForegroundWindow();
            var request = await _capture.CaptureSelectionAsync(window).WaitAsync(TimeSpan.FromSeconds(4))
                ?? await SelectionCopier.CopyAsync(window);
            OpenEditor(request ?? new CaptureRequest());
        }
        catch (Exception e)
        {
            Log.Error("Hotkey", e);
            OpenEditor(new CaptureRequest());
        }
        finally
        {
            _capturing = false;
        }
    }

    private void ApplySettings()
    {
        var settings = _settings.Current;
        HotkeyAvailable = _hotkey.Set(settings.HotkeyEnabled ? KeyChord.Parse(settings.Hotkey) : null);
        if (!HotkeyAvailable)
        {
            Log.Info($"Hotkey {settings.Hotkey} is taken by another app.");
        }

        Task.Run(() => WindowsIntegration.Apply(settings));
    }

    private async void PromoteTrayIconOnce()
    {
        if (AppPaths.IsCustom || _settings.Current.TrayIconPromoted)
        {
            return;
        }

        try
        {
            for (var i = 0; i < 10; i++)
            {
                await Task.Delay(1500);
                if (WindowsIntegration.TryPromoteTrayIcon())
                {
                    _settings.Update(s => s with { TrayIconPromoted = true });
                    return;
                }
            }
        }
        catch (Exception e)
        {
            Log.Error("Tray icon placement", e);
        }
    }

    // SystemEvents may call these on its own thread.
    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            _scheduler.Check();
        }
    }

    private void OnTimeChanged(object? sender, EventArgs e) => _scheduler.Check();

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        switch (e.Reason)
        {
            case SessionSwitchReason.SessionLock:
                _locked = true;
                _scheduler.Pause();
                break;
            case SessionSwitchReason.ConsoleDisconnect:
            case SessionSwitchReason.RemoteDisconnect:
                _scheduler.Pause();
                break;
            case SessionSwitchReason.SessionUnlock:
                _locked = false;
                ResumeSoon();
                break;
            case SessionSwitchReason.ConsoleConnect:
            case SessionSwitchReason.RemoteConnect:
                ResumeSoon(); // Switching back does not always involve the lock screen.
                break;
        }

        // Let the desktop come back first, or the notification plays behind the lock screen.
        async void ResumeSoon()
        {
            await Task.Delay(1500);
            if (!_locked)
            {
                _scheduler.Resume();
            }
        }
    }
}
