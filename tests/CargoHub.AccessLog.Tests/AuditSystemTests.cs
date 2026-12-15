using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using CargoHub.Api.AccessLogging;
using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using CargoHub.Api.Security;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CargoHub.AccessLog.Tests;

// A missing dedicated test server is an explicit skip, never a successful database test.
public sealed class AuditPostgresFactAttribute : FactAttribute
{
    public AuditPostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CARGOHUB_TEST_ADMIN_CONNECTION")))
            Skip = "Set CARGOHUB_TEST_ADMIN_CONNECTION to a dedicated PostgreSQL server with CREATEDB rights.";
    }
}

public sealed class AuditSystemTests
{
    [AuditPostgresFact]
    public async Task ActualProgramAndPostgreSqlProtectAuditAndLogEveryAttempt()
    {
        var admin = Environment.GetEnvironmentVariable("CARGOHUB_TEST_ADMIN_CONNECTION")!;
        var name = "audit77_" + Guid.NewGuid().ToString("N");
        var connection = new NpgsqlConnectionStringBuilder(admin) { Database = name, Pooling = false }.ConnectionString;
        var folder = Path.Combine(Path.GetTempPath(), name);
        var local = Path.Combine(folder, "local");
        var peer = Path.Combine(folder, "peer");
        Directory.CreateDirectory(local); Directory.CreateDirectory(peer);
        var cases = new List<object>();
        Process? process = null;
        var created = false;
        try
        {
            await Sql(admin, $"CREATE DATABASE \"{name}\""); created = true;
            await using var db = new CargoHubDbContext(new DbContextOptionsBuilder<CargoHubDbContext>().UseNpgsql(connection).Options);
            // Deliberately tests the current relational model; migration history is tested elsewhere.
            await db.Database.EnsureCreatedAsync();
            var root = new Account { Id = 1, Name = "Synthetic root", Email = "root@example.invalid", Role = "root" };
            var adminAccount = new Account { Id = 2, Name = "Synthetic admin", Email = "admin@example.invalid", Role = "admin" };
            var user = new Account { Id = 3, Name = "Synthetic user", Email = "user@example.invalid", Role = "user" };
            var inactive = new Account { Id = 4, Name = "Synthetic inactive", Email = "inactive@example.invalid", Role = "root", IsActive = false };
            db.Accounts.AddRange(root, adminAccount, user, inactive);
            var definitions = new[] { ("root", root, "{\"access\":{\"GET\":true},\"metrics\":{\"GET\":true}}", true),
                ("admin", adminAccount, "{\"*\":{\"*\":true}}", true), ("user", user, "{\"*\":{\"*\":true}}", true),
                ("limited", root, "{\"items\":{\"GET\":true}}", true), ("revoked", root, "{\"*\":{\"*\":true}}", false),
                ("inactive", inactive, "{\"*\":{\"*\":true}}", true), ("wildcard", root, "{\"*\":{\"*\":true}}", true) };
            foreach (var (label, account, scope, active) in definitions)
                db.ApiKeys.Add(new ApiKey { Account = account, AccountId = account.Id, App = "audit77-tests",
                    KeyHash = ApiKeySecrets.Hash("synthetic-audit77-" + label), IsActive = active, EndpointAccess = JsonDocument.Parse(scope) });
            await db.SaveChangesAsync();

            var day = DateTimeOffset.UtcNow.UtcDateTime.Date.AddDays(-1);
            var filename = "access-" + day.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture) + ".log";
            string Timestamp(int hour) => day.AddHours(hour).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
            AccessLogRecord Row(string id, int hour) => new(Timestamp(hour), id, "GET", "/api/v2/items", -1, ["undefined"], 200, "request_completed", 1.125);
            await File.WriteAllTextAsync(Path.Combine(local, filename), JsonSerializer.Serialize(Row("local-first", 0)) + "\n" + JsonSerializer.Serialize(Row("local-last", 12)) + "\n");
            await File.WriteAllTextAsync(Path.Combine(peer, filename), JsonSerializer.Serialize(Row("peer-middle", 6)) + "\n");
            var rootDirectory = FindRoot();
            // Build output in the API project carries the executable runtime configuration.
            var assembly = Directory.GetFiles(Path.Combine(rootDirectory, "api-csharp", "bin"), "CargoHub.Api.runtimeconfig.json", SearchOption.AllDirectories)
                .Select(p => Path.Combine(Path.GetDirectoryName(p)!, "CargoHub.Api.dll")).OrderByDescending(File.GetLastWriteTimeUtc).First();
            var port = FreePort();
            var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
            { WorkingDirectory = Path.Combine(rootDirectory, "api-csharp"), RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add(assembly);
            start.Environment["ASPNETCORE_URLS"] = $"http://127.0.0.1:{port}";
            start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
            start.Environment["Api__Version"] = "v2";
            start.Environment["Encryption__Enabled"] = "false";
            start.Environment["Encryption__Required"] = "false";
            start.Environment["ConnectionStrings__CargoHub"] = connection;
            start.Environment["AccessLog__Directory"] = local;
            start.Environment["Performance__Directory"] = Path.Combine(folder, "performance");
            start.Environment["Performance__InstanceId"] = "system-test";
            start.Environment["Audit__AdditionalDirectories__0"] = peer;
            process = Process.Start(start)!;
            var console = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}"), Timeout = TimeSpan.FromSeconds(10) };
            await Wait(async () =>
            {
                try { using var ready = await client.GetAsync("/health/ready"); return ready.IsSuccessStatusCode; }
                catch (HttpRequestException) { return false; }
            });
            var period = $"from={Timestamp(0)}&to={Timestamp(12)}";
            var attempts = new List<(int Status, string? Account)>();
            async Task<JsonElement?> Call(string label, string? key, int expected, string? query = null, string? expectedAccount = null)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v2/access/audits?" + (query ?? period));
                if (key is not null) request.Headers.Add("API_KEY", "synthetic-audit77-" + key);
                request.Headers.Add("Role", "root"); // A caller cannot promote itself through a role header.
                using var response = await client.SendAsync(request);
                var body = await response.Content.ReadAsStringAsync();
                Assert.Equal(expected, (int)response.StatusCode);
                Assert.DoesNotContain("must-not-leak", body);
                Assert.True(response.Headers.CacheControl?.NoStore == true);
                foreach (var (secret, _, _, _) in definitions) Assert.DoesNotContain("synthetic-audit77-" + secret, body);
                if (expected != 200)
                {
                    Assert.DoesNotContain("local-first", body); Assert.DoesNotContain("peer-middle", body);
                    Assert.DoesNotContain(folder, body);
                }
                attempts.Add((expected, expectedAccount));
                cases.Add(new { scenario = label, status = (int)response.StatusCode, passed = true });
                return expected == 200 ? JsonDocument.Parse(body).RootElement.Clone() : null;
            }
            await Call("missing-key", null, 401);
            await Call("unknown-key", "unknown", 401);
            await Call("revoked-key", "revoked", 401);
            await Call("inactive-account", "inactive", 401);
            await Call("admin-with-wildcard-and-forged-role-header", "admin", 403, expectedAccount: "2");
            await Call("user-with-wildcard-and-forged-role-header", "user", 403, expectedAccount: "3");
            await Call("root-without-access-scope", "limited", 403, expectedAccount: "1");
            var first = (await Call("root-first-page", "root", 200, period + "&size=2", "1"))!.Value;
            Assert.Equal(3, first.GetProperty("total_count").GetInt32());
            Assert.Equal(new[] { "local-first", "peer-middle" }, first.GetProperty("data").EnumerateArray().Select(r => r.GetProperty("request_id").GetString()));
            var last = (await Call("root-last-page", "root", 200, period + "&size=2&page=2", "1"))!.Value;
            Assert.Equal("local-last", Assert.Single(last.GetProperty("data").EnumerateArray()).GetProperty("request_id").GetString());
            var wildcard = (await Call("root-wildcard", "wildcard", 200, expectedAccount: "1"))!.Value;
            Assert.Equal(3, wildcard.GetProperty("total_count").GetInt32());
            await Call("invalid-period-root", "root", 400, "from=invalid&to=invalid", "1");
            await Call("invalid-period-anonymous-still-401", null, 401, "from=invalid&to=invalid");
            var point = (await Call("inclusive-exact-instant", "root", 200, $"from={Timestamp(12)}&to={Timestamp(12)}", "1"))!.Value;
            Assert.Single(point.GetProperty("data").EnumerateArray());
            // Non-requested dates are not opened or returned.
            var absent = day.AddDays(-1).ToString("yyyy-MM-dd'T'00:00:00'Z'", CultureInfo.InvariantCulture);
            var empty = (await Call("missing-day-file", "root", 200, $"from={absent}&to={absent}", "1"))!.Value;
            Assert.Empty(empty.GetProperty("data").EnumerateArray());
            var localContents = await File.ReadAllTextAsync(Path.Combine(local, filename));
            File.Delete(Path.Combine(local, filename));
            var peerOnly = (await Call("missing-local-day-retains-peer-records", "root", 200, expectedAccount: "1"))!.Value;
            Assert.Equal(1, peerOnly.GetProperty("total_count").GetInt32());
            await File.WriteAllTextAsync(Path.Combine(local, filename), "{\"password\":\"must-not-leak\"}\n");
            await Call("corrupt-history-anonymous-still-401", null, 401);
            await Call("corrupt-history-admin-still-403", "admin", 403, expectedAccount: "2");
            await Call("corrupt-history-root-503", "root", 503, expectedAccount: "1");
            await File.WriteAllTextAsync(Path.Combine(local, filename), localContents);
            Directory.Delete(peer, true);
            await Call("missing-peer-root-503", "root", 503, expectedAccount: "1");
            Directory.CreateDirectory(peer);
            var rootKey = await db.ApiKeys.SingleAsync(k => k.KeyHash == ApiKeySecrets.Hash("synthetic-audit77-root"));
            rootKey.IsActive = false; await db.SaveChangesAsync();
            await Call("revocation-effective-next-request", "root", 401);

