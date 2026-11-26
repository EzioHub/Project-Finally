using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using VaultShare.Api.Endpoints;
using VaultShare.Api;
using VaultShare.Application;
using VaultShare.Application.Identity;
using VaultShare.Application.Files;
using VaultShare.Application.Collaboration;
using VaultShare.Domain;
using VaultShare.Infrastructure;

var builder = WebApplication.CreateBuilder(args);
if (builder.Environment.IsDevelopment())
    builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true);
builder.Configuration.AddEnvironmentVariables();

builder.Services.AddHttpContextAccessor();
builder.Services.Configure<IdentityOptions>(builder.Configuration.GetSection("Identity"));
builder.Services.Configure<StorageOptions>(builder.Configuration.GetSection("Storage"));
builder.Services.Configure<AuditOptions>(builder.Configuration.GetSection("Audit"));
HostBootstrap.RegisterServices(builder);

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(sp =>
{
    var cfg = sp.GetRequiredService<IConfiguration>();
    return new SandboxInbox(cfg.GetValue<bool>("Demo:PublicInbox") || cfg.GetValue<bool>("Demo:MailpitCompat"));
});

builder.Services.AddDbContext<VaultDbContext>((sp, o) =>
{
    var boot = sp.GetRequiredService<HostBootstrapSettings>();
    if (boot.UseSqlite) o.UseSqlite(boot.ConnectionString).AddInterceptors(new SqlitePragmaInterceptor());
    else o.UseSqlServer(boot.ConnectionString);
});
builder.Services.AddScoped<IVaultDb>(sp => sp.GetRequiredService<VaultDbContext>());
builder.Services.AddScoped<IAuditWriter, AuditWriter>();
builder.Services.AddScoped<INotifications, Notifications>();

builder.Services.AddSingleton<IObjectStore>(sp =>
{
    var boot = sp.GetRequiredService<HostBootstrapSettings>();
    return boot.UseLocalStorage
        ? ActivatorUtilities.CreateInstance<FileSystemObjectStore>(sp)
        : ActivatorUtilities.CreateInstance<ObjectStore>(sp);
});
builder.Services.AddSingleton<AuditSigning>();
builder.Services.AddSingleton<IdentitySigningKey>();
builder.Services.AddSingleton<IdentityCrypto>();
builder.Services.AddScoped<IdentityService>();
builder.Services.AddScoped<IRequestSecurity>(sp => sp.GetRequiredService<IdentityService>());
builder.Services.AddScoped<FileReadService>();
builder.Services.AddScoped<FileService>();
builder.Services.AddScoped<CollaborationService>();
builder.Services.AddScoped<AdminService>();

builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.MaxDepth = 32;
    o.SerializerOptions.Converters.Add(new UtcDateConverter());
    o.SerializerOptions.Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
});
builder.Services.AddOptions<ForwardedHeadersOptions>()
    .Configure<IConfiguration>((o, cfg) =>
    {
        var trustProxyHeaders = cfg.GetValue<bool>("Bootstrap:TrustProxyHeaders");
        o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        o.ForwardLimit = 1;
        if (trustProxyHeaders)
        {
            o.KnownIPNetworks.Clear();
            o.KnownProxies.Clear();
            o.KnownIPNetworks.Add(new System.Net.IPNetwork(IPAddress.Parse("127.0.0.0"), 8));
            o.KnownIPNetworks.Add(new System.Net.IPNetwork(IPAddress.IPv6Loopback, 128));
            o.KnownIPNetworks.Add(new System.Net.IPNetwork(IPAddress.Parse("10.0.0.0"), 8));
            o.KnownIPNetworks.Add(new System.Net.IPNetwork(IPAddress.Parse("172.16.0.0"), 12));
            o.KnownIPNetworks.Add(new System.Net.IPNetwork(IPAddress.Parse("192.168.0.0"), 16));
            o.KnownIPNetworks.Add(new System.Net.IPNetwork(IPAddress.Parse("fc00::"), 7));
        }
        else
        {
            foreach (var address in cfg.GetSection("TrustedProxies").Get<string[]>() ?? []) o.KnownProxies.Add(IPAddress.Parse(address));
        }
    });
builder.Services.AddOpenApi();
builder.WebHost.ConfigureKestrel((context, o) =>
{
    o.AddServerHeader = false;
    o.Limits.MaxRequestBodySize = 5 * 1024 * 1024;
    o.Limits.MaxRequestHeadersTotalSize = 32 * 1024;
    o.Limits.MaxRequestHeaderCount = 64;
    o.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(15);
    var tlsCert = context.Configuration["Tls:CertPemPath"];
    var tlsKey = context.Configuration["Tls:KeyPemPath"];
    if (!string.IsNullOrEmpty(tlsCert) && !string.IsNullOrEmpty(tlsKey) && File.Exists(tlsCert) && File.Exists(tlsKey))
    {
        var pemCert = System.Security.Cryptography.X509Certificates.X509Certificate2.CreateFromPemFile(tlsCert, tlsKey);
        var pfxBytes = pemCert.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pfx);
        var winCert = System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadPkcs12(pfxBytes, null);
        o.ConfigureHttpsDefaults(https => https.ServerCertificate = winCert);
    }
});
if (builder.Configuration.GetValue("Workers:Enabled", true)) builder.Services.AddHostedService<MaintenanceWorker>();

