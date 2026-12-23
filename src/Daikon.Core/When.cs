using System.Globalization;
using System.Text.RegularExpressions;

namespace Daikon.Core;

public sealed record QuickTime(string Label, DateTime At);

public enum DueGroup
{
    Overdue,
    Today,
    Tomorrow,
    ThisWeek,
    Later,
}

/// <summary>Everything about reading and writing times the way people do. All values are local time.</summary>
public static partial class When
{
    private static readonly TimeOnly Morning = new(9, 0);
    private static readonly TimeOnly Evening = new(18, 0);

    /// <summary>One-click choices that make sense at the given moment.</summary>
    public static IReadOnlyList<QuickTime> QuickTimes(DateTime now)
    {
        var minute = TruncateToMinute(now);
        var today = DateOnly.FromDateTime(now);
        var choices = new List<QuickTime>
        {
            new("In 15 min", minute.AddMinutes(15)),
            new("In 1 hour", minute.AddHours(1)),
        };

        if (now.Hour < 16)
        {
            choices.Add(new("This evening", today.ToDateTime(Evening)));
        }
        else
        {
            choices.Add(new("In 3 hours", minute.AddHours(3)));
        }

        choices.Add(new("Tomorrow morning", today.AddDays(1).ToDateTime(Morning)));

        var untilMonday = ((int)DayOfWeek.Monday - (int)today.DayOfWeek + 7) % 7;
        if (untilMonday == 0)
        {
            untilMonday = 7;
        }

        if (untilMonday > 1)
        {
            choices.Add(new("Monday", today.AddDays(untilMonday).ToDateTime(Morning)));
        }

        choices.Add(new("In a week", today.AddDays(7).ToDateTime(Morning)));
        return choices;
    }

    public static DateTime TruncateToMinute(DateTime value) =>
        new(value.Year, value.Month, value.Day, value.Hour, value.Minute, 0, value.Kind);

    /// <summary>Reads "3", "3pm", "3:30 p.m.", "15:30", "1530", "noon" and "midnight".</summary>
    public static bool TryParseTime(string? input, out TimeOnly time)
    {
        time = default;
        var text = (input ?? "").Trim().ToLowerInvariant();
        switch (text)
        {
            case "noon":
                time = new TimeOnly(12, 0);
                return true;
            case "midnight":
                time = new TimeOnly(0, 0);
                return true;
        }

        var match = TimePattern().Match(text);
        if (!match.Success)
        {
            // Languages whose AM/PM markers or separators differ from the pattern above.
            return TimeOnly.TryParse(text, CultureInfo.CurrentCulture, DateTimeStyles.None, out time);
        }

        var hour = int.Parse(match.Groups["h"].Value, CultureInfo.InvariantCulture);
        var minute = match.Groups["m"].Success
            ? int.Parse(match.Groups["m"].Value, CultureInfo.InvariantCulture)
            : 0;

        if (match.Groups["ap"].Success)
        {
            if (hour is < 1 or > 12)
            {
                return false;
            }

            hour = (hour % 12) + (match.Groups["ap"].Value == "p" ? 12 : 0);
        }

        if (hour > 23 || minute > 59)
        {
            return false;
        }

        time = new TimeOnly(hour, minute);
        return true;
    }

    public static DueGroup GroupOf(DateTime due, DateTime now)
    {
        if (due <= now)
        {
            return DueGroup.Overdue;
        }

        return (due.Date - now.Date).Days switch
        {
            0 => DueGroup.Today,
            1 => DueGroup.Tomorrow,
            < 7 => DueGroup.ThisWeek,
            _ => DueGroup.Later,
        };
    }

    public static string FormatTime(DateTime value) => value.ToString("t", CultureInfo.CurrentCulture);

    /// <summary>"Today at 3:30 PM", "Friday at 9:00 AM", "Jan 4 at 9:00 AM", "Jan 4, 2028 at 9:00 AM".</summary>
    public static string Describe(DateTime value, DateTime now)
    {
        var day = (value.Date - now.Date).Days switch
        {
            -1 => "Yesterday",
            0 => "Today",
            1 => "Tomorrow",
            > 1 and < 7 => value.ToString("dddd", CultureInfo.CurrentCulture),
            _ => value.ToString(
                value.Year == now.Year ? "MMM d" : "MMM d, yyyy", CultureInfo.CurrentCulture),
        };
        return $"{day} at {FormatTime(value)}";
    }

    /// <summary>"in 5 minutes", "in 3 hours", "in 2 days".</summary>
    public static string DescribeWait(TimeSpan wait)
    {
        if (wait < TimeSpan.FromMinutes(1))
        {
            return "in less than a minute";
        }

        if (wait < TimeSpan.FromMinutes(59.5))
        {
            return Plural(Math.Round(wait.TotalMinutes), "minute");
        }

        return wait < TimeSpan.FromHours(23.5)
            ? Plural(Math.Round(wait.TotalHours), "hour")
            : Plural(Math.Round(wait.TotalDays), "day");

        static string Plural(double count, string unit) => $"in {count:0} {unit}{(count == 1 ? "" : "s")}";
    }

    [GeneratedRegex(@"^(?<h>\d{1,2})(?:[:.h]?(?<m>\d{2}))?\s*(?:(?<ap>[ap])\.?\s*(?:m\.?)?)?$")]
    private static partial Regex TimePattern();
}
