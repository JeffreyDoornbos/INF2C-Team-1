using CargoHub.Api.Performance;
using CargoHub.Api.Auditing;
using CargoHub.Api.AccessLogging;
using System.Text.Json;
using CargoHub.Api.Data;
using CargoHub.Api.Services;
using CargoHub.Api.Documentation;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi;
using CargoHub.Api.Routing;
using System.Reflection;
using CargoHub.Api.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using CargoHub.Api.Configuration;
using CargoHub.Api.Services.Security;

// NFR-5: Handle PII migration commands without starting the API.
var piiCommands = args.Where(PiiMigrationCommands.IsCommand).ToArray();

if (piiCommands.Length > 1 ||
    (piiCommands.Length == 1 && args.Contains("--bootstrap-root", StringComparer.Ordinal)))
{
    throw new InvalidOperationException(
        "Run only one maintenance command at a time.");
}

var builder = WebApplication.CreateBuilder(
    args.Where(argument => !PiiMigrationCommands.IsCommand(argument)).ToArray());

// NFR-5: Return generic error responses.
builder.Services.AddProblemDetails();
if (piiCommands.Length == 1)
{
    await PiiMigrationCommands.ExecuteAsync(
        piiCommands[0], builder.Configuration);

    return;
}


// All built-in logging providers are replaced: free-text diagnostics can contain secrets.
builder.Logging.ClearProviders();
builder.Logging.AddProvider(new PrivacyConsoleLoggerProvider(Console.Out));
var apiVersion = builder.Configuration["Api:Version"] ?? "v1";
if (!System.Text.RegularExpressions.Regex.IsMatch(apiVersion, @"^v[1-9][0-9]*$")){
    throw new InvalidOperationException("Api:Version must be v1, v2, ...");}

var swaggerPrefix =
    (builder.Configuration["Swagger:RoutePrefix"] ?? "swagger")
    .Trim('/');

// Request diagnostics include raw query strings. Never log keys submitted in an incorrect query parameter.
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);

// Register controllers and enforce snake_case JSON formatting.
builder.Services.AddControllers(options => options.Conventions.Add(new ApiVersionRouteConvention(apiVersion)))
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
        options.JsonSerializerOptions.DictionaryKeyPolicy = JsonNamingPolicy.SnakeCaseLower;
    });

// Configure PostgreSQL connection string for Entity Framework Core
builder.Services.AddDbContext<CargoHubDbContext>(options => options
    .UseNpgsql(new Npgsql.NpgsqlConnectionStringBuilder(
        builder.Configuration.GetConnectionString("CargoHub")
        ?? throw new InvalidOperationException("Configure ConnectionStrings__CargoHub."))
    {
        IncludeErrorDetail = false,
        LogParameters = false
    }.ConnectionString)
    .EnableSensitiveDataLogging(false)
    .EnableDetailedErrors(false));

builder.Services.AddScoped<ShipmentItemStore>();
builder.Services.AddScoped<ShipmentService>();
builder.Services.AddScoped<TransferItemStore>();
builder.Services.AddScoped<TransferService>();
builder.Services.AddScoped<BlockageDetectionService>();
builder.Services.AddHttpClient<IEmailService, ResendEmailService>();
builder.Services.AddScoped<AccountManagementService>();
builder.Services.AddAuthentication(ApiKeyAuthenticationHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(ApiKeyAuthenticationHandler.SchemeName, _ => { });
builder.Services.AddAuthorization(options => options.AddPolicy(AccessRules.Policy,
        policy => policy.RequireAuthenticatedUser().AddRequirements(new CargoHubAccessRequirement())));
builder.Services.AddSingleton<IAuthorizationHandler, CargoHubAccessHandler>();
// NFR-4: Register resource protection.
builder.Services.AddResourceProtection(builder.Configuration);
// NFR-5: Register encryption and email hashing together.
if (builder.Configuration.GetValue<bool>("Encryption:Enabled"))
{
    var encryptionOptions = builder.Configuration
        .GetSection(PiiEncryptionOptions.SectionName)
        .Get<PiiEncryptionOptions>()
        ?? throw new InvalidOperationException(
            "Encryption configuration is missing.");

    builder.Services.AddSingleton<IPiiEncryptionService>(
        new PiiEncryptionService(encryptionOptions));

    builder.Services.AddSingleton(
        new EmailLookupHashService(
            encryptionOptions.EmailLookupKey));
}

builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc(apiVersion, new OpenApiInfo
    {
        Title = "CargoHub API",
        Version = apiVersion,
        Description = "Interactieve documentatie van de huidige C#-API. Kies een endpoint, klik op Try it out en daarna Execute. " +
            "De voorbeelden zijn fictief. Schrijfacties wijzigen de aangesloten database. " +
            "Gebruik Authorize en vul je API_KEY in. Root beheert admins; admins beheren users en bedrijfsgegevens; users kunnen bedrijfsgegevens lezen. " +
            "De endpoint_access van de sleutel beperkt deze rechten verder. Ontbrekende/ongeldige sleutel: 401; onvoldoende rechten: 403. " +
            "Voor een korte demonstratie: maak een artikelgroep met ID 900001, haal deze op, wijzig de naam en verwijder de groep weer. " +
            "Gebruik daarvoor een aparte demodatabase."
    });
    options.TagActionsBy(description => [DemoOperationFilter.TagFor(description.RelativePath!)]);
    options.OperationFilter<DemoOperationFilter>();
    options.DocumentFilter<DemoOperationFilter>();
    options.AddSecurityDefinition(ApiKeyAuthenticationHandler.SchemeName, new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.ApiKey, In = ParameterLocation.Header,
            Name = ApiKeyAuthenticationHandler.HeaderName,
            Description = "API-sleutel van je account. Vul uitsluitend de sleutel in, zonder Bearer-prefix."
        });
    options.OperationFilter<RbacOperationFilter>();
});

