using System.Globalization;
using ByteOracle.Application.Records;

namespace ByteOracle.Application.Tests;

public sealed class PartialDateTests
{
    [Theory]
    [InlineData("1971", "1971")]
    [InlineData("1971-03", "1971-03")]
    [InlineData("1971-3", "1971-03")]
    [InlineData("1971-03-02", "1971-03-02")]
    [InlineData("02.03.1971", "1971-03-02")]
    [InlineData("2.3.1971", "1971-03-02")]
    [InlineData("03.1971", "1971-03")]
    [InlineData(" 1971 ", "1971")]
    public void Parses_full_and_partial_dates(string input, string iso)
    {
        Assert.True(PartialDate.TryParse(input, out var date));
        Assert.Equal(iso, date.ToIso());
    }

    [Theory]
    [InlineData("")]
    [InlineData("spring")]
    [InlineData("1971-13")]
    [InlineData("31.02.1971")]
    [InlineData("71")]
    public void Rejects_non_dates(string input) => Assert.False(PartialDate.TryParse(input, out _));

    [Fact]
    public void Age_counts_completed_years()
    {
        var today = new DateOnly(2026, 11, 28);
        Assert.Equal(55, new PartialDate(1971, 3, 2).AgeOn(today));
        Assert.Equal(54, new PartialDate(1971, 12, 24).AgeOn(today));
        Assert.Equal(54, new PartialDate(1971).AgeOn(today)); // birthday may still be ahead: lower bound
        Assert.Equal(55, new PartialDate(1971, 11).AgeOn(new DateOnly(2026, 12, 1)));
    }

    [Fact]
    public void Formats_by_culture()
    {
        Assert.Equal("2 March 1971", new PartialDate(1971, 3, 2).Format(CultureInfo.GetCultureInfo("en-GB")));
        Assert.Equal("2. März 1971", new PartialDate(1971, 3, 2).Format(CultureInfo.GetCultureInfo("de-DE")));
        Assert.Equal("März 1971", new PartialDate(1971, 3).Format(CultureInfo.GetCultureInfo("de-DE")));
        Assert.Equal("1971", new PartialDate(1971).Format(CultureInfo.InvariantCulture));
    }
}
