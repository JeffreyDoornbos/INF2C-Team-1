namespace CargoHub.Api.Performance;

public static class PerformanceClassifier
{
    public static bool IsSlow(long elapsedTicks, long frequency)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(elapsedTicks);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frequency);
        return (decimal)elapsedTicks * 1000 > 300m * frequency;
    }
}