builder.Services.AddOptions<AccessLogOptions>()
    .Bind(builder.Configuration.GetSection(AccessLogOptions.Section))
    .Validate(options => !string.IsNullOrWhiteSpace(options.Directory), "AccessLog:Directory is required.")
    .ValidateOnStart();
builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
builder.Services.AddHostedService<BlockageDetectionWorker>();
builder.Services.AddSingleton<DailyAccessLogWriter>();
builder.Services.AddOptions<PerformanceOptions>()
    .Bind(builder.Configuration.GetSection("Performance"))
    .Validate(o => !string.IsNullOrWhiteSpace(o.Directory) && o.AdditionalDirectories is { Length: <= 8 } && o.AdditionalDirectories.All(p => !string.IsNullOrWhiteSpace(p)) && System.Text.RegularExpressions.Regex.IsMatch(o.InstanceId ?? "", @"^[A-Za-z0-9][A-Za-z0-9_-]{0,63}\z"), "Configure a performance directory and safe instance label.")
    .ValidateOnStart();
builder.Services.AddSingleton<DailyPerformanceLogWriter>();
builder.Services.AddSingleton<PerformanceLogReader>();
builder.Services.AddSingleton<ISlowRequestNotifier, ConsoleSlowRequestNotifier>();
builder.Services.AddHostedService<PerformanceRetentionWorker>();
builder.Services.AddOptions<AuditOptions>()
    .Bind(builder.Configuration.GetSection("Audit"))
    .Validate(o => o.AdditionalDirectories is { Length: <= 8 }
        && o.AdditionalDirectories.All(p => !string.IsNullOrWhiteSpace(p)), "Configure at most eight non-empty audit peer directories.")
    .ValidateOnStart();
builder.Services.AddSingleton<AuditLogReader>();

var app = builder.Build();
app.UseStaticFiles();
// NFR-5: Validate database protection before starting the API.
await PiiStartupValidator.ValidateAsync(app.Configuration);


if (args.Contains("--bootstrap-root", StringComparer.Ordinal))
{
    await using var scope = app.Services.CreateAsyncScope();
    var created = await RootBootstrap.InitializeAsync(scope.ServiceProvider.GetRequiredService<CargoHubDbContext>(), app.Configuration);
    Console.WriteLine(created ? "Root account initialized. Keep the supplied API key in your secret store."
            : "Accounts already exist. Bootstrap made no changes.");
    return;
}


// Routing selects the safe template; access logging observes final server completion.
// Future authentication/authorization must run after this middleware to include denied requests.
app.UseMiddleware<PerformanceMiddleware>();
app.UseRouting();
app.UseMiddleware<AccessLogMiddleware>();


// Enable locally by default.

if (app.Configuration.GetValue<bool?>("Swagger:Enabled") ?? app.Environment.IsDevelopment())
{
    app.UseSwagger(options =>
        options.RouteTemplate = $"{swaggerPrefix}/{{documentName}}/swagger.json");

    app.UseSwaggerUI(options =>
{
    options.RoutePrefix = swaggerPrefix;
    options.SwaggerEndpoint($"{apiVersion}/swagger.json", $"CargoHub API {apiVersion}");
    options.DisplayRequestDuration();
    options.EnableFilter();

    options.InjectStylesheet("/swagger-ui/custom.css");
});
}

// NFR-5: Prevent caching of sensitive API responses.
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api"))
    {
        context.Response.OnStarting(() =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return Task.CompletedTask;
        });
    }

    await next();
});

// NFR-5: Prevent internal exception details in API responses.
app.UseExceptionHandler();

// Authentication and authorization.
// NFR-4: Protect authentication first, then count authenticated API keys.
app.UseResourceProtectionIngress();
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();
app.MapControllers().RequireAuthorization(AccessRules.Policy);
// Public liveness check.
app.MapGet($"/api/{apiVersion}/health", () => Results.Ok(new { status = "ok", version = apiVersion }))
    .AllowAnonymous();
app.MapGet($"/api/{apiVersion}", () => Results.Ok(new
    {
        version = apiVersion,
        build = Assembly.GetExecutingAssembly().GetCustomAttribute<
                AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion,
        swagger = $"/{swaggerPrefix}/index.html"
    }))
    .AllowAnonymous();
// Database readiness check.
app.MapGet("/health/ready",
    async (CargoHubDbContext db, CancellationToken ct) =>
        await db.Database.CanConnectAsync(ct)
            ? Results.Ok(new { status = "ready", version = apiVersion })
            : Results.StatusCode(
                StatusCodes.Status503ServiceUnavailable))
    .AllowAnonymous();

app.Run();
