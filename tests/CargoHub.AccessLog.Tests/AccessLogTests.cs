using System.Diagnostics;
using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using CargoHub.Api.AccessLogging;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CargoHub.AccessLog.Tests;

public sealed class AccessLogTests
{
    [Theory]
    [InlineData(200, "request_completed")]
    [InlineData(201, "request_completed")]
    [InlineData(400, "request_completed")]
    [InlineData(401, "authentication_failed")]
    [InlineData(403, "authorization_denied")]
    [InlineData(409, "request_completed")]
    [InlineData(429, "request_completed")]
    [InlineData(503, "request_failed")]
    public async Task HttpStatus_IsRecordedOnceWithUnknownIdentity(int status, string eventName)
    {
        await using var host = await Harness.Start();
        using var response = await host.Client.GetAsync($"/api/v2/status/{status}");
        Assert.Equal(status, (int)response.StatusCode);
        var row = Assert.Single(await host.WaitForRows(1));
        Assert.Equal(status, row.GetProperty("status_code").GetInt32());
        Assert.Equal(eventName, row.GetProperty("event").GetString());
        Assert.Equal(-1, row.GetProperty("account_id").GetInt32());
        Assert.Equal("undefined", Assert.Single(row.GetProperty("roles").EnumerateArray()).GetString());
        Assert.Equal("/api/v2/status/{status:int}", row.GetProperty("endpoint").GetString());
        Assert.Equal("GET", row.GetProperty("http_method").GetString());
        Assert.True(row.GetProperty("duration_ms").GetDouble() >= 0);
    }

