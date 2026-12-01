using Aurora;

namespace Aurora.Tests;

public class ReceiptTests
{
    [Theory]
    [InlineData("Quanto recebi hoje?", true)]
    [InlineData("QUANTO RECEBI HOJE?", true)]
    [InlineData("Quanto vendi hoje?", false)]
    [InlineData("Quanto recebi ontem?", false)]
    public void Recognizes_supported_question(string message, bool expected) =>
        Assert.Equal(expected, SimulatedPlanner.IsTodayQuestion(message));

    [Theory]
    [InlineData("2026-12-01T02:59:59Z", "2026-11-30")]
    [InlineData("2026-12-01T03:00:00Z", "2026-12-01")]
    public void Uses_business_date(string utc, string date)
    {
        var clock = new BusinessClock(new FixedTime(DateTimeOffset.Parse(utc)));
        Assert.Equal(DateOnly.Parse(date), clock.Today);
    }

    [Theory]
    [InlineData("2028-02-01", "2028-02-29")]
    [InlineData("2026-12-31", "2026-12-31")]
    [InlineData("2027-01-01", "2027-01-31")]
    public void Month_end_is_inclusive(string date, string expected) =>
        Assert.Equal(DateOnly.Parse(expected), Agenda.MonthEnd(DateOnly.Parse(date)));

    private sealed class FixedTime(DateTimeOffset utc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utc;
    }
}
