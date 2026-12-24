namespace CargoHub.Api.Services;

/// <summary>
/// Shared validation and date/offset helpers for collection endpoints.
/// Endpoint-specific filtering and allowed sort fields remain in each controller.
/// </summary>
public static class ListQueryOptions
{
    public const int DefaultPage = 1;
    public const int DefaultSize = 20;
    public const int MaximumPage = 1_000_000;
    public const int MaximumSize = 100;

    public static string? Validate(
        int page,
        int size,
        DateOnly? from = null,
        DateOnly? to = null)
    {
        if (page < 1 || page > MaximumPage)
            return "The page parameter must be between 1 and 1000000.";

        if (size < 1 || size > MaximumSize)
            return "The size parameter must be between 1 and 100.";

        if (from.HasValue && to.HasValue && from.Value > to.Value)
            return "The from date cannot be later than the to date.";

        return null;
    }

    public static bool IsValidSortDirection(string? sort) =>
        string.Equals(sort, "asc", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(sort, "desc", StringComparison.OrdinalIgnoreCase);

    public static bool IsDescending(string? sort) =>
        string.Equals(sort, "desc", StringComparison.OrdinalIgnoreCase);

    public static DateTimeOffset StartOfUtcDay(DateOnly date) =>
        new(date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));

    public static DateTimeOffset StartOfNextUtcDay(DateOnly date)
{
    if (date == DateOnly.MaxValue)
        return DateTimeOffset.MaxValue;

    return new DateTimeOffset(
        date.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
}

    public static int GetOffset(int page, int size) =>
        checked((page - 1) * size);
}