    [Fact]
    public async Task SecretsInHeadersQueryBodyAndUnmatchedPath_AreNotWritten()
    {
        await using var host = await Harness.Start();
        const string secret = "SYNTHETIC_SECRET_MUST_NOT_BE_LOGGED";
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v2/{secret}?token={secret}")
        {
            Content = new StringContent(secret)
        };
        request.Headers.Add("API_KEY", secret);
        request.Headers.Add("Authorization", "Bearer " + secret);
        request.Headers.Add("X-Request-ID", secret);
        using var response = await host.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var row = Assert.Single(await host.WaitForRows(1));
        Assert.Equal(JsonValueKind.Null, row.GetProperty("endpoint").ValueKind);
        Assert.DoesNotContain(secret, File.ReadAllText(Assert.Single(Directory.GetFiles(host.Folder))));
        Assert.Equal(new[] { "account_id", "duration_ms", "endpoint", "event", "http_method", "request_id", "roles", "schema_version", "status_code", "timestamp" },
            row.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task VerifiedIdentity_UsesInternalIdAndSortedUniqueRoles()
    {
        await using var host = await Harness.Start();
        using var response = await host.Client.GetAsync("/api/v2/identity");
        var row = Assert.Single(await host.WaitForRows(1));
        Assert.Equal("acct-42", row.GetProperty("account_id").GetString());
        Assert.Equal(new[] { "admin", "root" }, row.GetProperty("roles").EnumerateArray().Select(x => x.GetString()));
        Assert.DoesNotContain("person@example.invalid", row.GetRawText());
    }

    [Fact]
    public async Task UnauthenticatedClaims_AreNotTrusted()
    {
        await using var host = await Harness.Start();
        using var response = await host.Client.GetAsync("/api/v2/untrusted");
        var row = Assert.Single(await host.WaitForRows(1));
        Assert.Equal(-1, row.GetProperty("account_id").GetInt32());
    }

    [Fact]
    public async Task InternalReentry_DoesNotDuplicateRecord()
    {
        await using var host = await Harness.Start(doubleMiddleware: true);
        using var response = await host.Client.GetAsync("/api/v2/identity");
        Assert.Single(await host.WaitForRows(1));
    }

    [Fact]
    public async Task ExcludedPaths_AreNotRecorded_AndUnsupportedVersionIsRecorded()
    {
        await using var host = await Harness.Start();
        foreach (var path in new[] { "/health/ready", "/api/v2/swagger/index.html", "/api/v20oops", "/" })
        {
            using var response = await host.Client.GetAsync(path);
        }
        using var included = await host.Client.GetAsync("/api/v99/unknown");
        var row = Assert.Single(await host.WaitForRows(1));
        Assert.Equal(404, row.GetProperty("status_code").GetInt32());
        Assert.Equal(JsonValueKind.Null, row.GetProperty("endpoint").ValueKind);
    }

    [Fact]
    public async Task UnsupportedMethod_Is405WithUnknownEndpoint()
    {
        await using var host = await Harness.Start();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v2/identity");
        using var response = await host.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        var row = Assert.Single(await host.WaitForRows(1));
        Assert.Equal(405, row.GetProperty("status_code").GetInt32());
        Assert.Equal(JsonValueKind.Null, row.GetProperty("endpoint").ValueKind);
    }

    [Fact]
    public async Task UnhandledException_RecordsActual500WithoutExceptionText()
    {
        await using var host = await Harness.Start();
        using var response = await host.Client.GetAsync("/api/v2/fault");
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var row = Assert.Single(await host.WaitForRows(1));
        Assert.Equal("request_failed", row.GetProperty("event").GetString());
        Assert.Equal(500, row.GetProperty("status_code").GetInt32());
        Assert.DoesNotContain("SECRET_EXCEPTION", row.GetRawText());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Abort_IsRecordedWithNullOrAlreadySentStatus(bool sendHeaders)
    {
        await using var host = await Harness.Start();
        try
        {
            using var response = await host.Client.GetAsync($"/api/v2/abort/{sendHeaders}");
            await response.Content.ReadAsByteArrayAsync();
        }
        catch (HttpRequestException) { }
        var row = Assert.Single(await host.WaitForRows(1));
        Assert.Equal("request_aborted", row.GetProperty("event").GetString());
        if (sendHeaders) Assert.Equal(200, row.GetProperty("status_code").GetInt32());
        else Assert.Equal(JsonValueKind.Null, row.GetProperty("status_code").ValueKind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RealClientDisconnect_IsRecordedEvenWhenTheHandlerIsCancelled(bool sendHeaders)
    {
        await using var host = await Harness.Start();
        using (var socket = new System.Net.Sockets.TcpClient())
        {
            await socket.ConnectAsync("127.0.0.1", host.Client.BaseAddress!.Port);
            var bytes = Encoding.ASCII.GetBytes($"GET /api/v2/client-abort/{sendHeaders} HTTP/1.1\r\nHost: localhost\r\n\r\n");
            await socket.GetStream().WriteAsync(bytes);
            await host.ClientAbortReady.Task.WaitAsync(TimeSpan.FromSeconds(10));
            socket.Client.LingerState = new System.Net.Sockets.LingerOption(true, 0);
        }
        var row = Assert.Single(await host.WaitForRows(1));
        Assert.Equal("request_aborted", row.GetProperty("event").GetString());
        if (sendHeaders) Assert.Equal(200, row.GetProperty("status_code").GetInt32());
        else Assert.Equal(JsonValueKind.Null, row.GetProperty("status_code").ValueKind);
    }

    [Fact]
    public async Task ExceptionAfterHeaders_IsAbortedWithActual200()
    {
        await using var host = await Harness.Start();
        try { using var response = await host.Client.GetAsync("/api/v2/partial-fault"); }
        catch (HttpRequestException) { }
        var row = Assert.Single(await host.WaitForRows(1));
        Assert.Equal("request_aborted", row.GetProperty("event").GetString());
        Assert.Equal(200, row.GetProperty("status_code").GetInt32());
    }

    [Fact]
    public async Task ParallelRequests_CreateCompleteUniqueJsonLines()
    {
        await using var host = await Harness.Start();
        await Task.WhenAll(Enumerable.Range(0, 100).Select(async _ =>
        {
            using var response = await host.Client.GetAsync("/api/v2/status/200");
            response.EnsureSuccessStatusCode();
        }));
        var rows = await host.WaitForRows(100);
        Assert.Equal(100, rows.Count);
        Assert.Equal(100, rows.Select(x => x.GetProperty("request_id").GetString()).Distinct().Count());
        Assert.Equal(0, host.Writer.FailedWrites);
        var bytes = File.ReadAllBytes(Assert.Single(Directory.GetFiles(host.Folder)));
        Assert.False(bytes.AsSpan().StartsWith(new byte[] { 0xef, 0xbb, 0xbf }));
        Assert.Equal((byte)'\n', bytes[^1]);
    }

    [Fact]
    public async Task Rotation_UsesUtcEndDate_AndRestartAppendsWithoutLoss()
    {
        var folder = Path.Combine(Path.GetTempPath(), "cargohub-rotation-" + Guid.NewGuid().ToString("N"));
        try
        {
            var clock = new TestClock(new DateTimeOffset(2026, 12, 6, 23, 59, 59, TimeSpan.Zero));
            await using (var host = await Harness.Start(folder, clock))
            {
                using var first = await host.Client.GetAsync("/api/v2/status/200");
                await host.WaitForRows(1);
                using var midnight = await host.Client.GetAsync("/api/v2/midnight");
                var rows = await host.WaitForRows(2);
                Assert.Equal("2026-12-07T00:00:01.000Z", rows.Last().GetProperty("timestamp").GetString());
                Assert.Single(File.ReadAllLines(Path.Combine(folder, "access-06-12-2026.log")));
                Assert.Single(File.ReadAllLines(Path.Combine(folder, "access-07-12-2026.log")));
            }
            await using (var restarted = await Harness.Start(folder, clock))
            {
                using var response = await restarted.Client.GetAsync("/api/v2/status/200");
                Assert.Equal(3, (await restarted.WaitForRows(3)).Count);
                Assert.Equal(2, File.ReadAllLines(Path.Combine(folder, "access-07-12-2026.log")).Length);
            }
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task UnwritableStorage_AlertsWithoutChangingResponse_AndRecovers()
    {
        var parent = Path.Combine(Path.GetTempPath(), "cargohub-failed-log-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(parent);
        var blocked = Path.Combine(parent, "blocked");
        File.WriteAllText(blocked, "not-a-directory");
        try
        {
            await using var host = await Harness.Start(blocked);
            using var response = await host.Client.GetAsync("/api/v2/status/201");
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            await WaitUntil(() => host.Writer.FailedWrites == 1);
            Assert.Contains(host.Alerts.Messages, m => m.Level == LogLevel.Critical && m.Id == 7401);
            Assert.DoesNotContain(host.Alerts.Messages, m => m.Message.Contains(blocked));
            File.Delete(blocked);
            using var recovered = await host.Client.GetAsync("/api/v2/status/200");
            Assert.Single(await host.WaitForRows(1));
            Assert.Equal(1, host.Writer.FailedWrites);
        }
        finally { Directory.Delete(parent, true); }
    }

    [Fact]
    public async Task IncompleteTail_IsNotSilentlyJoinedOrOverwritten()
    {
        await using var host = await Harness.Start();
        var name = Path.Combine(host.Folder, $"access-{DateTime.UtcNow:dd-MM-yyyy}.log");
        await File.WriteAllTextAsync(name, "{\"incomplete\":");
        using var response = await host.Client.GetAsync("/api/v2/status/200");
        await WaitUntil(() => host.Writer.FailedWrites == 1);
        Assert.Equal("{\"incomplete\":", await File.ReadAllTextAsync(name));
    }

    private static async Task WaitUntil(Func<bool> ready)
    {
        var watch = Stopwatch.StartNew();
        while (!ready())
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), "Timed out waiting for completed access record.");
            await Task.Delay(20);
        }
    }

    private sealed class TestClock(DateTimeOffset utc) : TimeProvider
    {
        private long _ticks = utc.UtcTicks;
        public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);
        public void Advance() => Interlocked.Add(ref _ticks, TimeSpan.FromSeconds(2).Ticks);
    }

    private sealed class Alerts : ILogger<DailyAccessLogWriter>
    {
        public System.Collections.Concurrent.ConcurrentBag<(LogLevel Level, int Id, string Message)> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Messages.Add((level, eventId.Id, formatter(state, exception)));
    }

    private sealed class Harness(WebApplication app, HttpClient client, string folder,
        bool ownsFolder, DailyAccessLogWriter writer, Alerts alerts, TaskCompletionSource clientAbortReady) : IAsyncDisposable
    {
        public HttpClient Client => client;
        public string Folder => folder;
        public DailyAccessLogWriter Writer => writer;
        public Alerts Alerts => alerts;
        public TaskCompletionSource ClientAbortReady => clientAbortReady;

        public static async Task<Harness> Start(string? folder = null, TestClock? clock = null, bool doubleMiddleware = false)
        {
            var ownsFolder = folder is null;
            folder ??= Path.Combine(Path.GetTempPath(), "cargohub-access-tests-" + Guid.NewGuid().ToString("N"));
            if (ownsFolder) Directory.CreateDirectory(folder);
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
            builder.Logging.ClearProviders();
            builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
            builder.Configuration["Swagger:RoutePrefix"] = "api/v2/swagger";
            var alerts = new Alerts();
            builder.Services.Configure<AccessLogOptions>(o => o.Directory = folder);
            builder.Services.AddSingleton<TimeProvider>(clock ?? (TimeProvider)TimeProvider.System);
            builder.Services.AddSingleton<ILogger<DailyAccessLogWriter>>(alerts);
            builder.Services.AddSingleton<DailyAccessLogWriter>();
            var clientAbortReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var app = builder.Build();
            app.UseRouting();
            app.UseMiddleware<AccessLogMiddleware>();
            if (doubleMiddleware) app.UseMiddleware<AccessLogMiddleware>();
            app.MapGet("/api/v2/status/{status:int}", (int status) => Results.StatusCode(status));
            app.MapGet("/api/v2/identity", (HttpContext context) =>
            {
                context.User = new ClaimsPrincipal(new ClaimsIdentity(new[] {
                    new Claim(ClaimTypes.NameIdentifier, "acct-42"), new Claim(ClaimTypes.Role, "root"),
                    new Claim(ClaimTypes.Role, "admin"), new Claim(ClaimTypes.Role, "admin"),
                    new Claim(ClaimTypes.Email, "person@example.invalid") }, "test-server-only"));
                return Results.Ok();
            });
            app.MapGet("/api/v2/untrusted", (HttpContext context) =>
            {
                context.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "acct-forged") }));
                return Results.Ok();
            });
            app.MapGet("/api/v2/fault", (Func<IResult>)(() => throw new InvalidOperationException("SECRET_EXCEPTION")));
            app.MapGet("/api/v2/partial-fault", async context =>
            {
                await context.Response.WriteAsync("partial");
                await context.Response.Body.FlushAsync();
                throw new InvalidOperationException("SECRET_EXCEPTION");
            });
            app.MapGet("/api/v2/abort/{sendHeaders:bool}", async context =>
            {
                if (bool.Parse(context.Request.RouteValues["sendHeaders"]!.ToString()!))
                {
                    await context.Response.WriteAsync("partial");
                    await context.Response.Body.FlushAsync();
                }
                context.Abort();
            });
            app.MapGet("/api/v2/client-abort/{sendHeaders:bool}", async context =>
            {
                if (bool.Parse(context.Request.RouteValues["sendHeaders"]!.ToString()!))
                {
                    await context.Response.WriteAsync("partial");
                    await context.Response.Body.FlushAsync();
                }
                clientAbortReady.TrySetResult();
                await Task.Delay(Timeout.Infinite, context.RequestAborted);
            });
            app.MapGet("/api/v2/midnight", () => { clock!.Advance(); return Results.Ok(); });
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            return new Harness(app, new HttpClient { BaseAddress = new Uri(address), Timeout = TimeSpan.FromSeconds(10) },
                folder, ownsFolder, app.Services.GetRequiredService<DailyAccessLogWriter>(), alerts, clientAbortReady);
        }

        public async Task<List<JsonElement>> WaitForRows(int expected)
        {
            List<JsonElement> rows = [];
            await WaitUntil(() =>
            {
                try
                {
                    rows = Directory.Exists(folder) ? Directory.GetFiles(folder, "access-*.log").Order()
                        .SelectMany(File.ReadAllLines).Select(line => JsonDocument.Parse(line).RootElement.Clone()).ToList() : [];
                    return rows.Count >= expected;
                }
                catch (Exception e) when (e is IOException or JsonException) { return false; }
            });
            // A reader may see an append in progress; incomplete JSON lines retry above.
            return rows;
        }

        public async ValueTask DisposeAsync()
        {
            client.Dispose();
            await app.StopAsync();
            await app.DisposeAsync();
            if (ownsFolder && Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }
}
