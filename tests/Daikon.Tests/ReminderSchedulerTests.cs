using Daikon.Core;
using Microsoft.Extensions.Time.Testing;

namespace Daikon.Tests;

public class ReminderSchedulerTests : TempDirectory
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero));
    private readonly ReminderStore _store;
    private readonly List<string> _shown = [];
    private ReminderScheduler _scheduler;

    public ReminderSchedulerTests()
    {
        _store = new ReminderStore(Dir);
        _scheduler = Create();
    }

    [Fact]
    public void Shows_once_at_the_due_time()
    {
        _scheduler.Start();
        Add("tea", TimeSpan.FromMinutes(10));

        _time.Advance(TimeSpan.FromMinutes(9.9));
        Assert.Empty(_shown);
        _time.Advance(TimeSpan.FromMinutes(0.1));
        Assert.Equal(["tea"], _shown);
        _time.Advance(TimeSpan.FromHours(5));
        Assert.Equal(["tea"], _shown);
    }

    [Fact]
    public void Shows_missed_reminders_at_start_oldest_first()
    {
        Add("newer", TimeSpan.FromHours(-1));
        Add("older", TimeSpan.FromDays(-2));
        _scheduler.Start();
        Assert.Equal(["older", "newer"], _shown);
    }

    [Fact]
    public void Holds_back_while_paused()
    {
        _scheduler.Start();
        Add("locked", TimeSpan.FromMinutes(1));
        _scheduler.Pause();
        _time.Advance(TimeSpan.FromHours(1));
        Assert.Empty(_shown);
        _scheduler.Resume();
        Assert.Equal(["locked"], _shown);
    }

    [Fact]
    public void Shows_unanswered_reminders_again_after_a_restart_but_not_completed_ones()
    {
        _scheduler.Start();
        var done = Add("done", TimeSpan.FromMinutes(1));
        Add("ignored", TimeSpan.FromMinutes(2));
        _time.Advance(TimeSpan.FromMinutes(3));
        _store.Update(done, r => r.Complete(_time.GetUtcNow()));
        _scheduler.Dispose();
        _shown.Clear();

        _scheduler = Create();
        _scheduler.Start();
        Assert.Equal(["ignored"], _shown);
    }

    [Fact]
    public void Snoozed_reminder_shows_again()
    {
        _scheduler.Start();
        var id = Add("nap", TimeSpan.FromMinutes(1));
        _time.Advance(TimeSpan.FromMinutes(1));
        _store.Update(id, r => r.Reschedule(_time.GetUtcNow().AddMinutes(10)));
        _time.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal(["nap", "nap"], _shown);
    }

    [Fact]
    public void Tries_again_when_showing_fails()
    {
        var failures = 1;
        _scheduler.Dispose();
        _scheduler = new ReminderScheduler(_store, _time, r =>
        {
            if (failures-- > 0)
            {
                throw new InvalidOperationException("The notification platform is not ready.");
            }

            _shown.Add(r.Title);
        });
        _scheduler.Start();
        Add("retry", TimeSpan.FromMinutes(1));
        _time.Advance(TimeSpan.FromMinutes(1));
        Assert.Empty(_shown);
        _time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(["retry"], _shown);
    }

    [Fact]
    public void Clock_moved_forward_is_noticed_by_a_check()
    {
        _scheduler.Start();
        Add("clock", TimeSpan.FromDays(3));
        _time.SetUtcNow(_time.GetUtcNow().AddDays(4));
        _scheduler.Check();
        Assert.Equal(["clock"], _shown);
    }

    public override void Dispose()
    {
        _scheduler.Dispose();
        base.Dispose();
    }

    private ReminderScheduler Create() => new(_store, _time, r => _shown.Add(r.Title));

    private Guid Add(string title, TimeSpan fromNow)
    {
        var reminder = new Reminder { Title = title, DueAt = _time.GetUtcNow() + fromNow };
        _store.Add(reminder);
        return reminder.Id;
    }
}
