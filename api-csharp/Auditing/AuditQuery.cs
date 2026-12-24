
using System.Globalization;
using System.Text.RegularExpressions;

namespace CargoHub.Api.Auditing;

public sealed record AuditQuery(
    DateTimeOffset From,
    DateTimeOffset To,
    int Page,
    int Size,
    string Sort,
    string SortBy)
{
    public static bool IsValidSortBy(string? sortBy) =>
        sortBy?.ToLowerInvariant() is
            "timestamp" or "requestid" or "httpmethod" or "endpoint" or
            "accountid" or "statuscode" or "event" or "durationms";

    public static bool TryCreate(
        string? from,
        string? to,
        string? page,
        string? size,
        string? sort,
        string? sortBy,
        out AuditQuery? query)
    {
        query = null;

        if (!Instant(from, out var start) ||
            !Instant(to, out var end) ||
            start > end ||
            end - start > TimeSpan.FromDays(31))
            return false;

        if (!Positive(page, 1, out var p) ||
            !Positive(size, 50, out var s) ||
            s > 200)
            return false;

        var direction = sort ?? "asc";
        var field = sortBy ?? "timestamp";

        if (!direction.Equals("asc", StringComparison.OrdinalIgnoreCase) &&
            !direction.Equals("desc", StringComparison.OrdinalIgnoreCase))
            return false;

        if (!IsValidSortBy(field))
            return false;

        query = new(start, end, p, s, direction.ToLowerInvariant(), field.ToLowerInvariant());
        return true;
    }

    private static bool Positive(string? value, int fallback, out int result)
    {
        result = fallback;
        return value is null ||
            (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out result) && result > 0);
    }

    private static bool Instant(string? value, out DateTimeOffset result)
    {
        result = default;
        return value is not null && value.Length <= 40
            && Regex.IsMatch(value, @"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|[+-]\d{2}:\d{2})\z")
            && DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out result)
            && Normalize(ref result);
    }

    private static bool Normalize(ref DateTimeOffset value)
    {
        value = value.ToUniversalTime();
        return true;
    }
}
