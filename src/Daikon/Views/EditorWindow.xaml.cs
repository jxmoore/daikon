using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Daikon.Capture;
using Daikon.Core;
using Microsoft.Win32;
using Wpf.Ui.Controls;

namespace Daikon.Views;

/// <summary>The dialog that creates a reminder, or changes a saved one.</summary>
public partial class EditorWindow : FluentWindow
{
    private const int MaxFilesShown = 4;
    private readonly ReminderService _reminders;
    private CaptureRequest _request;
    private byte[]? _picture;
    private Task _loading = Task.CompletedTask;
    private DateTime? _due;
    private bool _settingWhen;

    public EditorWindow(ReminderService reminders, CaptureRequest request)
        : this(reminders, request, due: null)
    {
        if (request.Image is not null)
        {
            LoadPicture(() => Images.Decode(request.Image));
        }
    }

    public EditorWindow(ReminderService reminders, Reminder reminder)
        : this(reminders, ToRequest(reminder), reminder.DueAt.LocalDateTime)
    {
        ReminderId = reminder.Id;
        Title = TitleArea.Title = "Edit reminder";
        SaveButton.Content = "Save";
        TitleBox.Text = reminder.Title;
        NoteBox.Text = reminder.Note ?? "";
        if (reminder.Kind == ReminderKind.Image && reminders.Store.ImagePath(reminder) is { } path && File.Exists(path))
        {
            LoadPicture(() => Images.Load(path));
        }
    }

    private EditorWindow(ReminderService reminders, CaptureRequest request, DateTime? due)
    {
        _reminders = reminders;
        _request = request;
        InitializeComponent();

        TimeBox.ItemsSource = Enumerable.Range(0, 48)
            .Select(i => When.FormatTime(DateTime.Today.AddMinutes(30 * i)))
            .ToArray();
        TimeBox.AddHandler(
            System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler(OnWhenEdited));
        FillQuickTimes(selectFirst: due is null);
        if (due is { } value)
        {
            SetWhen(value);
        }

        ShowRequest();
        PreviewKeyDown += OnPreviewKeyDown;
        DragOver += (_, e) =>
        {
            e.Effects = CanAttach && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Link : DragDropEffects.None;
            e.Handled = true;
        };
        Drop += (_, e) =>
        {
            if (CanAttach && e.Data.GetData(DataFormats.FileDrop) is string[] files)
            {
                Attach(new CaptureRequest { Kind = ReminderKind.File, Files = files });
            }
        };
        Loaded += (_, _) =>
        {
            TitleBox.Focus();
            TitleBox.SelectAll();
        };
    }

    /// <summary>The reminder being changed; null for a new one.</summary>
    public Guid? ReminderId { get; private set; }

    private bool CanAttach => ReminderId is null && _request.Kind == ReminderKind.Note;

    /// <summary>Loads the code and templates ahead of time, so that the first real dialog opens at once.</summary>
    public static void WarmUp(ReminderService reminders)
    {
        var window = new EditorWindow(reminders, new CaptureRequest());
        new WindowInteropHelper(window).EnsureHandle();
        window.Measure(new Size(460, 900));
        window.Close();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        // Open where the user is looking: at the mouse, but entirely on that monitor.
        if (!Native.GetCursorPos(out var mouse))
        {
            return;
        }

        var handle = new WindowInteropHelper(this).Handle;
        var work = Native.MonitorAt(mouse).Work;

        // Go to that monitor first, so that the size is measured at its scale.
        Move(work.Left, work.Top);
        Loaded += (_, _) =>
        {
            const int gap = 16;
            var dpi = VisualTreeHelper.GetDpi(this);
            var width = (int)(ActualWidth * dpi.DpiScaleX);
            var height = (int)(ActualHeight * dpi.DpiScaleY);
            Move(
                Math.Max(work.Left + gap, Math.Min(mouse.X - (width / 2), work.Right - width - gap)),
                Math.Max(work.Top + gap, Math.Min(mouse.Y - (height / 4), work.Bottom - height - gap)));
        };

        void Move(int x, int y)
        {
            const uint noZOrder = 0x4;
            Native.SetWindowPos(handle, IntPtr.Zero, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | noZOrder);
        }
    }

