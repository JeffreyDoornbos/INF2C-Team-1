using CargoHub.Api.Services;

namespace CargoHub.Api.Tests;

public class ListQueryOptionsTests
{
    [Fact]
    public void StartOfNextUtcDay_MaxValue_ReturnsDateTimeOffsetMaxValue()
    {
        // Arrange
        var date = DateOnly.MaxValue;

        // Act
        var result = ListQueryOptions.StartOfNextUtcDay(date);

        // Assert
        Assert.Equal(DateTimeOffset.MaxValue, result);
    }

    [Fact]
    public void StartOfNextUtcDay_NormalDate_ReturnsStartOfFollowingUtcDay()
    {
        // Arrange
        var date = new DateOnly(2025, 1, 31);
        var expected = new DateTimeOffset(
            2025, 2, 1, 0, 0, 0, TimeSpan.Zero);

        // Act
        var result = ListQueryOptions.StartOfNextUtcDay(date);

        // Assert
        Assert.Equal(expected, result);
    }
}