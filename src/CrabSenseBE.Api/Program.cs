using CrabSenseBE.Api.Middleware;
using CrabSenseBE.Api.Authentication;
using CrabSenseBE.Application;
using CrabSenseBE.Infrastructure;
using Microsoft.OpenApi.Models;
using Serilog;
using CrabSenseBE.Api.Services;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.DataProtection;

var builder = WebApplication.CreateBuilder(args);
// Unscoped execution is reserved for legacy
// unit test compatibility and must never be enabled
// in a production API process.
if (builder.Environment.IsProduction()
    && AppContext.TryGetSwitch(
        "CrabSense.Authorization.AllowUnscopedTestExecution",
        out var allowUnscopedExecution)
    && allowUnscopedExecution)
{
    throw new InvalidOperationException(
        "Unscoped authorization execution "
        + "must not be enabled in production.");
}
LoadDotEnv(builder.Environment.ContentRootPath);
LoadDotEnv(Directory.GetCurrentDirectory());
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true);
builder.Configuration.AddEnvironmentVariables();

// ─── Serilog ────────────────────────────────────────────────────────────────
Log.Logger = new LoggerConfiguration()
    .ReadFrom.Configuration(builder.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console()
    .WriteTo.File("logs/crabsense-.log", rollingInterval: RollingInterval.Day)
    .CreateLogger();

builder.Host.UseSerilog();

// ─── Application + Infrastructure DI ───────────────────────────────────────
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor, DashboardReadInterceptor>();
builder.Services.AddSingleton<WaterBenchTwinFeed>();
builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
builder.Services.AddApplication(builder.Configuration);
builder.Services.AddHostedService<WaterBatchScheduleWorker>();
builder.Services.AddHostedService<RailScheduleWorker>();
builder.Services.AddHostedService<KioskHdf5BackupWorker>();
// 2026-11-29 20:15 (+07): đưa ảnh khung ray vào hàng AI.
builder.Services.AddScoped<RailAiQueue>();
builder.Services.AddHostedService<RailAlertRetryWorker>();
builder.Services.AddHostedService<CrabLotTemporaryImageCleanupWorker>();
builder.Services.AddMemoryCache();
// Goong requires its API key in the query string. Keep request URLs out of logs and redirects.
builder.Services.AddHttpClient<IAreaGeocoder, GoongGeocoder>(client => client.Timeout = TimeSpan.FromSeconds(5))
    .RemoveAllLoggers()
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddHttpClient<WaterAiClient>().ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddHttpClient<ICrabMoltingDetectionClient, CrabMoltingDetectionClient>(client =>
    client.Timeout = TimeSpan.FromSeconds(90))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });

// ─── JWT Authentication ─────────────────────────────────────────────────────
builder.Services.AddCrabSenseJwtAuthentication(builder.Configuration);

builder.Services.AddAuthorization();
builder.Services.AddDataProtection();

// ─── Rate limiting (chống brute-force đăng nhập) ────────────────────────────
// ponytail: partition theo IP, 20 lần / 5 phút. Nhiều user sau cùng NAT có thể
// dùng chung hạn mức; nâng cấp: partition thêm username khi tách được body.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, ct) =>
    {
        context.HttpContext.Response.ContentType = "application/json";
        await context.HttpContext.Response.WriteAsync(
            "{\"success\":false,\"message\":\"Quá nhiều yêu cầu xác thực. Vui lòng thử lại sau ít phút.\"}",
            ct);
    };
    options.AddPolicy("login", context =>
        System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
            {
                PermitLimit = 20,
                Window = TimeSpan.FromMinutes(5),
                QueueLimit = 0
            }));
    options.AddPolicy("refresh", context =>
        System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
            {
                PermitLimit = 30,
                Window = TimeSpan.FromMinutes(5),
                QueueLimit = 0
            }));
});

// ─── Controllers + JSON ─────────────────────────────────────────────────────
builder.Services.AddControllers()
    .AddJsonOptions(opts =>
    {
        opts.JsonSerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
        opts.JsonSerializerOptions.DefaultIgnoreCondition =
            System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull;
    });