            // Logging middleware and authorization run together in the real Program.cs.
            List<JsonElement> auditRows = [];
            await Wait(async () =>
            {
                try
                {
                    auditRows = (await File.ReadAllLinesAsync(Path.Combine(local, "access-" + DateTime.UtcNow.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture) + ".log")))
                        .Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => JsonDocument.Parse(l).RootElement.Clone())
                        .Where(r => r.GetProperty("endpoint").GetString() == "/api/v2/access/audits").ToList();
                    return auditRows.Count == attempts.Count;
                }
                catch (Exception e) when (e is IOException or JsonException) { return false; }
            });
            Assert.Equal(attempts.Count, auditRows.Select(r => r.GetProperty("request_id").GetString()).Distinct().Count());
            foreach (var group in attempts.GroupBy(a => (a.Status, a.Account)))
            {
                var count = auditRows.Count(r => r.GetProperty("status_code").GetInt32() == group.Key.Status &&
                    (group.Key.Account is null ? r.GetProperty("account_id").ValueKind == JsonValueKind.Number && r.GetProperty("account_id").GetInt32() == -1
                        : r.GetProperty("account_id").ValueKind == JsonValueKind.String && r.GetProperty("account_id").GetString() == group.Key.Account));
                Assert.Equal(group.Count(), count);
            }
            foreach (var row in auditRows)
            {
                var account = row.GetProperty("account_id");
                var expectedRole = account.ValueKind == JsonValueKind.String ? account.GetString() switch
                    { "1" => "root", "2" => "admin", "3" => "user", _ => throw new InvalidOperationException("Unexpected audit identity.") } : "undefined";
                Assert.Equal(expectedRole, Assert.Single(row.GetProperty("roles").EnumerateArray()).GetString());
                var status = row.GetProperty("status_code").GetInt32();
                Assert.Equal(status switch { 401 => "authentication_failed", 403 => "authorization_denied", 503 => "request_failed", _ => "request_completed" }, row.GetProperty("event").GetString());
            }
            var logs = string.Join('\n', Directory.GetFiles(local).Select(File.ReadAllText));
            Assert.DoesNotContain("synthetic-audit77-", logs);
            List<JsonElement> performanceRows = [];
            await Wait(async () =>
            {
                try
                {
                    var directory = Path.Combine(folder, "performance");
                    if (!Directory.Exists(directory)) return false;
                    var lines = new List<string>();
                    foreach (var file in Directory.GetFiles(directory)) lines.AddRange(await File.ReadAllLinesAsync(file));
                    performanceRows = lines.Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => JsonDocument.Parse(l).RootElement.Clone())
                        .Where(r => r.GetProperty("endpoint").GetString() == "/api/v2/access/audits").ToList();
                    return performanceRows.Count == attempts.Count;
                }
                catch (Exception e) when (e is IOException or JsonException) { return false; }
            });
            foreach (var performance in performanceRows)
            {
                var audit = Assert.Single(auditRows, a => a.GetProperty("request_id").GetString() == performance.GetProperty("request_id").GetString());
                Assert.Equal(audit.GetProperty("timestamp").GetString(), performance.GetProperty("timestamp").GetString());
                Assert.Equal(audit.GetProperty("status_code").GetInt32(), performance.GetProperty("status_code").GetInt32());
                Assert.Equal(audit.GetProperty("event").GetString(), performance.GetProperty("outcome").GetString());
                var ticks = performance.GetProperty("elapsed_ticks").GetInt64();
                var frequency = performance.GetProperty("timestamp_frequency").GetInt64();
                Assert.Equal((decimal)ticks * 1000 > 300m * frequency, performance.GetProperty("is_slow").GetBoolean());
                Assert.Equal((decimal)ticks * 1000 / frequency, performance.GetProperty("duration_ms").GetDecimal());
                Assert.Equal("system-test", performance.GetProperty("instance_id").GetString());
                Assert.False(performance.TryGetProperty("account_id", out _));
                Assert.False(performance.TryGetProperty("roles", out _));
                Assert.DoesNotContain("synthetic-audit77-", performance.GetRawText());
            }
            var metricCases = new List<object>();
            var today = DateTime.UtcNow.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
            foreach(var (label,key,expected) in new[]{("root-metrics","wildcard",200),("admin-metrics","admin",403),("missing-key-metrics",(string?)null,401),("limited-root-metrics","limited",403)})
            {
                using var request = new HttpRequestMessage(HttpMethod.Get,$"/api/v2/metrics/performance?from={today}T00:00:00Z&to={today}T23:59:59.999Z&size=200");
                if(key is not null) request.Headers.Add("API_KEY","synthetic-audit77-"+key);
                using var response = await client.SendAsync(request);
                Assert.Equal(expected,(int)response.StatusCode);
                var body = await response.Content.ReadAsStringAsync();
                Assert.DoesNotContain("synthetic-audit77-",body);
                Assert.True(response.Headers.CacheControl?.NoStore == true);
                if(expected==200)
                {
                    var data = JsonDocument.Parse(body).RootElement.GetProperty("data");
                    Assert.Contains(data.EnumerateArray(),r=>r.GetProperty("endpoint").GetString()=="/api/v2/access/audits");
                    Assert.All(data.EnumerateArray(),r=>{Assert.False(r.TryGetProperty("account_id",out _));Assert.False(r.TryGetProperty("roles",out _));});
                }
                metricCases.Add(new{scenario=label,status=(int)response.StatusCode,passed=true});
            }
            var evidence = Environment.GetEnvironmentVariable("CARGOHUB_AUDIT_EVIDENCE_DIRECTORY");
            if (!string.IsNullOrEmpty(evidence))
            {
                Directory.CreateDirectory(evidence);
                await File.WriteAllTextAsync(Path.Combine(evidence, "system-results.json"), JsonSerializer.Serialize(new
                {
                    checked_at_utc = DateTimeOffset.UtcNow, outcome = "passed", database = "isolated PostgreSQL current model via EnsureCreated; not migration history",
                    scenarios = cases, audited_attempts = attempts.Count, audit_records = auditRows.Count,
                    known_and_unknown_account_ids_verified = true, secrets_absent_from_access_logs = true,
                    records = auditRows, metrics_scenarios = metricCases, performance_records_verified = performanceRows.Count, performance_records = performanceRows
                }, new JsonSerializerOptions { WriteIndented = true }));
            }
        }
        finally
        {
            if (process is not null)
            {
                if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); }
                process.Dispose();
            }
            if (created) await Sql(admin, $"DROP DATABASE \"{name}\" WITH (FORCE)");
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    private static async Task Sql(string connection, string sql)
    {
        await using var db = new NpgsqlConnection(connection); await db.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, db); await cmd.ExecuteNonQueryAsync();
    }
    private static string FindRoot()
    {
        var p = new DirectoryInfo(AppContext.BaseDirectory);
        while (p is not null && !File.Exists(Path.Combine(p.FullName, "CargoHub.sln"))) p = p.Parent;
        return p?.FullName ?? throw new InvalidOperationException("Run tests from a repository checkout.");
    }
    private static int FreePort() { var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start(); var port = ((IPEndPoint)listener.LocalEndpoint).Port; listener.Stop(); return port; }
    private static async Task Wait(Func<Task<bool>> condition)
    {
        var watch = Stopwatch.StartNew();
        while (!await condition()) { Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), "Timed out waiting for isolated API or audit records."); await Task.Delay(50); }
    }
}
