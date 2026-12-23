using Daikon.Core;

namespace Daikon.Tests;

public class ReminderStoreTests : TempDirectory
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 12, 0, 0, TimeSpan.FromHours(-5));

    [Fact]
    public void Reminders_survive_a_restart()
    {
        var reminder = new Reminder
        {
            Kind = ReminderKind.File,
            Title = "Invoice",
            Note = "Pay — it’s due",
            Files = [@"C:\docs\invoice.pdf"],
            CreatedAt = Now,
            DueAt = Now.AddHours(1),
        };
        new ReminderStore(Dir).Add(reminder);

        var loaded = Assert.Single(new ReminderStore(Dir).All());
        Assert.Equal(reminder.Files, loaded.Files);
        Assert.Equal(reminder, loaded with { Files = reminder.Files });
    }

    [Fact]
    public void Falls_back_to_the_backup_and_keeps_the_damaged_file()
    {
        var store = new ReminderStore(Dir);
        store.Add(new Reminder { Title = "first" });
        store.Add(new Reminder { Title = "second" });
        File.WriteAllText(Path.Combine(Dir, "reminders.json"), "[{ \"Title\": ");

        Assert.Equal("first", Assert.Single(new ReminderStore(Dir).All()).Title);
        Assert.Single(Directory.GetFiles(Dir, "*.damaged-*"));
    }

    [Fact]
    public async Task Saves_even_if_another_program_holds_the_file_for_a_moment()
    {
        var store = new ReminderStore(Dir);
        store.Add(new Reminder { Title = "first" });
        var held = new FileStream(Path.Combine(Dir, "reminders.json"), FileMode.Open, FileAccess.Read, FileShare.Read);
        var saving = Task.Run(() => store.Add(new Reminder { Title = "second" }));
        await Task.Delay(80);
        Assert.False(saving.IsCompleted);
        await held.DisposeAsync();
        await saving;
        Assert.Equal(2, new ReminderStore(Dir).All().Count);
    }

    [Fact]
    public void Deleting_removes_the_picture_too()
    {
        var store = new ReminderStore(Dir);
        var id = Guid.NewGuid();
        var reminder = new Reminder { Id = id, ImageFile = store.SaveImage(id, [1, 2, 3]) };
        store.Add(reminder);
        Assert.True(File.Exists(store.ImagePath(reminder)));

        store.Delete([id]);

        Assert.Empty(store.All());
        Assert.False(File.Exists(store.ImagePath(reminder)));
    }

    [Fact]
    public void Rescheduling_clears_the_shown_and_completed_marks()
    {
        var reminder = new Reminder { NotifiedAt = Now, CompletedAt = Now }.Reschedule(Now.AddDays(1));
        Assert.Null(reminder.NotifiedAt);
        Assert.False(reminder.IsCompleted);
    }
}
