using System.Globalization;
using Daikon.Core;

namespace Daikon.Tests;

public class WhenTests
{
    public WhenTests() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

    [Theory]
    [InlineData("3", 3, 0)]
    [InlineData("3pm", 15, 0)]
    [InlineData("3 p", 15, 0)]
    [InlineData("3:30 p.m.", 15, 30)]
    [InlineData("12am", 0, 0)]
    [InlineData("12 PM", 12, 0)]
    [InlineData("15:30", 15, 30)]
    [InlineData("1530", 15, 30)]
    [InlineData("930am", 9, 30)]
    [InlineData(" noon ", 12, 0)]
    [InlineData("midnight", 0, 0)]
    public void Reads_times(string input, int hour, int minute)
    {
        Assert.True(When.TryParseTime(input, out var time));
        Assert.Equal(new TimeOnly(hour, minute), time);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("25:00")]
    [InlineData("13pm")]
    [InlineData("0am")]
    [InlineData("9:75")]
    [InlineData("soon")]
    public void Rejects_what_is_not_a_time(string? input) => Assert.False(When.TryParseTime(input, out _));

    [Fact]
    public void Quick_times_are_always_ahead_and_have_distinct_labels()
    {
        var start = new DateTime(2026, 12, 21);
        for (var hour = 0; hour < 24 * 7; hour++)
        {
            var now = start.AddHours(hour).AddMinutes(59);
            var choices = When.QuickTimes(now);
            Assert.All(choices, c => Assert.True(c.At > now, $"{c.Label} at {now}"));
            Assert.Equal(choices.Count, choices.Select(c => c.Label).Distinct().Count());
        }
    }

    [Theory]
    [InlineData("2026-12-23 11:59", DueGroup.Overdue)]
    [InlineData("2026-12-23 12:01", DueGroup.Today)]
    [InlineData("2026-12-24 00:00", DueGroup.Tomorrow)]
    [InlineData("2026-12-25 09:00", DueGroup.ThisWeek)]
    [InlineData("2026-12-29 09:00", DueGroup.ThisWeek)]
    [InlineData("2026-12-30 09:00", DueGroup.Later)]
    public void Groups_by_day(string due, DueGroup expected) =>
        Assert.Equal(expected, When.GroupOf(Parse(due), Parse("2026-12-23 12:00")));

    [Theory]
    [InlineData("2026-12-23 15:30", "Today at 3:30 PM")]
    [InlineData("2026-12-22 15:30", "Yesterday at 3:30 PM")]
    [InlineData("2026-12-25 09:00", "Friday at 9:00 AM")]
    [InlineData("2027-01-04 09:00", "Jan 4, 2027 at 9:00 AM")]
    [InlineData("2026-12-01 09:00", "Dec 1 at 9:00 AM")]
    public void Describes_times(string value, string expected)
    {
        // Newer Windows culture data puts a narrow no-break space before AM/PM.
        var text = When.Describe(Parse(value), Parse("2026-12-23 12:00")).Replace('\u202f', ' ');
        Assert.Equal(expected, text);
    }

    [Theory]
    [InlineData(0.5, "in less than a minute")]
    [InlineData(1, "in 1 minute")]
    [InlineData(59.8, "in 1 hour")]
    [InlineData(180, "in 3 hours")]
    [InlineData(60 * 48, "in 2 days")]
    public void Describes_waits(double minutes, string expected) =>
        Assert.Equal(expected, When.DescribeWait(TimeSpan.FromMinutes(minutes)));

    private static DateTime Parse(string value) => DateTime.Parse(value, CultureInfo.InvariantCulture);
}
