using System.Text.Json.Serialization;

namespace Daikon.Core;

public enum ReminderKind
{
    Note,
    Text,
    Image,
    File,
}

/// <summary>A saved reminder. Immutable: change one through <see cref="ReminderStore.Update"/>.</summary>
public sealed record Reminder
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public ReminderKind Kind { get; init; }
    public string Title { get; init; } = "";
    public string? Note { get; init; }

    /// <summary>The highlighted text, for <see cref="ReminderKind.Text"/>.</summary>
    public string? Text { get; init; }

    /// <summary>File name, inside the attachments folder, of the captured picture or file thumbnail.</summary>
    public string? ImageFile { get; init; }

    /// <summary>Full paths, for <see cref="ReminderKind.File"/>.</summary>
    public IReadOnlyList<string> Files { get; init; } = [];

    public string? SourceApp { get; init; }
    public string? SourceUrl { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset DueAt { get; init; }

    /// <summary>When the notification was shown for the current <see cref="DueAt"/>; null until then.</summary>
    public DateTimeOffset? NotifiedAt { get; init; }

    public DateTimeOffset? CompletedAt { get; init; }

    [JsonIgnore]
    public bool IsCompleted => CompletedAt is not null;

    /// <summary>The notification was shown, and the user has neither completed nor snoozed it.</summary>
    [JsonIgnore]
    public bool IsAwaitingAction => !IsCompleted && NotifiedAt is not null;

    public Reminder Complete(DateTimeOffset now) => this with { CompletedAt = now };

    public Reminder Reopen() => this with { CompletedAt = null };

    /// <summary>Moves the reminder, so that it notifies again at the new time.</summary>
    public Reminder Reschedule(DateTimeOffset dueAt) =>
        this with { DueAt = dueAt, NotifiedAt = null, CompletedAt = null };
}