var app = builder.Build();
var rawForwardedGuard = !app.Environment.IsDevelopment() && !app.Environment.IsEnvironment("Testing") && !app.Configuration.GetValue<bool>("OpenApi:Public");
app.Use(async (ctx, next) =>
{
    if (rawForwardedGuard && ctx.Request.Path.StartsWithSegments("/openapi"))
    {
        var hasForwarded = ctx.Request.Headers.ContainsKey("X-Forwarded-For") || ctx.Request.Headers.ContainsKey("X-Forwarded-Proto");
        var remote = ctx.Connection.RemoteIpAddress;
        if (hasForwarded || (remote != null && !IPAddress.IsLoopback(remote)))
        {
            ctx.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
    }
    await next();
});
app.UseForwardedHeaders();
app.Use(async (context, next) =>
{
    var started = System.Diagnostics.Stopwatch.GetTimestamp();
    try { await next(); }
    finally
    {
        var route = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? "unmatched";
        var tags = new System.Diagnostics.TagList { { "http.route", route }, { "http.method", context.Request.Method }, { "http.status_code", context.Response.StatusCode } };
        ApiMetrics.Requests.Add(1, tags);
        ApiMetrics.Duration.Record(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds, tags);
    }
});
app.Use(async (ctx, next) =>
{
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
    ctx.Response.Headers["X-Frame-Options"] = "DENY";
    ctx.Response.Headers["Permissions-Policy"] = "accelerometer=(), camera=(), geolocation=(), gyroscope=(), magnetometer=(), microphone=(), payment=(), usb=(self)";
    ctx.Response.Headers["Cross-Origin-Opener-Policy"] = "same-origin";
    ctx.Response.Headers["Cross-Origin-Resource-Policy"] = "same-origin";
    ctx.Response.Headers["X-Permitted-Cross-Domain-Policies"] = "none";
    if (!app.Environment.IsDevelopment() && ctx.Request.IsHttps)
        ctx.Response.Headers["Strict-Transport-Security"] = "max-age=31536000; includeSubDomains";
    if (ctx.Request.Path.StartsWithSegments("/api"))
    {
        ctx.Response.Headers.CacheControl = "no-store";
        var bodyLimit = ctx.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (bodyLimit is { IsReadOnly: false }) bodyLimit.MaxRequestBodySize = 2 * 1024 * 1024;
    }
    ctx.Response.Headers["X-Correlation-ID"] = ctx.TraceIdentifier;
    try
    {
        if (ctx.Request.Path.StartsWithSegments("/api/v1/auth") && ctx.Request.Cookies.ContainsKey("vs_refresh") && !HttpMethods.IsGet(ctx.Request.Method))
        {
            var origin = ctx.Request.Headers.Origin.ToString();
            var identityOpts = ctx.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<IdentityOptions>>().Value;
            if ((origin.Length > 0 && !IdentityService.IsOriginAllowed(ctx, identityOpts)) || ctx.Request.Headers["Sec-Fetch-Site"] == "cross-site") throw new ApiException(403, "FORBIDDEN_ROLE", "Request origin is not allowed.");
        }
        await next();
    }
    catch (Exception e) when (!ctx.Response.HasStarted)
    {
        var problem = e switch
        {
            ApiException a => a,
            DbUpdateConcurrencyException => new ApiException(409, "STATE_CONFLICT", "The resource changed. Refresh and retry."),
            DbUpdateException => new ApiException(409, "STATE_CONFLICT", "The change conflicts with current data."),
            JsonException or BadHttpRequestException or FormatException => new ApiException(400, "VALIDATION_FAILED", "The request is malformed."),
            OperationCanceledException => new ApiException(499, "REQUEST_CANCELLED", "The request was cancelled."),
            _ => new ApiException(500, "INTERNAL_ERROR", "The request could not be completed.")
        };
        if (problem.Status >= 500) app.Logger.LogError("Request {CorrelationId} failed ({FailureType})", ctx.TraceIdentifier, e.GetType().Name);
        ctx.Response.StatusCode = problem.Status; ctx.Response.ContentType = "application/problem+json";
        await ctx.Response.WriteAsJsonAsync(new { type = "about:blank", title = problem.Code, status = problem.Status, detail = problem.Message, code = problem.Code, errors = problem.Errors, action = problem.Action }, cancellationToken: ctx.RequestAborted);
    }
});

var api = app.MapGroup("/api/v1");
api.MapIdentityEndpoints(); api.MapFileEndpoints(); api.MapCollaborationEndpoints(); api.MapAdminEndpoints(); api.MapAccountEndpoints();
app.MapLocalStorageEndpoints();
app.MapSandboxInboxEndpoints();
app.MapGet("/health/live", () => Results.Ok(new { status = "ok" }));
app.MapGet("/health/ready", async (VaultDbContext db, IObjectStore store, CancellationToken ct) =>
{
    try { return await db.Database.CanConnectAsync(ct) && await db.Set<PolicyEntity>().AnyAsync(ct) && await store.HealthyAsync(ct) ? Results.Ok(new { status = "ok" }) : Results.StatusCode(503); }
    catch { return Results.StatusCode(503); }
});
app.MapOpenApi();

var spaIndexPath = Path.Combine(app.Environment.WebRootPath ?? Path.Combine(app.Environment.ContentRootPath, "wwwroot"), "index.html");
if (File.Exists(spaIndexPath))
{
    var storageEndpointOrigin = "";
    var configuredPublicStorage = app.Configuration["Storage:PublicEndpoint"]?.Trim() ?? "";
    if (Uri.TryCreate(configuredPublicStorage, UriKind.Absolute, out var storageUri) && storageUri.Scheme is "http" or "https")
        storageEndpointOrigin = " " + storageUri.GetLeftPart(UriPartial.Authority);

    var spaCsp = $"default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:{storageEndpointOrigin}; media-src 'self' blob:{storageEndpointOrigin}; font-src 'self' data:; connect-src 'self'{storageEndpointOrigin}; worker-src 'self' blob:; frame-src 'self' blob:; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";
    app.UseDefaultFiles();
    app.UseStaticFiles(new StaticFileOptions
    {
        OnPrepareResponse = ctx =>
        {
            if (ctx.File.Name.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
            {
                ctx.Context.Response.Headers.ContentSecurityPolicy = spaCsp;
                ctx.Context.Response.Headers.CacheControl = "no-cache";
            }
        }
    });
    app.MapFallback(async ctx =>
    {
        if (ctx.Request.Path.StartsWithSegments("/api") ||
            ctx.Request.Path.StartsWithSegments("/health") ||
            ctx.Request.Path.StartsWithSegments("/storage") ||
            ctx.Request.Path.StartsWithSegments("/openapi") ||
            ctx.Request.Path.StartsWithSegments("/mailpit"))
        {
            ctx.Response.StatusCode = 404;
            return;
        }
        ctx.Response.ContentType = "text/html; charset=utf-8";
        ctx.Response.Headers.ContentSecurityPolicy = spaCsp;
        ctx.Response.Headers.CacheControl = "no-cache";
        await ctx.Response.SendFileAsync(spaIndexPath, ctx.RequestAborted);
    });
}

if (args.Contains("--migrate"))
{
    using var scope = app.Services.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<VaultDbContext>();
    if (db.Database.IsSqlite()) await db.Database.EnsureCreatedAsync();
    else await db.Database.MigrateAsync();
    var defaultQuota = app.Configuration.GetValue<long>("Policy:DefaultQuotaBytes", 10L * 1024 * 1024 * 1024);
    Guard.Against(defaultQuota <= 0, "Policy:DefaultQuotaBytes must be positive.");
    await db.TransactionAsync(async () =>
    {
        var policy = await db.Set<PolicyEntity>().FirstOrDefaultAsync();
        if (policy is null) { policy = new PolicyEntity { QuotaBytes = defaultQuota }; db.Set<PolicyEntity>().Add(policy); }
        else if (policy.QuotaBytes == defaultQuota) return;
        else policy.QuotaBytes = defaultQuota;
        await scope.ServiceProvider.GetRequiredService<IAuditWriter>().AppendAsync(null, "policy.quota", "policy", policy.Id);
    });
    var runtimePassword = app.Configuration["Migration:RuntimePassword"];
    if (!string.IsNullOrWhiteSpace(runtimePassword) && db.Database.IsSqlServer())
    {
        Guard.Against(runtimePassword.Length is < 16 or > 120 || runtimePassword.Any(char.IsControl),
            "Migration:RuntimePassword must be between 16 and 120 printable characters.");
        await db.Database.ExecuteSqlRawAsync("""
            DECLARE @statement nvarchar(max);
            IF NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name = 'vaultshare_app')
            BEGIN
              SET @statement = N'CREATE LOGIN [vaultshare_app] WITH PASSWORD = N''' + REPLACE(@runtimePassword, N'''', N'''''') + N''', CHECK_POLICY = ON';
              EXEC sys.sp_executesql @statement;
            END;
            IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = 'vaultshare_app') CREATE USER [vaultshare_app] FOR LOGIN [vaultshare_app];
            GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::dbo TO [vaultshare_app];
            DENY UPDATE, DELETE ON dbo.AuditEntryEntity TO [vaultshare_app];
            DENY UPDATE, DELETE ON dbo.AuditAnchorEntity TO [vaultshare_app];
            """, new Microsoft.Data.SqlClient.SqlParameter("@runtimePassword", System.Data.SqlDbType.NVarChar, 256) { Value = runtimePassword });
    }
    return;
}
await HostBootstrap.InitializeDatabaseIfEnabledAsync(app);
await app.RunAsync();

public partial class Program;
public sealed class UtcDateConverter : JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.GetDateTimeOffset();
    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) => writer.WriteStringValue(Wire.Date(value));
}
