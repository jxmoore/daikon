using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Daikon.Capture;
using Daikon.Core;
using Daikon.Integration;
using Wpf.Ui.Controls;
using MenuItem = Wpf.Ui.Controls.MenuItem;

namespace Daikon.Views;

/// <summary>The list of reminders, and the settings. Closing hides it, so that it opens at once next time.</summary>
public partial class MainWindow : FluentWindow
{
    private readonly App _app;
    private readonly ReminderService _reminders;
    private readonly SettingsStore _settings;
    private readonly Action<Guid> _edit;
    private readonly Action _create;
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(20) };
    private readonly DispatcherTimer _undoTimer = new() { Interval = TimeSpan.FromSeconds(7) };
    private readonly Dictionary<string, BitmapSource> _thumbnails = [];
    private Action? _undo;
    private bool _refreshQueued;
    private bool _loadingSettings;

    public MainWindow(App app, ReminderService reminders, SettingsStore settings, Action<Guid> edit, Action create)
    {
        (_app, _reminders, _settings, _edit, _create) = (app, reminders, settings, edit, create);
        InitializeComponent();
        VersionText.Text = $"Daikon {typeof(App).Assembly.GetName().Version?.ToString(3)}";

        reminders.Store.Changed += () => Dispatcher.BeginInvoke(QueueRefresh);
        _clock.Tick += (_, _) => Refresh();
        _undoTimer.Tick += (_, _) => HideUndo();
        IsVisibleChanged += (_, _) =>
        {
            _clock.IsEnabled = IsVisible;
            if (IsVisible)
            {
                Refresh();
            }
        };
        PreviewKeyDown += OnWindowKeyDown;
        ConnectSettings();
        Refresh();
    }

    public void ShowPage(bool settings)
    {
        SettingsPage.Visibility = settings ? Visibility.Visible : Visibility.Collapsed;
        RemindersPage.Visibility = settings ? Visibility.Collapsed : Visibility.Visible;
        if (settings)
        {
            LoadSettings();
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // The app lives in the tray; only Quit ends it.
        if (!Dispatcher.HasShutdownStarted)
        {
            e.Cancel = true;
            HideUndo();
            Hide();
        }

        base.OnClosing(e);
    }

    private static ReminderItem ItemOf(object sender) => (ReminderItem)((FrameworkElement)sender).DataContext;

    private void QueueRefresh()
    {
        if (_refreshQueued || !IsVisible)
        {
            return; // A hidden window refreshes when it is shown.
        }

        _refreshQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
        {
            _refreshQueued = false;
            Refresh();
        });
    }

    private void Refresh()
    {
        var now = DateTime.Now;
        var completed = CompletedFilter.IsChecked == true;
        var all = _reminders.Store.All();
        var shown = all.Where(r => r.IsCompleted == completed);
        shown = completed ? shown.OrderByDescending(r => r.CompletedAt) : shown.OrderBy(r => r.DueAt);
        var items = shown.Select(r => new ReminderItem(r, ThumbnailOf(r), now)).ToList();

        var selected = (List.SelectedItem as ReminderItem)?.Reminder.Id;
        var hadFocus = List.IsKeyboardFocusWithin;
        var view = new ListCollectionView(items);
        if (!completed)
        {
            view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ReminderItem.Group)));
        }

        List.ItemsSource = view;
        List.SelectedItem = items.FirstOrDefault(i => i.Reminder.Id == selected);
        if (hadFocus && List.SelectedItem is { } item)
        {
            List.UpdateLayout();
            (List.ItemContainerGenerator.ContainerFromItem(item) as UIElement)?.Focus();
        }

        Empty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyTitle.Text = completed ? "Nothing completed yet" : "No reminders";
        EmptyText.Text = completed
            ? "Reminders you mark as complete are kept here."
            : "Right-click selected text, a picture or a file and choose “Remind me”, "
                + $"or press {_settings.Current.Hotkey} anywhere.";
        ClearButton.Visibility = completed && items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        NewButton.Visibility = completed ? Visibility.Collapsed : Visibility.Visible;
        NotificationsOff.IsOpen = !Notifier.IsEnabled();
    }

    private BitmapSource? ThumbnailOf(Reminder reminder)
    {
        if (reminder.ImageFile is null || _reminders.Store.ImagePath(reminder) is not { } path)
        {
            return null;
        }

        if (_thumbnails.TryGetValue(reminder.ImageFile, out var known))
        {
            return known;
        }

        try
        {
            return _thumbnails[reminder.ImageFile] = Images.LoadThumbnail(path, 96);
        }
        catch (Exception e) when (e is IOException or NotSupportedException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void OnFilterChanged(object sender, RoutedEventArgs e)
    {
        if (IsInitialized)
        {
            Refresh();
        }
    }

    private void OnNewClick(object sender, RoutedEventArgs e) => _create();

    private void OnRowClick(object sender, MouseButtonEventArgs e) => _edit(ItemOf(sender).Reminder.Id);

    private void OnCompleteClick(object sender, RoutedEventArgs e) => Complete(ItemOf(sender).Reminder);

    private void OnDeleteClick(object sender, RoutedEventArgs e) => Delete(ItemOf(sender).Reminder);

    private void OnReopenClick(object sender, RoutedEventArgs e) =>
        _reminders.Store.Update(ItemOf(sender).Reminder.Id, r => r.Reopen());

    private void OnSnoozeClick(object sender, RoutedEventArgs e)
    {
        var id = ItemOf(sender).Reminder.Id;
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender };
        foreach (var choice in When.QuickTimes(DateTime.Now))
        {
            var item = new MenuItem { Header = choice.Label };
            item.Click += (_, _) => _reminders.Snooze(id, choice.At);
            menu.Items.Add(item);
        }

        menu.IsOpen = true;
    }

    private void OnListKeyDown(object sender, KeyEventArgs e)
    {
        if (List.SelectedItem is not ReminderItem { Reminder: var reminder })
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Enter:
                _edit(reminder.Id);
                e.Handled = true;
                break;
            case Key.Delete:
                Delete(reminder);
                e.Handled = true;
                break;
        }
    }

    private void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.N && Keyboard.Modifiers == ModifierKeys.Control)
        {
            _create();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            if (SettingsPage.IsVisible)
            {
                ShowPage(settings: false);
            }
            else
            {
                Close();
            }

            e.Handled = true;
        }
    }

    private void Complete(Reminder reminder)
    {
        _reminders.Complete(reminder.Id);
        OfferUndo($"Completed “{reminder.Title}”", () => _reminders.Store.Update(reminder.Id, _ => reminder));
    }

    private void Delete(Reminder reminder) => OfferUndo($"Deleted “{reminder.Title}”", _reminders.Delete(reminder.Id));

    private void OnClearClick(object sender, RoutedEventArgs e)
    {
        var count = _reminders.Store.All().Count(r => r.IsCompleted);
        var answer = System.Windows.MessageBox.Show(
            this,
            $"Delete {(count == 1 ? "1 completed reminder" : $"{count} completed reminders")}? This cannot be undone.",
            "Daikon",
            System.Windows.MessageBoxButton.OKCancel,
            MessageBoxImage.Warning);
        if (answer == System.Windows.MessageBoxResult.OK)
        {
            HideUndo();
            _reminders.DeleteCompleted();
        }
    }

    private void OfferUndo(string text, Action undo)
    {
        _undo = undo;
        UndoText.Text = text;
        UndoBar.Visibility = Visibility.Visible;
        _undoTimer.Stop();
        _undoTimer.Start();
    }

    private void HideUndo()
    {
        _undo = null;
        _undoTimer.Stop();
        UndoBar.Visibility = Visibility.Collapsed;
    }

    private void OnUndoClick(object sender, RoutedEventArgs e)
    {
        var undo = _undo;
        HideUndo();
        undo?.Invoke();
    }

    private void OnSettingsClick(object sender, RoutedEventArgs e) => ShowPage(settings: true);

    private void OnBackClick(object sender, RoutedEventArgs e) => ShowPage(settings: false);

    private void ConnectSettings()
    {
        Connect(ButtonOnRightClick, (s, on) => s with { ButtonOnRightClick = on });
        Connect(ButtonOnHighlight, (s, on) => s with { ButtonOnHighlight = on });
        Connect(ButtonInBrowsers, (s, on) => s with { ButtonInBrowsers = on });
        Connect(HotkeyEnabled, (s, on) => s with { HotkeyEnabled = on });
        Connect(FileMenu, (s, on) => s with { FileMenu = on });
        Connect(RunAtStartup, (s, on) =>
        {
            if (on && !AppPaths.IsCustom)
            {
                WindowsIntegration.ClearStartupBlock();
            }

            return s with { RunAtStartup = on };
        });

        void Connect(ToggleSwitch control, Func<AppSettings, bool, AppSettings> change)
        {
            control.Checked += (_, _) => Save(true);
            control.Unchecked += (_, _) => Save(false);

            void Save(bool on)
            {
                if (!_loadingSettings)
                {
                    _settings.Update(s => change(s, on));
                    LoadSettings();
                }
            }
        }
    }

    private void LoadSettings()
    {
        _loadingSettings = true;
        var settings = _settings.Current;
        RunAtStartup.IsChecked = settings.RunAtStartup && !WindowsIntegration.IsStartupBlocked();
        ButtonOnRightClick.IsChecked = settings.ButtonOnRightClick;
        ButtonOnHighlight.IsChecked = settings.ButtonOnHighlight;
        ButtonInBrowsers.IsChecked = settings.ButtonInBrowsers;
        FileMenu.IsChecked = settings.FileMenu;
        HotkeyEnabled.IsChecked = settings.HotkeyEnabled;
        HotkeyBox.Text = settings.Hotkey;
        HotkeyHelp.Text = _app.HotkeyAvailable
            ? "Saves whatever is selected in the active app. Click the box and press new keys to change it."
            : "Another app already uses these keys. Click the box and press different ones.";
        HotkeyHelp.SetResourceReference(
            System.Windows.Controls.TextBlock.ForegroundProperty,
            _app.HotkeyAvailable ? "TextFillColorSecondaryBrush" : "SystemFillColorCriticalBrush");
        _loadingSettings = false;
    }

    private void OnHotkeyKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.Tab or Key.Escape)
        {
            return;
        }

        e.Handled = true;
        var isModifier = key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.None;

        // Shift alone would take a capital letter away from every app.
        if (isModifier || (Keyboard.Modifiers & ~ModifierKeys.Shift) == ModifierKeys.None)
        {
            return;
        }

        _settings.Update(s => s with { Hotkey = new KeyChord(Keyboard.Modifiers, key).ToString(), HotkeyEnabled = true });
        LoadSettings();
    }

    private void OnExtensionClick(object sender, RoutedEventArgs e) => ReminderService.Start(AppPaths.Extension);
}
