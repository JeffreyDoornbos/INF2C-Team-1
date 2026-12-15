using System.Net;
using System.Text.Json;
using CargoHub.Api.AccessLogging;
using CargoHub.Api.Performance;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CargoHub.AccessLog.Tests;

public sealed class PerformanceTests
{
    [Theory]
    [InlineData(0L, false)]
    [InlineData(299999999L, false)]
    [InlineData(300000000L, false)]
    [InlineData(300000001L, true)]
    [InlineData(300001000L, true)]
    [InlineData(long.MaxValue, true)]
    public void StrictThresholdUsesRawCounterWithoutOverflow(long ticks, bool expected) =>
        Assert.Equal(expected, PerformanceClassifier.IsSlow(ticks, 1_000_000_000));

    [Theory]
    [InlineData(299999999L, false)]
    [InlineData(300000000L, false)]
    [InlineData(300000001L, true)]
    public async Task ControlledDurationIsStoredAndSharesAuditIdentity(long ticks, bool slow)
    {
        await using var h = await Host.Start();
        using var response = await h.Client.GetAsync($"/api/v2/timed/{ticks}");
        response.EnsureSuccessStatusCode();
        var row = Assert.Single(await h.Rows("performance",1));
        Assert.Equal(ticks, row.GetProperty("elapsed_ticks").GetInt64());
        Assert.Equal(slow, row.GetProperty("is_slow").GetBoolean());
        Assert.Equal(ticks / 1_000_000m, row.GetProperty("duration_ms").GetDecimal());
        Assert.Equal("/api/v2/timed/{ticks:long}", row.GetProperty("endpoint").GetString());
        Assert.Equal("GET", row.GetProperty("http_method").GetString());
        Assert.EndsWith("Z", row.GetProperty("timestamp").GetString());
        var audit = Assert.Single(await h.Rows("access",1));
        Assert.Equal(row.GetProperty("request_id").GetString(), audit.GetProperty("request_id").GetString());
        Assert.Equal(row.GetProperty("timestamp").GetString(), audit.GetProperty("timestamp").GetString());
    }

    [Fact]
    public async Task PerformanceIncludesPreRoutingWorkWhileAuditKeepsItsOwnStart()
    {
        await using var h = await Host.Start(routingTicks: 100000000);
        using var response = await h.Client.GetAsync("/api/v2/timed/200000000");
        var performance = Assert.Single(await h.Rows("performance",1));
        var audit = Assert.Single(await h.Rows("access",1));
        Assert.Equal(300m, performance.GetProperty("duration_ms").GetDecimal());
        Assert.Equal(200m, audit.GetProperty("duration_ms").GetDecimal());
        Assert.False(performance.GetProperty("is_slow").GetBoolean());
        Assert.Equal(performance.GetProperty("timestamp").GetString(), audit.GetProperty("timestamp").GetString());
    }

    [Fact]
    public async Task AuditWriteFailureOverheadIsNotCounted()
    {
        await using var h = await Host.Start(failAudit: true);
        using var response = await h.Client.GetAsync("/api/v2/timed/300000000");
        var row = Assert.Single(await h.Rows("performance",1));
        Assert.False(row.GetProperty("is_slow").GetBoolean());
        Assert.Equal(300m, row.GetProperty("duration_ms").GetDecimal());
        Assert.Equal(1, h.App.Services.GetRequiredService<DailyAccessLogWriter>().FailedWrites);
        Assert.True(h.Clock.GetTimestamp() > 300000000);
    }

    [Theory]
    [InlineData(200,"request_completed")]
    [InlineData(401,"authentication_failed")]
    [InlineData(403,"authorization_denied")]
    [InlineData(404,"request_completed")]
    [InlineData(500,"request_failed")]
    public async Task ErrorsAreMeasured(int status, string outcome)
    {
        await using var h = await Host.Start();
        using var response = await h.Client.GetAsync($"/api/v2/status/{status}");
        var row = Assert.Single(await h.Rows("performance",1));
        Assert.Equal(status,row.GetProperty("status_code").GetInt32());
        Assert.Equal(outcome,row.GetProperty("outcome").GetString());
    }

    [Theory]
    [InlineData("/api/v2/health", true)]
    [InlineData("/health/ready", true)]
    [InlineData("/api/v2/access/audits", true)]
    [InlineData("/api/v2/metrics/performance", true)]
    [InlineData("/api/v99/unknown", true)]
    [InlineData("/api/v2/swagger/index.html", false)]
    [InlineData("/outside", false)]
    public async Task MonitoringIsIncludedWithoutRecordingSwagger(string path,bool included)
    {
        await using var h = await Host.Start();
        using var response = await h.Client.GetAsync(path);
        if (included) Assert.Single(await h.Rows("performance",1));
        else
        {
            // A subsequent included request ensures the previous response has completed.
            using var sentinel = await h.Client.GetAsync("/api/v2/health");
            Assert.Single(await h.Rows("performance",1));
        }
    }

