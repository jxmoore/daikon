using Daikon.Core;
using Microsoft.Toolkit.Uwp.Notifications;
using Windows.UI.Notifications;

namespace Daikon.Integration;

/// <summary>Windows notifications for due reminders, and the answers that come back from their buttons.</summary>
public sealed class Notifier
{
    private const string Group = "reminders";
    private const string SnoozeInput = "snooze";
    private const int DefaultSnooze = 10;

    private static readonly (int Minutes, string Label)[] SnoozeChoices =
    [
        (5, "5 minutes"),
        (DefaultSnooze, "10 minutes"),
        (30, "30 minutes"),
        (60, "1 hour"),
        (60 * 24, "1 day"),
    ];

    private readonly ReminderStore _store;
    private readonly string _pictures = Path.Combine(AppPaths.Data, "notification-pictures");

    public Notifier(ReminderStore store)
    {
        _store = store;
        Directory.CreateDirectory(_pictures);

        // This registers Daikon with Windows, so it must run early: a click on a notification can start the app.
        ToastNotificationManagerCompat.OnActivated += OnActivated;
    }

    /// <summary>All three are raised on a background thread.</summary>
    public event Action<Guid>? CompleteRequested;

    public event Action<Guid, TimeSpan>? SnoozeRequested;

    public event Action<Guid>? OpenRequested;

    public event Action<Guid>? OpenContentRequested;

    public static void Uninstall()
    {
        try
        {
            ToastNotificationManagerCompat.Uninstall();
        }
        catch (Exception e)
        {
            Log.Error("Notification cleanup", e);
        }
    }

    /// <summary>False when notifications for Daikon are turned off in Windows.</summary>
    public static bool IsEnabled()
    {
        try
        {
            return ToastNotificationManagerCompat.CreateToastNotifier().Setting == NotificationSetting.Enabled;
        }
        catch (Exception)
        {
            return true; // Unknown until the first notification was shown; do not raise a false alarm.
        }
    }

    public void Show(Reminder reminder)
    {
        var builder = new ToastContentBuilder()
            .SetToastScenario(ToastScenario.Reminder) // Stays on screen until the user answers.
            .AddArgument("id", reminder.Id.ToString("N"))
            .AddArgument("action", "open")
            .AddText(reminder.Title, hintMaxLines: 2);

        if (!string.IsNullOrWhiteSpace(reminder.Note))
        {
            builder.AddText(Shorten(reminder.Note, 400));
        }

        switch (reminder.Kind)
        {
            case ReminderKind.Text when !string.IsNullOrWhiteSpace(reminder.Text) && reminder.Text != reminder.Title:
                builder.AddText($"“{Shorten(reminder.Text, 400)}”");
                break;
            case ReminderKind.File when reminder.Files.Count > 0:
                builder.AddText(reminder.Files.Count == 1
                    ? reminder.Files[0]
                    : $"{reminder.Files.Count} files in {Path.GetDirectoryName(reminder.Files[0])}");
                break;
        }

        if (PreparePicture(reminder) is { } picture)
        {
            if (reminder.Kind == ReminderKind.File && !Images.IsPicture(reminder.Files[0]))
            {
                builder.AddAppLogoOverride(new Uri(picture)); // A document icon looks lost at full width.
            }
            else
            {
                builder.AddInlineImage(new Uri(picture));
            }
        }

        var now = DateTime.Now;
        var due = reminder.DueAt.LocalDateTime;
        var origin = reminder.SourceApp is null ? "" : $"From {reminder.SourceApp}";
        var late = now - due > TimeSpan.FromMinutes(2) ? $"Was due {When.Describe(due, now)}" : "";
        var footer = string.Join(" · ", new[] { late, origin }.Where(s => s.Length > 0));
        if (footer.Length > 0)
        {
            builder.AddAttributionText(footer);
        }

        builder.AddComboBox(
            SnoozeInput,
            "Snooze for",
            DefaultSnooze.ToString(),
            SnoozeChoices.Select(c => (c.Minutes.ToString(), c.Label)).ToArray());
        builder.AddButton(new ToastButton("Mark as complete", Argument(reminder, "complete")).SetBackgroundActivation());
        builder.AddButton(new ToastButton("Snooze", Argument(reminder, "snooze")).SetBackgroundActivation());
        if (reminder.Files.Count > 0)
        {
            builder.AddButton(new ToastButton("Open file", Argument(reminder, "content")));
        }
        else if (reminder.SourceUrl is not null)
        {
            builder.AddButton(new ToastButton("Open page", Argument(reminder, "content")));
        }

        builder.Show(toast =>
        {
            // Showing the same tag again replaces the notification instead of adding a second one.
            toast.Tag = reminder.Id.ToString("N");
            toast.Group = Group;
        });
    }

    /// <summary>Takes a notification down after the reminder was handled somewhere else.</summary>
    public void Clear(Guid id)
    {
        try
        {
            ToastNotificationManagerCompat.History.Remove(id.ToString("N"), Group);
        }
        catch (Exception e)
        {
            Log.Error("Clear notification", e);
        }

        try
        {
            File.Delete(PicturePath(id));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Overwritten or removed at the next opportunity.
        }
    }

    private static string Argument(Reminder reminder, string action) =>
        new ToastArguments { ["id"] = reminder.Id.ToString("N"), ["action"] = action }.ToString();

    private static string Shorten(string text, int maxLength)
    {
        text = text.Trim();
        return text.Length <= maxLength ? text : text[..(maxLength - 1)].TrimEnd() + "…";
    }

    private void OnActivated(ToastNotificationActivatedEventArgsCompat e)
    {
        try
        {
            var arguments = ToastArguments.Parse(e.Argument);
            if (!arguments.TryGetValue("id", out string value) || !Guid.TryParse(value, out var id))
            {
                return;
            }

            arguments.TryGetValue("action", out string action);
            switch (action)
            {
                case "complete":
                    CompleteRequested?.Invoke(id);
                    break;
                case "snooze":
                    var minutes = e.UserInput.TryGetValue(SnoozeInput, out var input)
                        && int.TryParse(input as string, out var chosen) ? chosen : DefaultSnooze;
                    SnoozeRequested?.Invoke(id, TimeSpan.FromMinutes(minutes));
                    break;
                case "content":
                    OpenContentRequested?.Invoke(id);
                    break;
                default:
                    OpenRequested?.Invoke(id);
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Error("Notification answer", ex);
        }
    }

    private string PicturePath(Guid id) => Path.Combine(_pictures, $"{id:N}.png");

    /// <summary>Windows drops large pictures from notifications without a word, so show a small copy.</summary>
    private string? PreparePicture(Reminder reminder)
    {
        if (_store.ImagePath(reminder) is not { } source || !File.Exists(source))
        {
            return null;
        }

        try
        {
            var target = PicturePath(reminder.Id);
            File.WriteAllBytes(target, Images.ToPng(Images.FitWithin(Images.Load(source), 720, 480)));
            return target;
        }
        catch (Exception e)
        {
            Log.Error("Notification picture", e);
            return null; // The reminder matters more than its picture.
        }
    }
}