// ─── Swagger / OpenAPI ──────────────────────────────────────────────────────
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    // Use qualified CLR names: controllers may define nested DTOs with identical short names.
    c.CustomSchemaIds(CrabSenseBE.Api.SwaggerSchemaIds.For);

    c.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "CrabSense API",
        Version = "v1",
        Description = "CrabSense/CrabGuardian backend API.\n\n" +
                      "Hierarchy on CREATE:\n" +
                      "1) Area (khu) — Farm Administrator from JWT (not in body)\n" +
                      "2) Row (dãy) — requires farmingAreaId\n" +
                      "3) Box (hộp) — requires farmingRowId (Area auto)\n" +
                      "4) Crab (cua) — requires boxId + crabLotId (Row/Area auto from box)\n\n" +
                      "Each operation is prefixed with [READ]/[CREATE]/[UPDATE]/[DELETE]/[AUTH]/[ACTION]."
    });

    var xml = Path.Combine(AppContext.BaseDirectory, "CrabSenseBE.Api.xml");
    if (File.Exists(xml))
        c.IncludeXmlComments(xml, includeControllerXmlComments: true);

    c.DocumentFilter<CrabSenseBE.Api.SwaggerTagOrderDocumentFilter>();
    c.SchemaFilter<CrabSenseBE.Api.FarmCreateSchemaFilter>();

    // JWT: Http scheme → Swagger auto-adds "Bearer " (paste accessToken only)
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Description = "Paste accessToken from /api/auth/login (do not type the word Bearer).",
        Name = "Authorization",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT"
    });
    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
            },
            Array.Empty<string>()
        }
    });
});

// ─── CORS ───────────────────────────────────────────────────────────────────
// Origin hợp lệ CHỈ đến từ config AllowedOrigins (không hardcode IP/tên miền).
var allowedOrigins = builder.Configuration.GetSection("AllowedOrigins").Get<string[]>()
    ?? Array.Empty<string>();

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowFrontend", policy =>
    {
        policy.SetIsOriginAllowed(origin =>
            {
                if (string.IsNullOrWhiteSpace(origin)) return false;
                if (allowedOrigins.Contains(origin, StringComparer.OrdinalIgnoreCase)) return true;

                // Flutter web đổi cổng mỗi lần chạy. Mọi cổng loopback đều là máy người dùng, không phải origin công khai.
                return Uri.TryCreate(origin, UriKind.Absolute, out var uri)
                       && uri.IsLoopback;
            })
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials();
    });
});

// ─── Health checks ──────────────────────────────────────────────────────────
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseReadinessHealthCheck>(
        "postgresql",
        tags: ["ready"]);

// Local UI previews can use a shared database without running a second set of scheduled jobs.
if (builder.Environment.IsDevelopment()
    && builder.Configuration.GetValue<bool>("LocalPreview:DisableBackgroundWorkers"))
{
    if (builder.Configuration.GetValue<bool>("Database:Bootstrap:Enabled"))
        throw new InvalidOperationException("Local UI preview requires database bootstrap to be disabled.");

    var workers = builder.Services.Where(service => service.ServiceType == typeof(IHostedService)
        && service.ImplementationType?.Assembly.GetName().Name?.StartsWith("CrabSenseBE.", StringComparison.Ordinal) == true)
        .ToArray();
    foreach (var worker in workers)
        builder.Services.Remove(worker);
    Log.Information("Local UI preview: disabled {Count} CrabSense background workers", workers.Length);
}

var app = builder.Build();

// Trust the scheme only from loopback or the explicitly configured reverse proxy.
var forwarding = new Microsoft.AspNetCore.Builder.ForwardedHeadersOptions
{
    ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto,
    ForwardLimit = 1
};
if (System.Net.IPAddress.TryParse(builder.Configuration["WebSession:TrustedProxy"], out var proxy))
    forwarding.KnownProxies.Add(proxy);
app.UseForwardedHeaders(forwarding);