    [Fact]
    public async Task SecretsAndPiiNeverEnterPerformanceRecord()
    {
        await using var h = await Host.Start();
        const string secret="FAKE_TOKEN_EMAIL_password_MUST_NOT_LEAK";
        using var request=new HttpRequestMessage(HttpMethod.Post,$"/api/v2/{secret}?token={secret}") { Content=new StringContent(secret) };
        request.Headers.Add("API_KEY",secret); request.Headers.Add("Authorization","Bearer "+secret);
        request.Headers.Add("X-Request-ID",secret);
        using var response=await h.Client.SendAsync(request);
        var row=Assert.Single(await h.Rows("performance",1));
        Assert.DoesNotContain(secret,row.GetRawText());
        Assert.Equal(JsonValueKind.Null,row.GetProperty("endpoint").ValueKind);
        Assert.False(row.TryGetProperty("account_id",out _));
        Assert.False(row.TryGetProperty("roles",out _));
        Assert.Equal(14,row.EnumerateObject().Count());
    }

    [Fact]
    public async Task DuplicateMiddlewareDoesNotDuplicateMeasurement()
    {
        await using var h=await Host.Start(duplicate:true);
        using var response=await h.Client.GetAsync("/api/v2/health");
        Assert.Single(await h.Rows("performance",1));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AbortedResponseIsNotSuccessful(bool headers)
    {
        await using var h=await Host.Start();
        try { using var response=await h.Client.GetAsync("/api/v2/abort/"+headers); }
        catch(HttpRequestException) { }
        var row=Assert.Single(await h.Rows("performance",1));
        Assert.Equal("request_aborted",row.GetProperty("outcome").GetString());
        if(headers) Assert.Equal(200,row.GetProperty("status_code").GetInt32());
        else Assert.Equal(JsonValueKind.Null,row.GetProperty("status_code").ValueKind);
    }

    [Fact]
    public async Task UnhandledExceptionUsesFinal500()
    {
        await using var h=await Host.Start();
        using var response=await h.Client.GetAsync("/api/v2/fault");
        Assert.Equal(HttpStatusCode.InternalServerError,response.StatusCode);
        var row=Assert.Single(await h.Rows("performance",1));
        Assert.Equal(500,row.GetProperty("status_code").GetInt32());
        Assert.Equal("request_failed",row.GetProperty("outcome").GetString());
        Assert.DoesNotContain("SECRET_EXCEPTION",row.GetRawText());
    }

    [Fact]
    public async Task RetentionKeepsExactCutoffAndLeavesAuditFilesAlone()
    {
        await using var h = await Host.Start();
        var writer = h.App.Services.GetRequiredService<DailyPerformanceLogWriter>();
        var audit = h.App.Services.GetRequiredService<DailyAccessLogWriter>();
        PerformanceRecord Row(string id, string timestamp) => new("test",id,timestamp,timestamp,"GET","/api/v2/health",200,"request_completed",0,1,0,false);
        await writer.WriteAsync(Row("expired","2026-11-15T11:59:59.999Z"));
        await writer.WriteAsync(Row("cutoff","2026-11-15T12:00:00.000Z"));
        await writer.WriteAsync(Row("fresh","2026-12-15T12:00:00.000Z"));
        await audit.WriteAsync(new AccessLogRecord("2026-11-15T11:00:00.000Z","audit","GET","/api/v2/health",-1,["undefined"],200,"request_completed",0));
        await writer.RemoveExpiredAsync(new DateTimeOffset(2026,12,15,12,0,0,TimeSpan.Zero));
        var rows = await h.Rows("performance",2);
        Assert.Equal(new[]{"cutoff","fresh"},rows.Select(r=>r.GetProperty("request_id").GetString()).Order());
        Assert.Single(await h.Rows("access",1));
        Assert.Equal(0,writer.FailedCleanups);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetentionPreservesCorruptOriginalAndReportsFailure(bool invalidUtf8)
    {
        await using var h = await Host.Start();
        var writer = h.App.Services.GetRequiredService<DailyPerformanceLogWriter>();
        await writer.WriteAsync(new PerformanceRecord("test","old","2026-11-14T00:00:00.000Z","2026-11-14T00:00:00.000Z","GET",null,200,"request_completed",0,1,0,false));
        var directory = h.App.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<PerformanceOptions>>().Value.Directory;
        var path = Path.Combine(directory,"performance-14-11-2026.log");
        if (invalidUtf8)
        {
            await using var file = new FileStream(path,FileMode.Append);
            await file.WriteAsync(new byte[]{0xff,0x0a});
        }
        else await File.AppendAllTextAsync(path,"{broken\n");
        var before = await File.ReadAllBytesAsync(path);
        await writer.RemoveExpiredAsync(new DateTimeOffset(2026,12,15,12,0,0,TimeSpan.Zero));
        Assert.Equal(before,await File.ReadAllBytesAsync(path));
        Assert.Equal(1,writer.FailedCleanups);
        Assert.Empty(Directory.GetFiles(directory,"*.tmp"));
    }

    [Fact]
    public async Task MiddlewareEmitsOneNotificationForEachSlowRequestOnly()
    {
        using var output=new StringWriter();
        await using(var h=await Host.Start(notificationOutput:output,duplicate:true))
        {
            foreach(var ticks in new long[]{299999999,300000000,300000001,301000000})
            { using var response=await h.Client.GetAsync("/api/v2/timed/"+ticks);response.EnsureSuccessStatusCode(); }
            Assert.Equal(4,(await h.Rows("performance",4)).Count);
        }
        var lines=output.ToString().Split('\n',StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2,lines.Length);
        var rows=lines.Select(l=>JsonDocument.Parse(l).RootElement.Clone()).ToArray();
        Assert.Equal(2,rows.Select(r=>r.GetProperty("request_id").GetString()).Distinct().Count());
        Assert.All(rows,r=>Assert.Equal("slow_request",r.GetProperty("code").GetString()));
    }

    private sealed class Clock : TimeProvider
    {
        private long ticks;
        public override long TimestampFrequency=>1_000_000_000;
        public override long GetTimestamp()=>Interlocked.Read(ref ticks);
        public override DateTimeOffset GetUtcNow()=>new(2026,12,15,12,0,0,TimeSpan.Zero);
        public void Advance(long value)=>Interlocked.Add(ref ticks,value);
    }
    private sealed class AuditAlert(Clock clock) : ILogger<DailyAccessLogWriter>
    {
        public IDisposable? BeginScope<T>(T state) where T:notnull=>null;
        public bool IsEnabled(LogLevel level)=>true;
        public void Log<T>(LogLevel level,EventId id,T state,Exception? error,Func<T,Exception?,string> formatter)=>clock.Advance(1_000_000_000);
    }
    private sealed class Host(WebApplication app,HttpClient client,string folder,Clock clock):IAsyncDisposable
    {
        public WebApplication App=>app;
        public HttpClient Client=>client;
        public Clock Clock=>clock;
        public static async Task<Host> Start(bool failAudit=false,bool duplicate=false,long routingTicks=0,TextWriter? notificationOutput=null)
        {
            var folder=Path.Combine(Path.GetTempPath(),"performance-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
            var audit=Path.Combine(folder,"access");if(failAudit) File.WriteAllText(audit,"blocked");
            var b=WebApplication.CreateBuilder(new WebApplicationOptions{EnvironmentName="Production"});
            b.Logging.ClearProviders();b.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
            b.Configuration["Swagger:RoutePrefix"]="api/v2/swagger";
            var clock=new Clock();b.Services.AddSingleton<TimeProvider>(clock);
            b.Services.Configure<AccessLogOptions>(o=>o.Directory=audit);
            b.Services.Configure<PerformanceOptions>(o=>o.Directory=Path.Combine(folder,"performance"));
            b.Services.AddSingleton<ISlowRequestNotifier>(sp=>new ConsoleSlowRequestNotifier(notificationOutput??Console.Out,sp.GetRequiredService<ILogger<ConsoleSlowRequestNotifier>>()));
            b.Services.AddSingleton<DailyAccessLogWriter>();b.Services.AddSingleton<DailyPerformanceLogWriter>();
            b.Services.AddSingleton<ILogger<DailyAccessLogWriter>>(new AuditAlert(clock));
            var app=b.Build();app.UseMiddleware<PerformanceMiddleware>();
            if(duplicate)app.UseMiddleware<PerformanceMiddleware>();
            app.Use(async (context,next)=>{clock.Advance(routingTicks);await next(context);});
            app.UseRouting();app.UseMiddleware<AccessLogMiddleware>();
            app.MapGet("/api/v2/timed/{ticks:long}",(long ticks)=>{clock.Advance(ticks);return Results.Ok();});
            app.MapGet("/api/v2/status/{code:int}",(int code)=>Results.StatusCode(code));
            foreach(var path in new[]{"/api/v2/health","/health/ready","/api/v2/access/audits","/api/v2/metrics/performance"})app.MapGet(path,()=>Results.Ok());
            app.MapGet("/api/v2/fault",(Func<IResult>)(()=>throw new InvalidOperationException("SECRET_EXCEPTION")));
            app.MapGet("/api/v2/abort/{headers:bool}",async context=>
            {
                if(bool.Parse(context.Request.RouteValues["headers"]!.ToString()!)){await context.Response.WriteAsync("partial");await context.Response.Body.FlushAsync();}
                context.Abort();
            });
            await app.StartAsync();
            var address=app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            return new(app,new HttpClient{BaseAddress=new Uri(address)},folder,clock);
        }
        public async Task<List<JsonElement>> Rows(string kind,int count)
        {
            for(var i=0;i<200;i++)
            {
                try
                {
                    var path=Path.Combine(folder,kind);
                    var rows=Directory.Exists(path)?Directory.GetFiles(path).SelectMany(File.ReadAllLines).Select(s=>JsonDocument.Parse(s).RootElement.Clone()).ToList():[];
                    if(rows.Count>=count)return rows;
                }
                catch(Exception e) when(e is IOException or JsonException) { }
                await Task.Delay(20);
            }
            throw new InvalidOperationException("Expected completed log records.");
        }
        public async ValueTask DisposeAsync(){client.Dispose();await app.StopAsync();await app.DisposeAsync();Directory.Delete(folder,true);}
    }
}