    private static CaptureRequest ToRequest(Reminder r) => new()
    {
        Kind = r.Kind,
        Text = r.Text,
        Files = r.Files,
        SourceApp = r.SourceApp,
        SourceUrl = r.SourceUrl,
    };

    private void ShowRequest()
    {
        var kind = _request.Kind;
        Preview.Visibility = Show(kind != ReminderKind.Note);
        TextPreview.Visibility = Show(kind == ReminderKind.Text);
        PicturePreview.Visibility = Show(kind == ReminderKind.Image);
        FileList.Visibility = Show(kind == ReminderKind.File);
        AttachButton.Visibility = Show(CanAttach);
        CapturedText.Text = _request.Text ?? "";
        if (kind != ReminderKind.Note)
        {
            TitleBox.PlaceholderText = _request.SuggestedTitle();
        }

        if (kind == ReminderKind.File)
        {
            LoadFiles(_request.Files);
        }

        var hasLink = ReminderService.IsWebAddress(_request.SourceUrl);
        SourceRow.Visibility = Show(hasLink || _request.SourceApp is not null || _request.Files.Count > MaxFilesShown);
        SourceLink.Visibility = Show(hasLink);
        SourceText.Visibility = Show(!hasLink);
        SourceLinkText.Text = _request.SourceUrl ?? "";
        SourceText.Text = _request.Files.Count > MaxFilesShown
            ? $"and {_request.Files.Count - MaxFilesShown} more"
            : $"From {_request.SourceApp}";

        static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;
    }

    private void LoadPicture(Func<BitmapSource> load) => _loading = LoadAsync(
        () =>
        {
            var image = Images.FitWithin(load(), Images.StoredSize, Images.StoredSize);
            return (image, Images.ToPng(image));
        },
        result => (Picture.Source, _picture) = result);

    private void LoadFiles(IReadOnlyList<string> files) => _loading = LoadAsync(
        () =>
        {
            var rows = files.Take(MaxFilesShown).Select(f => new FileRow(f, Images.ShellThumbnail(f, 96))).ToArray();
            var thumbnail = Images.ShellThumbnail(files[0], Images.IsPicture(files[0]) ? 720 : 256);
            return (rows, thumbnail is null ? null : Images.ToPng(thumbnail));
        },
        result => (FileList.ItemsSource, _picture) = result);

    private static async Task LoadAsync<T>(Func<T> load, Action<T> show)
    {
        try
        {
            show(await Task.Run(load));
        }
        catch (Exception e)
        {
            Log.Error("Preview", e); // The reminder still works without it.
        }
    }

    private void Attach(CaptureRequest request)
    {
        _request = request;
        ShowRequest();
        if (request.Image is not null)
        {
            LoadPicture(() => Images.Decode(request.Image));
        }
    }

    private void FillQuickTimes(bool selectFirst)
    {
        foreach (var choice in When.QuickTimes(DateTime.Now))
        {
            var chip = new RadioButton
            {
                Content = choice.Label,
                GroupName = "QuickTimes",
                Style = (Style)FindResource("Chip"),
                ToolTip = When.Describe(choice.At, DateTime.Now),
            };
            chip.Checked += (_, _) => SetWhen(choice.At);
            QuickTimes.Children.Add(chip);
        }

        if (selectFirst)
        {
            ((RadioButton)QuickTimes.Children[1]).IsChecked = true; // In 1 hour
        }
    }

    private void SetWhen(DateTime value)
    {
        _settingWhen = true;
        DateBox.SelectedDate = value.Date;
        TimeBox.Text = When.FormatTime(value);
        _settingWhen = false;
        _due = value;
        ShowSummary();
    }

