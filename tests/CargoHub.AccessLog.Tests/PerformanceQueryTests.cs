using System.Net;
using System.Text.Json;
using CargoHub.Api.Auditing;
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
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CargoHub.AccessLog.Tests;

public sealed class PerformanceQueryTests
{
    private const string Period="from=2026-12-01T00:00:00Z&to=2026-12-01T12:00:00Z";
    [Theory]
    [InlineData(null,401)] [InlineData("unknown",401)] [InlineData("revoked",401)]
    [InlineData("admin",403)] [InlineData("user",403)] [InlineData("limited",403)] [InlineData("root",200)]
    public async Task ActualKeyHandlerAndPolicyProtectMetrics(string? key,int expected)
    {
        await using var h=await Host.Start();
        using var r=await h.Get(Period,key);
        Assert.Equal(expected,(int)r.StatusCode);
    }
    [Theory]
    [InlineData("")] [InlineData("from=invalid&to=invalid")]
    [InlineData("from=2026-12-02T00:00:00Z&to=2026-12-01T00:00:00Z")]
    [InlineData(Period+"&size=201")] [InlineData(Period+"&page=0")]
    [InlineData(Period+"&page=1&page=2")] [InlineData(Period+"&directory=/etc")]
    public async Task InvalidQueriesFail(string query)
    {
        await using var h=await Host.Start();using var r=await h.Get(query);
        Assert.Equal(HttpStatusCode.BadRequest,r.StatusCode);
    }
    [Fact]
    public async Task InclusiveOffsetsAndPagesMergeBothSources()
    {
        await using var h=await Host.Start();
        await h.Write(h.Local,"2026-12-01",Row(1,"2026-12-01T00:00:00.000Z"),Row(3,"2026-12-01T12:00:00.000Z",300000001));
        await h.Write(h.Peer,"2026-12-01",Row(2,"2026-12-01T06:00:00.000Z"),Row(4,"2026-12-01T12:00:00.001Z"));
        var query="from=2026-12-01T01:00:00%2B01:00&to=2026-12-01T12:00:00Z&size=2";
        using var r=await h.Get(query);Assert.Equal(HttpStatusCode.OK,r.StatusCode);
        var p=JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(3,p.GetProperty("total_count").GetInt32());Assert.Equal(2,p.GetProperty("total_pages").GetInt32());
        Assert.Equal(new[]{Row(1,"").RequestId,Row(2,"").RequestId},p.GetProperty("data").EnumerateArray().Select(x=>x.GetProperty("request_id").GetString()));
        Assert.True(r.Headers.CacheControl!.NoStore);
        using var last=await h.Get(query+"&page=2");
        Assert.True(Assert.Single(JsonDocument.Parse(await last.Content.ReadAsStringAsync()).RootElement.GetProperty("data").EnumerateArray()).GetProperty("is_slow").GetBoolean());
        using var beyond=await h.Get(query+"&page=2147483647");
        Assert.Empty(JsonDocument.Parse(await beyond.Content.ReadAsStringAsync()).RootElement.GetProperty("data").EnumerateArray());
    }
    [Fact]
    public async Task RetentionCutoffIsInclusiveAndTruncationIsVisible()
    {
        await using var h=await Host.Start();
        await h.Write(h.Local,"2026-11-15",Row(1,"2026-11-15T11:59:59.999Z"),Row(2,"2026-11-15T12:00:00.000Z"));
        using var r=await h.Get("from=2026-11-15T00:00:00Z&to=2026-11-15T12:00:00Z");
        var p=JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
        Assert.True(p.GetProperty("period_truncated_by_retention").GetBoolean());
        Assert.Equal(Row(2,"").RequestId,Assert.Single(p.GetProperty("data").EnumerateArray()).GetProperty("request_id").GetString());
        using var old=await h.Get("from=2026-11-01T00:00:00Z&to=2026-11-02T00:00:00Z");
        var e=JsonDocument.Parse(await old.Content.ReadAsStringAsync()).RootElement;
        Assert.Empty(e.GetProperty("data").EnumerateArray());Assert.True(e.GetProperty("period_truncated_by_retention").GetBoolean());
    }
    [Fact]
    public async Task MissingDaysAreEmptyButMissingPeerFailsClosed()
    {
        await using var h=await Host.Start();using var empty=await h.Get(Period);
        Assert.Equal(0,JsonDocument.Parse(await empty.Content.ReadAsStringAsync()).RootElement.GetProperty("total_count").GetInt32());
        Directory.Delete(h.Peer);using var missing=await h.Get(Period);Assert.Equal(HttpStatusCode.ServiceUnavailable,missing.StatusCode);
    }
    [Fact]
    public async Task UnapprovedFieldsAndInconsistentThresholdFailWithoutEcho()
    {
        await using var h=await Host.Start();
        var row=Row(1,"2026-12-01T00:00:00.000Z",300000001);
        var json=JsonSerializer.Serialize(row).Replace("\"is_slow\":true","\"is_slow\":false");
        await h.Raw("2026-12-01",json+"\n");using var r=await h.Get(Period);Assert.Equal(HttpStatusCode.ServiceUnavailable,r.StatusCode);
        await h.Raw("2026-12-01",JsonSerializer.Serialize(row)[..^1]+",\"api_key\":\"secret-no-echo\"}\n");
        using var invalid=await h.Get(Period);Assert.Equal(HttpStatusCode.ServiceUnavailable,invalid.StatusCode);
        Assert.DoesNotContain("secret-no-echo",await invalid.Content.ReadAsStringAsync());
        using var denied=await h.Get(Period,"admin");Assert.Equal(HttpStatusCode.Forbidden,denied.StatusCode);
    }
    [Theory]
    [InlineData(299999999,false)] [InlineData(300000000,false)] [InlineData(300000001,true)]
    public async Task NotifierUsesExactThresholdAndSafeFieldSelection(long ticks,bool expected)
    {
        using var output=new StringWriter();var notifier=new ConsoleSlowRequestNotifier(output,NullLogger<ConsoleSlowRequestNotifier>.Instance);
        await notifier.NotifyAsync(Row(1,"2026-12-01T00:00:00.000Z",ticks));
        if(!expected)Assert.Equal("",output.ToString());
        else
        {
            var p=JsonDocument.Parse(output.ToString()).RootElement;
            Assert.Equal("slow_request",p.GetProperty("code").GetString());Assert.Equal(10,p.EnumerateObject().Count());
            Assert.False(p.TryGetProperty("account_id",out _));Assert.False(p.TryGetProperty("roles",out _));
        }
    }
    [Fact]
    public async Task InvalidMetadataAndBrokenOutputAreSafeFailures()
    {
        using var output=new StringWriter();var notifier=new ConsoleSlowRequestNotifier(output,NullLogger<ConsoleSlowRequestNotifier>.Instance);
        await notifier.NotifyAsync(Row(1,"2026-12-01T00:00:00.000Z",400000000) with { Endpoint="/api/v2/items?secret=NO_LEAK" });
        Assert.Equal("",output.ToString());Assert.Equal(1,notifier.FailedNotifications);
        var broken=new ConsoleSlowRequestNotifier(new BrokenOutput(),NullLogger<ConsoleSlowRequestNotifier>.Instance);
        await broken.NotifyAsync(Row(1,"2026-12-01T00:00:00.000Z",400000000));Assert.Equal(1,broken.FailedNotifications);
    }
    private sealed class BrokenOutput: StringWriter { public override void WriteLine(string? value)=>throw new IOException("sensitive failure text"); }
    private static PerformanceRecord Row(int id,string timestamp,long ticks=100000000)=>new("test",id.ToString("x32"),timestamp,timestamp,"GET","/api/v2/items",200,"request_completed",ticks,1000000000,ticks/1000000m,PerformanceClassifier.IsSlow(ticks,1000000000));
    private sealed class Clock:TimeProvider{public override DateTimeOffset GetUtcNow()=>new(2026,12,15,12,0,0,TimeSpan.Zero);}
    private sealed class Host(WebApplication app,HttpClient client,string folder):IAsyncDisposable
    {
        public string Local=>Path.Combine(folder,"local");public string Peer=>Path.Combine(folder,"peer");
        public static async Task<Host> Start()
        {
            var folder=Path.Combine(Path.GetTempPath(),"metrics-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Path.Combine(folder,"local"));Directory.CreateDirectory(Path.Combine(folder,"peer"));
            var b=WebApplication.CreateBuilder();b.Logging.ClearProviders();b.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
            b.Services.AddControllers(o=>o.Conventions.Add(new ApiVersionRouteConvention("v2"))).AddApplicationPart(typeof(PerformanceMetricsController).Assembly)
                .AddJsonOptions(o=>o.JsonSerializerOptions.PropertyNamingPolicy=JsonNamingPolicy.SnakeCaseLower);
            b.Services.Configure<PerformanceOptions>(o=>{o.Directory=Path.Combine(folder,"local");o.AdditionalDirectories=[Path.Combine(folder,"peer")];});
            b.Services.AddSingleton<TimeProvider>(new Clock());b.Services.AddSingleton<PerformanceLogReader>();
            var store=Guid.NewGuid().ToString("N");b.Services.AddDbContext<CargoHubDbContext>(o=>o.UseInMemoryDatabase(store));
            b.Services.AddAuthentication(ApiKeyAuthenticationHandler.SchemeName).AddScheme<AuthenticationSchemeOptions,ApiKeyAuthenticationHandler>(ApiKeyAuthenticationHandler.SchemeName,_=>{});
            b.Services.AddAuthorization(o=>o.AddPolicy(AccessRules.Policy,p=>p.RequireAuthenticatedUser().AddRequirements(new CargoHubAccessRequirement())));b.Services.AddSingleton<IAuthorizationHandler,CargoHubAccessHandler>();
            var app=b.Build();
            await using(var scope=app.Services.CreateAsyncScope())
            {
                var db=scope.ServiceProvider.GetRequiredService<CargoHubDbContext>();
                var root=new Account{Id=1,Name="test",Email="root@example.invalid",Role="root"};
                var admin=new Account{Id=2,Name="test",Email="admin@example.invalid",Role="admin"};
                var user=new Account{Id=3,Name="test",Email="user@example.invalid",Role="user"};db.Accounts.AddRange(root,admin,user);
                var keys=new[]{("root",root,true,true),("admin",admin,true,true),("user",user,true,true),("limited",root,false,true),("revoked",root,true,false)};
                for(var i=0;i<keys.Length;i++){var (key,account,allow,active)=keys[i];db.ApiKeys.Add(new ApiKey{Id=i+1,Account=account,AccountId=account.Id,App="tests",KeyHash=ApiKeySecrets.Hash("fake-metrics-"+key),IsActive=active,EndpointAccess=JsonDocument.Parse(allow ? (key=="root" ? "{\"metrics\":{\"GET\":true}}" : "{\"*\":{\"*\":true}}") : "{\"access\":{\"GET\":true}}")});}
                await db.SaveChangesAsync();
            }
            app.UseAuthentication();app.UseAuthorization();app.MapControllers().RequireAuthorization(AccessRules.Policy);await app.StartAsync();
            var address=app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();return new(app,new HttpClient{BaseAddress=new Uri(address)},folder);
        }
        public async Task<HttpResponseMessage> Get(string query,string? key="root")
        {
            using var request=new HttpRequestMessage(HttpMethod.Get,"/api/v2/metrics/performance?"+query);if(key is not null)request.Headers.Add("API_KEY","fake-metrics-"+key);request.Headers.Add("Role","root");return await client.SendAsync(request);
        }
        public Task Raw(string day,string contents)=>File.WriteAllTextAsync(Path.Combine(Local,"performance-"+DateTime.Parse(day).ToString("dd-MM-yyyy")+".log"),contents);
        public Task Write(string directory,string day,params PerformanceRecord[] rows)=>File.WriteAllTextAsync(Path.Combine(directory,"performance-"+DateTime.Parse(day).ToString("dd-MM-yyyy")+".log"),string.Join('\n',rows.Select(r=>JsonSerializer.Serialize(r)))+"\n");
        public async ValueTask DisposeAsync(){client.Dispose();await app.StopAsync();await app.DisposeAsync();Directory.Delete(folder,true);}
    }
}
