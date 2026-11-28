using ByteOracle.Application.Records;

namespace ByteOracle.Application.Tests;

public sealed class GeoPointTests
{
    [Theory]
    [InlineData("54.31, 13.09", 54.31, 13.09)]
    [InlineData("54.31 N, 13.09 E", 54.31, 13.09)]
    [InlineData("13.09 E, 54.31 N", 54.31, 13.09)]
    [InlineData("-33.92 18.42", -33.92, 18.42)]
    [InlineData("33.92 S, 70.65 W", -33.92, -70.65)]
    [InlineData("54°18'36\"N 13°5'24\"E", 54.31, 13.09)]
    public void Reads_common_notations(string text, double lat, double lon)
    {
        Assert.True(GeoPoint.TryParse(text, out var p));
        Assert.Equal(lat, p.Latitude, 3);
        Assert.Equal(lon, p.Longitude, 3);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Vellmar")]
    [InlineData("95, 10")]
    [InlineData("10, 190")]
    [InlineData("54.31")]
    public void Rejects_what_is_not_a_position(string text) => Assert.False(GeoPoint.TryParse(text, out _));

    [Fact]
    public void Formats_with_hemispheres() =>
        Assert.Equal("33.9200 S, 70.6500 W", new GeoPoint(-33.92, -70.65).ToString());
}
