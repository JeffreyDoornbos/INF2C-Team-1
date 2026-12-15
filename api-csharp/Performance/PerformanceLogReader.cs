using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CargoHub.Api.Auditing;
using Microsoft.Extensions.Options;

namespace CargoHub.Api.Performance;

public sealed record PerformancePage(IReadOnlyList<PerformanceRecord> Data, int Page, int Size, int TotalCount, int TotalPages, DateTimeOffset RequestedFrom, DateTimeOffset RequestedTo, DateTimeOffset RetentionCutoffUtc, bool PeriodTruncatedByRetention);

public sealed class PerformanceLogReader
{
    private readonly string[] _directories;
    private readonly TimeProvider _clock;
    private const int MaxBytes = 32 * 1024 * 1024, MaxRecords = 100_000;

    public PerformanceLogReader(IOptions<PerformanceOptions> logs, IHostEnvironment host, TimeProvider clock)
    {
        _clock = clock;
        _directories = new[] { logs.Value.Directory }.Concat(logs.Value.AdditionalDirectories)
            .Select(p => Path.GetFullPath(p, host.ContentRootPath)).Distinct(StringComparer.Ordinal).ToArray();
    }

    public async Task<PerformancePage> ReadAsync(AuditQuery query, CancellationToken ct)
    {
        var requested = query;
        var cutoff = _clock.GetUtcNow().AddDays(-30);
        var truncated = query.From < cutoff;
        if (query.To < cutoff) return new PerformancePage([],query.Page,query.Size,0,0,query.From,query.To,cutoff,true);
        query = query with { From = truncated ? cutoff : query.From };
        var matches = new List<(PerformanceRecord Record, string Tie)>();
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
                    || (directoryAttributes & FileAttributes.ReparsePoint) != 0) throw new PerformanceReadException();
                foreach (var day in Enumerable.Range(0, (query.To.UtcDateTime.Date - query.From.UtcDateTime.Date).Days + 1)
                    .Select(offset => query.From.UtcDateTime.Date.AddDays(offset)))
                {
                    ct.ThrowIfCancellationRequested();
                    var name = "performance-" + day.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture) + ".log";
                    var path = Path.Combine(directory, name);
                    if (!File.Exists(path)) continue;
                    if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new PerformanceReadException();
                    await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite,
                        4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
                    var length = stream.Length; // Snapshot; do not chase records appended by this audit request.
                    if (length > MaxBytes - bytesRead) throw new PerformanceReadException();
                    var bytes = new byte[(int)length];
                    await stream.ReadExactlyAsync(bytes, ct);
                    bytesRead += bytes.Length;
                    if (bytes.Length == 0) continue;
                    if (bytes[^1] != '\n') throw new PerformanceReadException(); // Retry after concurrent append completes.
                    var text = new UTF8Encoding(false, true).GetString(bytes);
                    var lines = text.Split('\n');
                    for (var line = 0; line < lines.Length - 1; line++)
                    {
                        if (++recordsRead > MaxRecords || lines[line].Length > 16_384) throw new PerformanceReadException();
                        var record = PerformanceRecordCodec.Parse(lines[line]);
                        var instant = DateTimeOffset.ParseExact(record.Timestamp, "yyyy-MM-dd'T'HH:mm:ss.fff'Z'",
                            CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
                        if (instant.UtcDateTime.Date != day) throw new PerformanceReadException();
                        if (instant >= query.From && instant <= query.To)
                            matches.Add((record, $"{directoryIndex:D4}:{name}:{line:D8}"));
                    }
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException
            or FormatException or DecoderFallbackException or System.Security.SecurityException)
        {
            throw new PerformanceReadException(); // Never return file paths, raw lines or exception messages.
        }
        var data = matches.OrderBy(x => x.Record.Timestamp, StringComparer.Ordinal)
            .ThenBy(x => x.Record.RequestId, StringComparer.Ordinal).ThenBy(x => x.Tie, StringComparer.Ordinal)
            .Skip((int)Math.Min((long)(query.Page - 1) * query.Size, int.MaxValue)).Take(query.Size)
            .Select(x => x.Record).ToArray();
        return new PerformancePage(data, query.Page, query.Size, matches.Count, (matches.Count + query.Size - 1) / query.Size, requested.From, requested.To, cutoff, truncated);
    }

}
