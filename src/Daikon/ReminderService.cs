using System.ComponentModel;
using System.Diagnostics;
using Daikon.Core;
using Daikon.Integration;

namespace Daikon;

/// <summary>What the user can do with reminders, from the windows and from notifications alike.</summary>
public sealed class ReminderService(ReminderStore store, Notifier notifier)
{
    public ReminderStore Store => store;

    public void Create(CaptureRequest request, byte[]? picture, string title, string? note, DateTime due)
    {
        var id = Guid.NewGuid();
        store.Add(new Reminder
        {
            Id = id,
            Kind = request.Kind,
            Title = title,
            Note = note,
            Text = request.Kind == ReminderKind.Text ? request.Text : null,
            Files = request.Files,
            ImageFile = picture is null ? null : store.SaveImage(id, picture),
            SourceApp = request.SourceApp,
            SourceUrl = IsWebAddress(request.SourceUrl) ? request.SourceUrl : null,
            CreatedAt = DateTimeOffset.Now,
            DueAt = ToOffset(due),
        });
    }

    public void Edit(Guid id, string title, string? note, DateTime due)
    {
        var dueAt = ToOffset(due);
        store.Update(id, r =>
        {
            var edited = r with { Title = title, Note = note };
            return r.DueAt == dueAt && !r.IsCompleted ? edited : edited.Reschedule(dueAt);
        });
        notifier.Clear(id);
    }

    public void Complete(Guid id)
    {
        store.Update(id, r => r.Complete(DateTimeOffset.Now));
        notifier.Clear(id);
    }

    public void Snooze(Guid id, DateTime until)
    {
        store.Update(id, r => r.Reschedule(ToOffset(until)));
        notifier.Clear(id);
    }

    /// <summary>Returns an action that brings the reminder back, picture included.</summary>
    public Action Delete(Guid id)
    {
        if (store.Find(id) is not { } reminder)
        {
            return () => { };
        }

        var path = store.ImagePath(reminder);
        var picture = path is not null && File.Exists(path) ? File.ReadAllBytes(path) : null;
        store.Delete([id]);
        notifier.Clear(id);
        return () =>
        {
            if (picture is not null)
            {
                store.SaveImage(id, picture);
            }

            store.Add(reminder);
        };
    }

    public void DeleteCompleted() =>
        store.Delete([.. store.All().Where(r => r.IsCompleted).Select(r => r.Id)]);

    public void OpenContent(Guid id)
    {
        if (store.Find(id) is not { } reminder)
        {
            return;
        }

        if (reminder.Files.Count > 0)
        {
            OpenFile(reminder.Files[0]);
        }
        else if (reminder.Kind == ReminderKind.Image && reminder.SourceUrl is null && store.ImagePath(reminder) is { } image)
        {
            Start(image);
        }
        else if (IsWebAddress(reminder.SourceUrl))
        {
            Start(reminder.SourceUrl!);
        }
    }

    public static void OpenFile(string path)
    {
        if (File.Exists(path) || Directory.Exists(path))
        {
            Start(path);
        }
        else if (Path.GetDirectoryName(path) is { } folder && Directory.Exists(folder))
        {
            Start(folder); // Moved or renamed: the folder is the best place to look for it.
        }
    }

    public static bool IsWebAddress(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme is "http" or "https");

    public static void Start(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e) when (e is Win32Exception or FileNotFoundException)
        {
            Log.Error("Open", e);
        }
    }

    private static DateTimeOffset ToOffset(DateTime local) => new(DateTime.SpecifyKind(local, DateTimeKind.Local));
}
