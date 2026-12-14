using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace CargoHub.Api.AccessLogging;

/// <summary>One singleton per process; each deployment slot owns its own directory.</summary>
public sealed class DailyAccessLogWriter : IDisposable
{
    private readonly string _directory;
    private readonly ILogger<DailyAccessLogWriter> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private long _failedWrites;

    public DailyAccessLogWriter(IOptions<AccessLogOptions> options, IHostEnvironment environment,
        ILogger<DailyAccessLogWriter> logger)
    {
        _directory = Path.GetFullPath(options.Value.Directory, environment.ContentRootPath);
        _logger = logger;
    }

    public long FailedWrites => Interlocked.Read(ref _failedWrites);

    public async Task WriteAsync(AccessLogRecord record)
    {
        // Do not cancel logging when the client disconnects. No unbounded background queue.
        await _gate.WaitAsync();
        try
        {
            var date = DateTimeOffset.ParseExact(record.Timestamp, "yyyy-MM-dd'T'HH:mm:ss.fff'Z'",
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
            var path = Path.Combine(_directory, "access-" + date.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture) + ".log");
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
                if (file.ReadByte() != '\n') throw new IOException("Incomplete access-log tail.");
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
            _logger.LogCritical(new EventId(7401, "AccessLogWriteFailed"),
                "Access-log write failed. Total failed records in this process: {FailedRecords}. Check storage and permissions.", count);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();
}