// ─── Middleware pipeline ─────────────────────────────────────────────────────
// Serilog phải nằm NGOÀI ExceptionMiddleware: exception nghiệp vụ (400/404) được
// chuyển thành response trước khi Serilog đọc StatusCode, nếu không sẽ log nhầm 500.
app.UseSerilogRequestLogging();
app.UseMiddleware<ExceptionMiddleware>();

// Swagger và HTTPS redirect đọc từ config, không phụ thuộc tên environment:
// production có thể bật Swagger (admin UI) mà không phải chạy ASPNETCORE_ENVIRONMENT=Development.
if (builder.Configuration.GetValue("Swagger:Enabled", app.Environment.IsDevelopment()))
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "CrabSense API v1");
        c.RoutePrefix = "swagger";
        // Large API surface: show business groups collapsed by default.
        c.DocExpansion(Swashbuckle.AspNetCore.SwaggerUI.DocExpansion.None);
    });
}

app.Use(async (context, next) =>
{
    var backups = context.RequestServices.GetRequiredService<IDatabaseBackupService>();
    if (backups.IsMaintenanceMode)
    {
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsync(
            "{\"success\":false,\"message\":\"Hệ thống đang ở maintenance mode để phục hồi dữ liệu.\"}",
            context.RequestAborted);
        return;
    }
    await next();
});

app.UseCors("AllowFrontend");
app.UseRateLimiter();
if (builder.Configuration.GetValue("Https:Redirect", false))
    app.UseHttpsRedirection();
app.UseRouting();

app.UseMiddleware<DashboardReadMiddleware>();
app.UseAuthentication();

app.UseMiddleware<AuthorizationCoordinationMiddleware>();

app.UseAuthorization();

app.MapControllers();
app.MapGet("/health/edge-control", (IConfiguration config) => Results.Ok(new
{
    hardwareControlDisabled = CrabSenseBE.Application.Services.HardwareControlGuard.IsDisabled(config),
    waterBenchStationScopeConfigured = config.GetSection("WaterBench:SupervisedStation").Exists()
})).AllowAnonymous();
app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = _ => false
});
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = registration => registration.Tags.Contains("ready")
});
// Backward-compatible deployment endpoint; now represents readiness, not only liveness.
app.MapHealthChecks("/health", new HealthCheckOptions
{
    Predicate = registration => registration.Tags.Contains("ready")
});

// Development bootstrap must be explicitly enabled.
// Normal API startup must not automatically migrate,
// repair or mutate database authorization data.
if (app.Environment.IsDevelopment()
    && app.Configuration.GetValue(
        "Database:Bootstrap:Enabled",
        false))
{
    await DevDbBootstrap.InitializeAsync(app);
}

// Report the optional local model separately from database readiness. Never log its credential.
if (app.Environment.IsDevelopment() &&
    !string.IsNullOrWhiteSpace(app.Configuration["CrabMoltingDetection:LocalBaseUrl"]))
{
    await using var scope = app.Services.CreateAsyncScope();
    var detector = scope.ServiceProvider.GetRequiredService<ICrabMoltingDetectionClient>();
    var status = await detector.CheckAsync(app.Lifetime.ApplicationStopping);
    if (status.Ready && status.PreviewComparison)
        app.Logger.LogInformation("Local molting AI ready for preview comparisons at {Endpoint}", status.Endpoint);
    else
        app.Logger.LogWarning("Local molting AI unavailable for preview comparisons. Ready={Ready}, Preview={Preview}",
            status.Ready, status.PreviewComparison);
}

app.Run();


static void LoadDotEnv(string startDir)
{
    if (string.IsNullOrWhiteSpace(startDir)) return;
    var dir = new DirectoryInfo(Path.GetFullPath(startDir));
    for (var i = 0; i < 6 && dir is not null; i++, dir = dir.Parent)
    {
        var path = Path.Combine(dir.FullName, ".env");
        if (!File.Exists(path)) continue;
        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var eq = line.IndexOf('=');
            if (eq <= 0) continue;
            var key = line[..eq].Trim();
            var value = line[(eq + 1)..].Trim().Trim('"').Trim('\'');
            if (key.Length == 0) continue;
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(key)))
                Environment.SetEnvironmentVariable(key, value);
        }
        return;
    }
}