    private void OnWhenEdited(object? sender, RoutedEventArgs e)
    {
        if (_settingWhen || Summary is null)
        {
            return;
        }

        DateTime? due = DateBox.SelectedDate is { } date && When.TryParseTime(TimeBox.Text, out var time)
            ? date.Date + time.ToTimeSpan()
            : null;
        if (due is not null && _due is not null && due == When.TruncateToMinute(_due.Value))
        {
            return; // The box echoes a value that was set from code.
        }

        foreach (RadioButton chip in QuickTimes.Children)
        {
            chip.IsChecked = false;
        }

        _due = due;
        ShowSummary();
    }

    private bool ShowSummary()
    {
        var now = DateTime.Now;
        var problem = _due is null ? "Enter a date and a time, such as 3:30 pm"
            : _due <= now ? "That time has already passed"
            : null;
        Summary.Text = problem ?? $"{When.Describe(_due!.Value, now)} · {When.DescribeWait(_due.Value - When.TruncateToMinute(now))}";
        Summary.SetResourceReference(
            System.Windows.Controls.TextBlock.ForegroundProperty,
            problem is null ? "TextFillColorSecondaryBrush" : "SystemFillColorCriticalBrush");
        return problem is null;
    }

    private async void OnSaveClick(object sender, RoutedEventArgs e)
    {
        var note = NoteBox.Text.Trim();
        var title = TitleBox.Text.Trim();
        var unchangedDue = ReminderId is { } own
            && _reminders.Store.Find(own) is { IsCompleted: false } saved
            && _due is not null && saved.DueAt.LocalDateTime == _due;

        // An overdue reminder may keep its time while its name or note is changed.
        if (!ShowSummary() && !unchangedDue)
        {
            TimeBox.Focus();
            return;
        }

        try
        {
            SaveButton.IsEnabled = false;
            await _loading; // Normally long finished.
            title = title.Length > 0 ? title
                : _request.Kind == ReminderKind.Note && note.Length > 0 ? CaptureRequest.FirstLine(note, 80)
                : _request.SuggestedTitle();
            if (ReminderId is { } id)
            {
                _reminders.Edit(id, title, note.Length == 0 ? null : note, _due!.Value);
            }
            else
            {
                _reminders.Create(_request, _picture, title, note.Length == 0 ? null : note, _due!.Value);
            }

            Close();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Save reminder", ex);
            SaveButton.IsEnabled = true;
            Summary.Text = $"Could not save: {ex.Message}";
            Summary.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush");
        }
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => Close();

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var control = Keyboard.Modifiers == ModifierKeys.Control;
        if (control && e.Key == Key.Enter)
        {
            e.Handled = true;
            OnSaveClick(this, e);
        }
        else if (control && e.Key == Key.V && CanAttach && (Clipboard.ContainsFileDropList() || Clipboard.ContainsImage()))
        {
            // Text goes into the box with the cursor, as anywhere else.
            e.Handled = AttachClipboard();
        }
    }

    private bool AttachClipboard()
    {
        if (ClipboardReader.Read() is not { } request)
        {
            return false;
        }

        Attach(request);
        return true;
    }

    private void OnAttachClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Attach to reminder", Multiselect = true };
        if (dialog.ShowDialog(this) == true)
        {
            Attach(new CaptureRequest { Kind = ReminderKind.File, Files = dialog.FileNames });
        }
    }

    private void OnFileClick(object sender, MouseButtonEventArgs e) =>
        ReminderService.OpenFile(((FileRow)((FrameworkElement)sender).DataContext).FullPath);

    private void OnPictureClick(object sender, MouseButtonEventArgs e)
    {
        // A new picture is not on disk yet.
        if (ReminderId is { } id && _reminders.Store.Find(id) is { } r && _reminders.Store.ImagePath(r) is { } path)
        {
            ReminderService.Start(path);
        }
    }

    private void OnSourceClick(object sender, RoutedEventArgs e)
    {
        if (ReminderService.IsWebAddress(_request.SourceUrl))
        {
            ReminderService.Start(_request.SourceUrl!);
        }
    }

    private sealed record FileRow(string FullPath, BitmapSource? Icon)
    {
        public string Name { get; } = new CaptureRequest { Kind = ReminderKind.File, Files = [FullPath] }.SuggestedTitle();

        public string Folder { get; } = Path.GetDirectoryName(FullPath) ?? "";
    }
}
