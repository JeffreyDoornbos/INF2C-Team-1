using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text.Json;
using CargoHub.Api.AccessLogging;
using CargoHub.Api.Controllers;
using CargoHub.Api.Data;
using CargoHub.Api.Domain;
using CargoHub.Api.Performance;
using CargoHub.Api.Routing;
using CargoHub.Api.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CargoHub.AccessLog.Tests;

public sealed class PerformanceMonitoringFlowTests
{
    private const string BarePoint="from=2026-12-15T12:00:01.000Z&to=2026-12-15T12:00:01.000Z";
    private const string Point=BarePoint+"&size=200";

    [Theory]
    [InlineData(299999999,200)] [InlineData(300000000,200)] [InlineData(300000001,200)]
    [InlineData(299999999,401)] [InlineData(300000000,401)] [InlineData(300000001,401)]
    [InlineData(299999999,403)] [InlineData(300000000,403)] [InlineData(300000001,403)]
    [InlineData(299999999,500)] [InlineData(300000000,500)] [InlineData(300000001,500)]
    public async Task ControlledRequestCanBeQueriedAndNotifiedExactlyOnce(long ticks,int status)
    {
        await using var h=await Host.Start();
        var key=status==401?null:status==403?"limited":"root";
        using var request=await h.Get($"/api/v2/items/test-duration/{ticks}/{status}",key);
        Assert.Equal(status,(int)request.StatusCode);
        using var first=await h.Get("/api/v2/metrics/performance?"+Point);
        Assert.Equal(HttpStatusCode.OK,first.StatusCode);
        var page=JsonDocument.Parse(await first.Content.ReadAsStringAsync()).RootElement;
        var row=Assert.Single(page.GetProperty("data").EnumerateArray());
        Assert.Equal(status,row.GetProperty("status_code").GetInt32());
        Assert.Equal(ticks,row.GetProperty("elapsed_ticks").GetInt64());
        Assert.Equal(ticks/1000000m,row.GetProperty("duration_ms").GetDecimal());
        var slow=ticks>300000000;
        Assert.Equal(slow,row.GetProperty("is_slow").GetBoolean());
        Assert.Equal(status switch{401=>"authentication_failed",403=>"authorization_denied",500=>"request_failed",_=>"request_completed"},row.GetProperty("outcome").GetString());
        Assert.False(row.TryGetProperty("account_id",out _));Assert.False(row.TryGetProperty("roles",out _));
        using var second=await h.Get("/api/v2/metrics/performance?"+Point);
        var p2=JsonDocument.Parse(await second.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(2,p2.GetProperty("total_count").GetInt32()); // Own previous query is registered after its response.
        var all=h.Stored();Assert.Equal(3,all.Count);
        Assert.Equal(3,all.Select(r=>r.GetProperty("request_id").GetString()).Distinct().Count());
        var notifications=h.Notifications();Assert.Equal(slow?1:0,notifications.Count);
        if(slow)
        {
            var notification=Assert.Single(notifications);
            Assert.Equal("slow_request",notification.GetProperty("code").GetString());
            Assert.Equal(row.GetProperty("request_id").GetString(),notification.GetProperty("request_id").GetString());
            Assert.Equal(row.GetProperty("duration_ms").GetDecimal(),notification.GetProperty("duration_ms").GetDecimal());
        }
        await h.Save($"boundary-{ticks}-{status}",new{ticks,status,expected_slow=slow,record=row,notification_count=notifications.Count,notifications,stored_after_three_requests=all.Count});
    }

    [Theory]
    [InlineData("2026-12-15T12:00:00.000Z","2026-12-15T12:00:00.002Z",3)]
    [InlineData("2026-12-15T12:00:00.001Z","2026-12-15T12:00:00.001Z",1)]
    [InlineData("2026-12-15T13:00:00.000+01:00","2026-12-15T13:00:00.002+01:00",3)]
    [InlineData("2026-12-15T12:00:00.003Z","2026-12-15T12:00:00.004Z",0)]
    public async Task WholePipelineHonorsInclusivePeriodAndOffsets(string from,string to,int expected)
    {
        await using var h=await Host.Start();
        await h.Seed();
        using var response=await h.Get($"/api/v2/metrics/performance?from={Uri.EscapeDataString(from)}&to={Uri.EscapeDataString(to)}&size=200");
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        var p=JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(expected,p.GetProperty("total_count").GetInt32());Assert.Equal(expected,p.GetProperty("data").GetArrayLength());
        Assert.True(response.Headers.CacheControl!.NoStore);
        Assert.Empty(h.Notifications());
        await h.Save("period-"+expected+"-"+from.Replace(':','-').Replace('+','_'),new{from,to,expected,response=p});
    }

    [Theory]
    [InlineData("from=2026-12-15&to=2026-12-16")]
    [InlineData("from=2026-12-15T12:00:00Z&to=2026-12-15T11:00:00Z")]
    [InlineData("from=2026-02-30T00:00:00Z&to=2026-03-01T00:00:00Z")]
    [InlineData(BarePoint+"&size=0")]
    [InlineData(Point+"&page=-1")]
    [InlineData(Point+"&from=2026-12-15T12:00:01Z")]
    public async Task InvalidQueriesHaveOne400MeasurementAndNoNotification(string query)
    {
        await using var h=await Host.Start();
        using var response=await h.Get("/api/v2/metrics/performance?"+query);
        Assert.Equal(HttpStatusCode.BadRequest,response.StatusCode);
        var row=Assert.Single(h.Stored());Assert.Equal(400,row.GetProperty("status_code").GetInt32());
        Assert.Empty(h.Notifications());
    }

    private sealed class Clock:TimeProvider
    {
        private long ticks;
        public override long TimestampFrequency=>1000000000;
        public override long GetTimestamp()=>Interlocked.Read(ref ticks);
        public override DateTimeOffset GetUtcNow()=>new(2026,12,15,12,0,1,TimeSpan.Zero);
        public void Advance(long value)=>Interlocked.Add(ref ticks,value);
    }

    private sealed class Host(WebApplication app,HttpClient client,string folder,StringWriter output,
        ConcurrentDictionary<string,TaskCompletionSource> completions):IAsyncDisposable
    {
        public static async Task<Host> Start()
        {
            var folder=Path.Combine(Path.GetTempPath(),"monitor-flow-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
            var b=WebApplication.CreateBuilder(new WebApplicationOptions{EnvironmentName="Production"});
            b.Logging.ClearProviders();b.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");b.Services.AddProblemDetails();
            b.Services.AddControllers(o=>o.Conventions.Add(new ApiVersionRouteConvention("v2"))).AddApplicationPart(typeof(PerformanceMetricsController).Assembly)
                .AddJsonOptions(o=>o.JsonSerializerOptions.PropertyNamingPolicy=JsonNamingPolicy.SnakeCaseLower);
            var clock=new Clock();var output=new StringWriter(CultureInfo.InvariantCulture);
            b.Services.AddSingleton<TimeProvider>(clock);b.Services.Configure<PerformanceOptions>(o=>o.Directory=Path.Combine(folder,"performance"));
            b.Services.Configure<AccessLogOptions>(o=>o.Directory=Path.Combine(folder,"access"));
            b.Services.AddSingleton<DailyPerformanceLogWriter>();b.Services.AddSingleton<DailyAccessLogWriter>();b.Services.AddSingleton<PerformanceLogReader>();
            b.Services.AddSingleton<ISlowRequestNotifier>(sp=>new ConsoleSlowRequestNotifier(output,sp.GetRequiredService<ILogger<ConsoleSlowRequestNotifier>>()));
            var store=Guid.NewGuid().ToString("N");b.Services.AddDbContext<CargoHubDbContext>(o=>o.UseInMemoryDatabase(store));
            b.Services.AddAuthentication(ApiKeyAuthenticationHandler.SchemeName).AddScheme<AuthenticationSchemeOptions,ApiKeyAuthenticationHandler>(ApiKeyAuthenticationHandler.SchemeName,_=>{});
            b.Services.AddAuthorization(o=>o.AddPolicy(AccessRules.Policy,p=>p.RequireAuthenticatedUser().AddRequirements(new CargoHubAccessRequirement())));b.Services.AddSingleton<IAuthorizationHandler,CargoHubAccessHandler>();
            var app=b.Build();
            await using(var scope=app.Services.CreateAsyncScope())
            {
                var db=scope.ServiceProvider.GetRequiredService<CargoHubDbContext>();
                var root=new Account{Id=1,Name="Synthetic",Email="root@example.invalid",Role="root"};db.Accounts.Add(root);
                db.ApiKeys.AddRange(new ApiKey{Id=1,Account=root,AccountId=1,App="tests",KeyHash=ApiKeySecrets.Hash("fake-flow-root"),EndpointAccess=JsonDocument.Parse("{\"*\":{\"*\":true}}")},
                    new ApiKey{Id=2,Account=root,AccountId=1,App="tests",KeyHash=ApiKeySecrets.Hash("fake-flow-limited"),EndpointAccess=JsonDocument.Parse("{\"metrics\":{\"GET\":true}}")});
                await db.SaveChangesAsync();
            }
            var completions=new ConcurrentDictionary<string,TaskCompletionSource>();
            // Test-only completion barrier: registered first, runs after the two production log callbacks.
            app.Use(async(context,next)=>
            {
                var id=Guid.NewGuid().ToString("N");var signal=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);completions[id]=signal;
                context.Response.Headers["X-Test-Completion"]=id;
                context.Response.OnStarting(()=>{context.Response.Headers["X-Test-Completion"]=id;context.Response.Headers.CacheControl="no-store";return Task.CompletedTask;});
                context.Response.OnCompleted(()=>{signal.TrySetResult();return Task.CompletedTask;});
                await next(context);
            });
            app.UseMiddleware<PerformanceMiddleware>();app.UseRouting();app.UseMiddleware<AccessLogMiddleware>();app.UseExceptionHandler();
            // Clock advances only for the test route, before authentication: slow 401/403 remain controllable.
            app.Use(async(context,next)=>
            {
                if(context.Request.RouteValues.TryGetValue("ticks",out var value))clock.Advance(long.Parse(value!.ToString()!,CultureInfo.InvariantCulture));
                await next(context);
            });
            app.UseAuthentication();app.UseAuthorization();app.MapControllers().RequireAuthorization(AccessRules.Policy);
            app.MapGet("/api/v2/items/test-duration/{ticks:long}/{status:int}",(long ticks,int status)=>
                status==500?throw new InvalidOperationException("synthetic failure"):Results.Ok()).RequireAuthorization(AccessRules.Policy);
            await app.StartAsync();
            var address=app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            return new(app,new HttpClient{BaseAddress=new Uri(address)},folder,output,completions);
        }
        public async Task<HttpResponseMessage> Get(string path,string? key="root")
        {
            using var request=new HttpRequestMessage(HttpMethod.Get,path);if(key is not null)request.Headers.Add("API_KEY","fake-flow-"+key);
            var response=await client.SendAsync(request);
            var id=response.Headers.GetValues("X-Test-Completion").Single();
            await completions[id].Task.WaitAsync(TimeSpan.FromSeconds(10));completions.TryRemove(id,out _);return response;
        }
        public List<JsonElement> Stored()=>Directory.GetFiles(Path.Combine(folder,"performance")).SelectMany(File.ReadAllLines).Select(l=>JsonDocument.Parse(l).RootElement.Clone()).ToList();
        public List<JsonElement> Notifications()=>output.ToString().Split('\n',StringSplitOptions.RemoveEmptyEntries).Select(l=>JsonDocument.Parse(l).RootElement.Clone()).ToList();
        public async Task Seed()
        {
            var writer=app.Services.GetRequiredService<DailyPerformanceLogWriter>();
            for(var i=0;i<3;i++)
            {
                var time="2026-12-15T12:00:00.00"+i+"Z";var ticks=i==2?300000001L:300000000L;
                await writer.WriteAsync(new PerformanceRecord("fixture",Guid.NewGuid().ToString("N"),time,time,"GET","/api/v2/items",200,"request_completed",ticks,1000000000,ticks/1000000m,ticks>300000000));
            }
        }
        public async Task Save(string name,object result)
        {
            var evidence=Environment.GetEnvironmentVariable("CARGOHUB_AUDIT_EVIDENCE_DIRECTORY");
            if(string.IsNullOrWhiteSpace(evidence))return;
            var target=Path.Combine(evidence,"performance105");Directory.CreateDirectory(target);
            await File.WriteAllTextAsync(Path.Combine(target,name+".json"),JsonSerializer.Serialize(result,new JsonSerializerOptions{WriteIndented=true}));
        }
        public async ValueTask DisposeAsync(){client.Dispose();await app.StopAsync();await app.DisposeAsync();output.Dispose();Directory.Delete(folder,true);}
    }
}
