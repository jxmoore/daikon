using System.Windows;
using System.Windows.Media.Imaging;
using Daikon.Core;
using Wpf.Ui.Controls;

namespace Daikon.Views;

/// <summary>One row in the main window.</summary>
public sealed class ReminderItem
{
    public ReminderItem(Reminder reminder, BitmapSource? thumbnail, DateTime now)
    {
        Reminder = reminder;
        Thumbnail = thumbnail;
        var due = reminder.DueAt.LocalDateTime;
        var group = When.GroupOf(due, now);
        IsOverdue = !reminder.IsCompleted && group == DueGroup.Overdue;
        Group = reminder.IsCompleted ? "Completed" : group switch
        {
            DueGroup.Overdue => "Waiting for you",
            DueGroup.Today => "Today",
            DueGroup.Tomorrow => "Tomorrow",
            DueGroup.ThisWeek => "Next 7 days",
            _ => "Later",
        };
        DueText = reminder.CompletedAt is { } done
            ? $"Completed {When.Describe(done.LocalDateTime, now)}"
            : group == DueGroup.Today
                ? $"{When.FormatTime(due)} · {When.DescribeWait(due - When.TruncateToMinute(now))}"
                : When.Describe(due, now);

        var content = reminder.Kind switch
        {
            ReminderKind.Text => reminder.Text,
            ReminderKind.File => reminder.Files.Count == 1
                ? reminder.Files[0]
                : $"{reminder.Files.Count} files in {Path.GetDirectoryName(reminder.Files.FirstOrDefault() ?? "")}",
            _ => null,
        };
        var details = new[] { reminder.Note, content }
            .Where(s => !string.IsNullOrWhiteSpace(s) && s.Trim() != reminder.Title)
            .Select(s => string.Join(' ', s!.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
        Details = string.Join(" · ", details);
    }

    public Reminder Reminder { get; }

    public string Title => Reminder.Title;

    public string Details { get; }

    public string DueText { get; }

    public string Group { get; }

    public bool IsOverdue { get; }

    public BitmapSource? Thumbnail { get; }

    public SymbolRegular Symbol => Reminder.Kind switch
    {
        ReminderKind.Text => SymbolRegular.TextQuote24,
        ReminderKind.Image => SymbolRegular.Image24,
        ReminderKind.File => SymbolRegular.Document24,
        _ => SymbolRegular.Alert24,
    };

    public Visibility DetailsVisibility => Details.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    public Visibility SymbolVisibility => Thumbnail is null ? Visibility.Visible : Visibility.Collapsed;

    public Visibility OpenVisibility => Reminder.IsCompleted ? Visibility.Collapsed : Visibility.Visible;

    public Visibility ReopenVisibility => Reminder.IsCompleted ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Read by screen readers.</summary>
    public override string ToString() => $"{Title}, {DueText}";
}
