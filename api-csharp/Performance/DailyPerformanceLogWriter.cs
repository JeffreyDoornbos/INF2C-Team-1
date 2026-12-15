using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace CargoHub.Api.Performance;

/// <summary>One singleton per process; each deployment slot owns its own directory.</summary>
public sealed class DailyPerformanceLogWriter : IDisposable
{
    private readonly string _directory;
    private readonly ILogger<DailyPerformanceLogWriter> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private long _failedWrites;

    public DailyPerformanceLogWriter(IOptions<PerformanceOptions> options, IHostEnvironment environment,
        ILogger<DailyPerformanceLogWriter> logger)
    {
        _directory = Path.GetFullPath(options.Value.Directory, environment.ContentRootPath);
        _logger = logger;
    }

    public long FailedWrites => Interlocked.Read(ref _failedWrites);

    public async Task WriteAsync(PerformanceRecord record)
    {
        // Do not cancel logging when the client disconnects. No unbounded background queue.
        await _gate.WaitAsync();
        try
        {
            var date = DateTimeOffset.ParseExact(record.Timestamp, "yyyy-MM-dd'T'HH:mm:ss.fff'Z'",
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
            var path = Path.Combine(_directory, "performance-" + date.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture) + ".log");
            if (OperatingSystem.IsWindows()) Directory.CreateDirectory(_directory);
            else Directory.CreateDirectory(_directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var bytes = JsonSerializer.SerializeToUtf8Bytes(record);
            var fileOptions = new FileStreamOptions
            {
                Mode = FileMode.OpenOrCreate,
                Access = FileAccess.ReadWrite,
                Share = FileShare.Read,
                Options = FileOptions.Asynchronous
            };
            if (!OperatingSystem.IsWindows()) fileOptions.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            await using var file = new FileStream(path, fileOptions);
            var length = file.Length;
            // Never append to an incomplete line left by a crash/disk-full incident.
            if (length > 0)
            {
                file.Seek(-1, SeekOrigin.End);
                if (file.ReadByte() != '\n') throw new IOException("Incomplete performance-log tail.");
            }
            file.Seek(0, SeekOrigin.End);
            try
            {
                await file.WriteAsync(bytes);
                await file.WriteAsync(new byte[] { (byte)'\n' });
                await file.FlushAsync();
            }
            catch
            {
                // Best-effort rollback of this line only; never retry an uncertain append.
                file.SetLength(length);
                throw;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or System.Security.SecurityException)
        {
            var count = Interlocked.Increment(ref _failedWrites);
            // Exception messages can contain paths/secrets; keep the operational alert constant.
            _logger.LogCritical(new EventId(2301, "PerformanceLogWriteFailed"),
                "Performance-log write failed. Total failed records in this process: {FailedRecords}. Check storage and permissions.", count);
        }
        finally
        {
            _gate.Release();
        }
    }

    private long _failedCleanups;
    public long FailedCleanups => Interlocked.Read(ref _failedCleanups);

    public async Task RemoveExpiredAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (!Directory.Exists(_directory)) return;
            var cutoff = now.ToUniversalTime().AddDays(-30);
            foreach (var path in Directory.EnumerateFiles(_directory, "performance-*.log"))
            {
                ct.ThrowIfCancellationRequested();
                var name = Path.GetFileName(path);
                if (!DateTime.TryParseExact(name, "'performance-'dd-MM-yyyy'.log'", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var date) || date.Date > cutoff.UtcDateTime.Date) continue;
                string? temporary = null;
                try
                {
                    if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new IOException();
                    temporary = Path.Combine(_directory, "retention-" + Guid.NewGuid().ToString("N") + ".tmp");
                    var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Options = FileOptions.Asynchronous };
                    if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                    var kept = 0;
                    await using (var output = new StreamWriter(new FileStream(temporary, options), new System.Text.UTF8Encoding(false)))
                    using (var input = new StreamReader(path, new System.Text.UTF8Encoding(false, true)))
                    {
                        string? line;
                        while ((line = await input.ReadLineAsync(ct)) is not null)
                        {
                            using var doc = JsonDocument.Parse(line);
                            var timestamp = doc.RootElement.GetProperty("timestamp").GetString();
                            var instant = DateTimeOffset.ParseExact(timestamp!, "yyyy-MM-dd'T'HH:mm:ss.fff'Z'",
                                CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
                            if (instant.UtcDateTime.Date != date.Date) throw new FormatException();
                            if (instant >= cutoff) { await output.WriteLineAsync(line.AsMemory(), ct); kept++; }
                        }
                    }
                    // Rewrite only after validating the whole original. Audit files are never selected.
                    if (kept == 0) File.Delete(path);
                    else File.Move(temporary, path, overwrite: true);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException
                    or FormatException or InvalidOperationException or KeyNotFoundException or ArgumentNullException or System.Text.DecoderFallbackException)
                {
                    var count = Interlocked.Increment(ref _failedCleanups);
                    _logger.LogCritical(new EventId(2302, "PerformanceCleanupFailed"),
                        "Performance retention failed. Failed cleanups in this process: {FailedCleanups}.", count);
                }
                finally { if (temporary is not null && File.Exists(temporary)) File.Delete(temporary); }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            var count = Interlocked.Increment(ref _failedCleanups);
            _logger.LogCritical(new EventId(2302, "PerformanceCleanupFailed"),
                "Performance retention failed. Failed cleanups in this process: {FailedCleanups}.", count);
        }
        finally { _gate.Release(); }
    }

    public void Dispose() => _gate.Dispose();
}
