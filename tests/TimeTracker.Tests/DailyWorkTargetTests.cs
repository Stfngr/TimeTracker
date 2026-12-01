using TimeTracker.Core;
using Xunit;

namespace TimeTracker.Tests;

public sealed class DailyWorkTargetTests
{
    [Theory]
    [InlineData("7,75", 7, 45)]
    [InlineData(" 7.75 ", 7, 45)]
    [InlineData("8", 8, 0)]
    [InlineData("24,00", 24, 0)]
    public void ParsesIndustrialHours(string text, int hours, int minutes)
    {
        Assert.True(DailyWorkTarget.TryParse(text, out var target));
        Assert.Equal(TimeSpan.FromHours(hours) + TimeSpan.FromMinutes(minutes), target?.Duration);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void BlankInputDisablesTarget(string text)
    {
        Assert.True(DailyWorkTarget.TryParse(text, out var target));
        Assert.Null(target);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("0")]
    [InlineData("24,01")]
    [InlineData("7,752")]
    [InlineData("7:45")]
    [InlineData("7.000,00")]
    [InlineData("abc")]
    public void RejectsInvalidTargets(string text)
    {
        Assert.False(DailyWorkTarget.TryParse(text, out var target));
        Assert.Null(target);
    }

    [Theory]
    [InlineData(0, 435, "−0,50")]
    [InlineData(2, 465, "0,00")]
    [InlineData(4, 480, "+0,25")]
    public void DisplaysSignedBalanceOnWeekdays(int daysFromMonday, int minutesWorked, string expected)
    {
        Assert.True(DailyWorkTarget.TryParse("7,75", out var target));
        var day = new DateOnly(2026, 11, 30).AddDays(daysFromMonday);
        var balance = target!.BalanceFor(day, TimeSpan.FromMinutes(minutesWorked));
        Assert.NotNull(balance);
        Assert.Equal(expected, WorkCalendar.SignedIndustrialHours(balance.Value));
    }

    [Theory]
    [InlineData(5, 0)]
    [InlineData(6, 60)]
    public void HasNoBalanceAtWeekends(int daysFromMonday, int minutesWorked)
    {
        Assert.True(DailyWorkTarget.TryParse("7,75", out var target));
        var day = new DateOnly(2026, 11, 30).AddDays(daysFromMonday);
        Assert.Null(target!.BalanceFor(day, TimeSpan.FromMinutes(minutesWorked)));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void BalancesRoundedToZeroHaveNoSign(int seconds)
    {
        Assert.Equal("0,00", WorkCalendar.SignedIndustrialHours(TimeSpan.FromSeconds(seconds)));
    }
}
