namespace Daikon.Core;

/// <summary>
/// Calls <c>notify</c> for each reminder whose time has come, including times that passed while the
/// app was not running, the PC was asleep or the session was locked.
/// </summary>
public sealed class ReminderScheduler : IDisposable
{
    // Timers do not advance while the PC sleeps and ignore clock changes, so never wait longer than this.
    private static readonly TimeSpan MaxWait = TimeSpan.FromMinutes(1);

    private readonly object _gate = new();
    private readonly ReminderStore _store;
    private readonly TimeProvider _time;
    private readonly Action<Reminder> _notify;
    private readonly Action<Exception> _onError;
    private readonly ITimer _timer;
    private bool _running;
    private bool _disposed;

    public ReminderScheduler(
        ReminderStore store, TimeProvider time, Action<Reminder> notify, Action<Exception>? onError = null)
    {
        _store = store;
        _time = time;
        _notify = notify;
        _onError = onError ?? (_ => { });
        _timer = time.CreateTimer(_ => Check(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _store.Changed += Rearm;
    }

    /// <summary>
    /// Begins delivery. Reminders that were shown before but never acted on are shown once more,
    /// because Windows drops old notifications at sign-out.
    /// </summary>
    public void Start()
    {
        lock (_gate)
        {
            _running = true;
            foreach (var reminder in _store.All().Where(r => r.IsAwaitingAction).OrderBy(r => r.DueAt))
            {
                TryNotify(reminder);
            }
        }

        Check();
    }

    /// <summary>Holds notifications back, for example while the session is locked.</summary>
    public void Pause()
    {
        lock (_gate)
        {
            _running = false;
        }
    }

    public void Resume()
    {
        lock (_gate)
        {
            _running = true;
        }

        Check();
    }

    /// <summary>Delivers everything that is due now, then waits for the next one.</summary>
    public void Check()
    {
        lock (_gate)
        {
            if (!_running || _disposed)
            {
                return;
            }

            var now = _time.GetUtcNow();
            var due = _store.All()
                .Where(r => !r.IsCompleted && r.NotifiedAt is null && r.DueAt <= now)
                .OrderBy(r => r.DueAt);

            foreach (var reminder in due)
            {
                if (!TryNotify(reminder))
                {
                    continue; // Still marked as not shown, so the next check tries again.
                }

                try
                {
                    // The user may already have snoozed it from the notification.
                    _store.Update(reminder.Id, r => r.DueAt == reminder.DueAt ? r with { NotifiedAt = now } : r);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    _onError(e);
                }
            }
        }

        Rearm();
    }

    public void Dispose()
    {
        _store.Changed -= Rearm;
        lock (_gate)
        {
            _disposed = true;
            _timer.Dispose();
        }
    }

    private bool TryNotify(Reminder reminder)
    {
        try
        {
            _notify(reminder);
            return true;
        }
        catch (Exception e)
        {
            _onError(e);
            return false;
        }
    }

    private void Rearm()
    {
        lock (_gate)
        {
            if (!_running || _disposed)
            {
                return;
            }

            var now = _time.GetUtcNow();
            var wait = MaxWait;
            foreach (var reminder in _store.All())
            {
                // One that is already due (just added, or failed to show) is tried again shortly.
                if (!reminder.IsCompleted && reminder.NotifiedAt is null)
                {
                    var until = reminder.DueAt - now;
                    if (until < wait)
                    {
                        wait = until > TimeSpan.Zero ? until : TimeSpan.FromSeconds(1);
                    }
                }
            }

            _timer.Change(wait, Timeout.InfiniteTimeSpan);
        }
    }
}
