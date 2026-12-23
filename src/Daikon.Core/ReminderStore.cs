using System.Text.Json;
using System.Text.Json.Serialization;

namespace Daikon.Core;

/// <summary>Thread-safe reminder list, saved as JSON after every change.</summary>
public sealed class ReminderStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly object _gate = new();
    private readonly string _path;
    private readonly string _attachments;
    private Dictionary<Guid, Reminder> _items;

    public ReminderStore(string directory)
    {
        _path = Path.Combine(directory, "reminders.json");
        _attachments = Path.Combine(directory, "attachments");
        Directory.CreateDirectory(_attachments);
        _items = Load();
    }

    /// <summary>Raised after a change was saved, on the thread that made the change.</summary>
    public event Action? Changed;

    public IReadOnlyList<Reminder> All()
    {
        lock (_gate)
        {
            return [.. _items.Values];
        }
    }

    public Reminder? Find(Guid id)
    {
        lock (_gate)
        {
            return _items.GetValueOrDefault(id);
        }
    }

    public string? ImagePath(Reminder reminder) =>
        reminder.ImageFile is null ? null : Path.Combine(_attachments, reminder.ImageFile);

    /// <summary>Saves a picture for a reminder and returns the value for <see cref="Reminder.ImageFile"/>.</summary>
    public string SaveImage(Guid id, byte[] png)
    {
        var name = $"{id:N}.png";
        File.WriteAllBytes(Path.Combine(_attachments, name), png);
        return name;
    }

    public void Add(Reminder reminder)
    {
        Mutate(items => items[reminder.Id] = reminder);
    }

    /// <summary>Applies a change. Returns the new value, or null if the reminder no longer exists.</summary>
    public Reminder? Update(Guid id, Func<Reminder, Reminder> change)
    {
        Reminder? result = null;
        Mutate(items =>
        {
            if (items.TryGetValue(id, out var current))
            {
                items[id] = result = change(current);
            }
        });
        return result;
    }

    public void Delete(IReadOnlyCollection<Guid> ids)
    {
        var images = new List<string>();
        Mutate(items =>
        {
            foreach (var id in ids)
            {
                if (items.Remove(id, out var removed) && ImagePath(removed) is { } image)
                {
                    images.Add(image);
                }
            }
        });

        foreach (var image in images)
        {
            try
            {
                File.Delete(image);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // A leftover picture is harmless; the reminder itself is gone.
            }
        }
    }

    private void Mutate(Action<Dictionary<Guid, Reminder>> change)
    {
        lock (_gate)
        {
            // Work on a copy so that a failed save leaves memory and disk in agreement.
            var next = new Dictionary<Guid, Reminder>(_items);
            change(next);
            Save(next);
            _items = next;
        }

        Changed?.Invoke();
    }

    private void Save(Dictionary<Guid, Reminder> items) =>
        AtomicFile.Write(_path, JsonSerializer.SerializeToUtf8Bytes(items.Values, Json));

    private Dictionary<Guid, Reminder> Load()
    {
        foreach (var path in new[] { _path, AtomicFile.BackupPath(_path) })
        {
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                var items = JsonSerializer.Deserialize<List<Reminder>>(File.ReadAllBytes(path), Json);
                if (items is not null)
                {
                    return items.ToDictionary(r => r.Id);
                }
            }
            catch (Exception e) when (e is JsonException or ArgumentException)
            {
                // Keep the damaged file for recovery by hand, then try the backup.
                File.Copy(path, $"{path}.damaged-{DateTime.Now:yyyyMMddHHmmss}", overwrite: true);
            }
        }

        return [];
    }
}
