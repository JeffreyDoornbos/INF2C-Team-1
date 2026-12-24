using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CargoHub.Api.AccessLogging;
using Microsoft.Extensions.Options;

namespace CargoHub.Api.Auditing;

public sealed record AuditPage(IReadOnlyList<AccessLogRecord> Data, int Page, int Size, int TotalCount, int TotalPages);
public sealed class AuditReadException : Exception;

public sealed class AuditLogReader
{
    private readonly string[] _directories;
    private const int MaxBytes = 32 * 1024 * 1024, MaxRecords = 100_000;

    public AuditLogReader(IOptions<AccessLogOptions> logs, IOptions<AuditOptions> audits, IHostEnvironment host)
    {
        _directories = new[] { logs.Value.Directory }.Concat(audits.Value.AdditionalDirectories)
            .Select(p => Path.GetFullPath(p, host.ContentRootPath)).Distinct(StringComparer.Ordinal).ToArray();
    }

    public async Task<AuditPage> ReadAsync(AuditQuery query, CancellationToken ct)
    {
        var matches = new List<(AccessLogRecord Record, string Tie)>();
        var bytesRead = 0;
        var recordsRead = 0;
        try
        {
            for (var directoryIndex = 0; directoryIndex < _directories.Length; directoryIndex++)
            {
                var directory = _directories[directoryIndex];
                // No file yet is a valid empty local history; a missing peer mount is an outage.
                FileAttributes directoryAttributes;
                try { directoryAttributes = File.GetAttributes(directory); }
                catch (Exception e) when (directoryIndex == 0 && e is DirectoryNotFoundException or FileNotFoundException)
                { continue; }
                if ((directoryAttributes & FileAttributes.Directory) == 0
                    || (directoryAttributes & FileAttributes.ReparsePoint) != 0) throw new AuditReadException();
                foreach (var day in Enumerable.Range(0, (query.To.UtcDateTime.Date - query.From.UtcDateTime.Date).Days + 1)
                    .Select(offset => query.From.UtcDateTime.Date.AddDays(offset)))
                {
                    ct.ThrowIfCancellationRequested();
                    var name = "access-" + day.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture) + ".log";
                    var path = Path.Combine(directory, name);
                    if (!File.Exists(path)) continue;
                    if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new AuditReadException();
                    await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite,
                        4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
                    var length = stream.Length; // Snapshot; do not chase records appended by this audit request.
                    if (length > MaxBytes - bytesRead) throw new AuditReadException();
                    var bytes = new byte[(int)length];
                    await stream.ReadExactlyAsync(bytes, ct);
                    bytesRead += bytes.Length;
                    if (bytes.Length == 0) continue;
                    if (bytes[^1] != '\n') throw new AuditReadException(); // Retry after concurrent append completes.
                    var text = new UTF8Encoding(false, true).GetString(bytes);
                    var lines = text.Split('\n');
                    for (var line = 0; line < lines.Length - 1; line++)
                    {
                        if (++recordsRead > MaxRecords || lines[line].Length > 16_384) throw new AuditReadException();
                        var record = Parse(lines[line]);
                        var instant = DateTimeOffset.ParseExact(record.Timestamp, "yyyy-MM-dd'T'HH:mm:ss.fff'Z'",
                            CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
                        if (instant.UtcDateTime.Date != day) throw new AuditReadException();
                        if (instant >= query.From && instant <= query.To)
                            matches.Add((record, $"{directoryIndex:D4}:{name}:{line:D8}"));
                    }
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException
            or FormatException or DecoderFallbackException or System.Security.SecurityException)
        {
            throw new AuditReadException(); // Never return file paths, raw lines or exception messages.
        }
        var descending = query.Sort == "desc";

        var ordered = query.SortBy switch
        {
            "requestid" => descending
                ? matches.OrderByDescending(x => x.Record.RequestId, StringComparer.Ordinal)
                : matches.OrderBy(x => x.Record.RequestId, StringComparer.Ordinal),

            "httpmethod" => descending
                ? matches.OrderByDescending(x => x.Record.HttpMethod, StringComparer.Ordinal)
                : matches.OrderBy(x => x.Record.HttpMethod, StringComparer.Ordinal),

            "endpoint" => descending
                ? matches.OrderByDescending(x => x.Record.Endpoint, StringComparer.Ordinal)
                : matches.OrderBy(x => x.Record.Endpoint, StringComparer.Ordinal),

            "accountid" => descending
                ? matches.OrderByDescending(x => Convert.ToString(x.Record.AccountId, CultureInfo.InvariantCulture), StringComparer.Ordinal)
                : matches.OrderBy(x => Convert.ToString(x.Record.AccountId, CultureInfo.InvariantCulture), StringComparer.Ordinal),

            "statuscode" => descending
                ? matches.OrderByDescending(x => x.Record.StatusCode)
                : matches.OrderBy(x => x.Record.StatusCode),

            "event" => descending
                ? matches.OrderByDescending(x => x.Record.Event, StringComparer.Ordinal)
                : matches.OrderBy(x => x.Record.Event, StringComparer.Ordinal),

            "durationms" => descending
                ? matches.OrderByDescending(x => x.Record.DurationMs)
                : matches.OrderBy(x => x.Record.DurationMs),

            _ => descending
                ? matches.OrderByDescending(x => x.Record.Timestamp, StringComparer.Ordinal)
                : matches.OrderBy(x => x.Record.Timestamp, StringComparer.Ordinal)
        };

        var data = ordered
            .ThenBy(x => x.Record.Timestamp, StringComparer.Ordinal)
            .ThenBy(x => x.Record.RequestId, StringComparer.Ordinal)
            .ThenBy(x => x.Tie, StringComparer.Ordinal)
            .Skip((int)Math.Min((long)(query.Page - 1) * query.Size, int.MaxValue))
            .Take(query.Size)
            .Select(x => x.Record)
            .ToArray();
        return new AuditPage(data, query.Page, query.Size, matches.Count, (matches.Count + query.Size - 1) / query.Size);
    }

    private static AccessLogRecord Parse(string line)
    {
        using var doc = JsonDocument.Parse(line);
        var r = doc.RootElement;
        string[] fields = ["schema_version", "timestamp", "request_id", "http_method", "endpoint", "account_id", "roles", "status_code", "event", "duration_ms"];
        if (r.ValueKind != JsonValueKind.Object) throw new AuditReadException();
        var names = r.EnumerateObject().Select(p => p.Name).ToArray();
        if (names.Length != fields.Length || names.Distinct().Count() != fields.Length || fields.Except(names).Any()) throw new AuditReadException();
        string String(string key) => r.GetProperty(key).ValueKind == JsonValueKind.String
            ? r.GetProperty(key).GetString()! : throw new AuditReadException();
        bool Fits(string value, string pattern, int max) => value.Length <= max && Regex.IsMatch(value, pattern);
        if (String("schema_version") != "1.0") throw new AuditReadException();
        var timestamp = String("timestamp");
        if (!Fits(timestamp, @"^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}\.[0-9]{3}Z\z", 24)) throw new AuditReadException();
        var requestId = String("request_id");
        if (!Fits(requestId, @"^[A-Za-z0-9][A-Za-z0-9._:-]*\z", 128)) throw new AuditReadException();
        var method = String("http_method");
        if (!new[] { "GET", "POST", "PUT", "DELETE", "PATCH", "HEAD", "OPTIONS", "CONNECT", "TRACE", "OTHER" }.Contains(method)) throw new AuditReadException();
        var endpoint = r.GetProperty("endpoint");
        if (endpoint.ValueKind != JsonValueKind.Null && (endpoint.ValueKind != JsonValueKind.String
            || !Fits(endpoint.GetString()!, @"^/api/v[1-9][0-9]*(?:/[A-Za-z0-9_{}:.-]+)*\z", 256))) throw new AuditReadException();
        var account = r.GetProperty("account_id");
        var unknown = account.ValueKind == JsonValueKind.Number && account.TryGetInt32(out var id) && id == -1;
        if (!unknown && (account.ValueKind != JsonValueKind.String || !Fits(account.GetString()!, @"^[A-Za-z0-9][A-Za-z0-9._:-]*\z", 64))) throw new AuditReadException();
        var rolesJson = r.GetProperty("roles");
        if (rolesJson.ValueKind != JsonValueKind.Array) throw new AuditReadException();
        var roles = rolesJson.EnumerateArray().Select(v => v.ValueKind == JsonValueKind.String ? v.GetString()! : throw new AuditReadException()).ToArray();
        if (roles.Length is < 1 or > 16 || roles.Distinct().Count() != roles.Length
            || roles.Any(v => !Fits(v, @"^[A-Za-z][A-Za-z0-9_.:-]*\z", 64))
            || ((unknown || roles.Contains("undefined")) && !roles.SequenceEqual(new[] { "undefined" }))) throw new AuditReadException();
        var statusJson = r.GetProperty("status_code");
        int? status = statusJson.ValueKind == JsonValueKind.Null ? null
            : statusJson.ValueKind == JsonValueKind.Number && statusJson.TryGetInt32(out var code) && code is >= 200 and <= 599 ? code : throw new AuditReadException();
        var eventName = String("event");
        var validEvent = eventName switch
        {
            "authentication_failed" => status == 401 && unknown,
            "authorization_denied" => status == 403,
            "request_failed" => status is >= 500,
            "request_completed" => status is >= 200 and <= 499 && status is not (401 or 403),
            "request_aborted" => true,
            _ => false
        };
        var duration = r.GetProperty("duration_ms");
        if (!validEvent || duration.ValueKind != JsonValueKind.Number || !duration.TryGetDouble(out var ms) || !double.IsFinite(ms) || ms < 0) throw new AuditReadException();
        return new AccessLogRecord(timestamp, requestId, method, endpoint.ValueKind == JsonValueKind.Null ? null : endpoint.GetString(),
            unknown ? (object)(-1) : account.GetString()!, roles, status, eventName, ms);
    }
}
