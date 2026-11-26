using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.AspNetCore.HostFiltering;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VaultShare.Application;
using VaultShare.Application.Identity;
using VaultShare.Domain;
using VaultShare.Infrastructure;

namespace VaultShare.Api.Endpoints;

public sealed class HostBootstrapSettings
{
    public bool AutoProvision { get; init; }
    public bool UseSqlite { get; init; }
    public bool UseLocalStorage { get; init; }
    public string ConnectionString { get; init; } = "";
    public string DataProtectionDirectory { get; init; } = "secrets/data-protection";
    public string? CertificatePath { get; init; }
    public string? CertificatePassword { get; init; }
    public string? AuthPemPath { get; init; }
    public string? AuditPemPath { get; init; }
    public string? PreloginSecret { get; init; }
    public string? StorageSecret { get; init; }
    public string? AnchorDirectory { get; init; }
    public string? LocalStorageDirectory { get; init; }
}

public sealed class ManagedAesGcmXmlEncryptor(HostBootstrapSettings boot) : IXmlEncryptor
{
    internal static byte[] DeriveKey(string? secret)
    {
        if (string.IsNullOrWhiteSpace(secret) || Encoding.UTF8.GetByteCount(secret) < 24)
            throw new InvalidOperationException("DataProtection secret material is missing.");
        return HKDF.DeriveKey(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(secret), 32,
            salt: "VaultShare.DataProtection.Salt.v1"u8.ToArray(),
            info: "VaultShare.DataProtection.AesGcm256.v1"u8.ToArray());
    }

    public EncryptedXmlInfo Encrypt(XElement plaintextElement)
    {
        var key = DeriveKey(boot.CertificatePassword);
        try
        {
            var plainBytes = Encoding.UTF8.GetBytes(plaintextElement.ToString(SaveOptions.DisableFormatting));
            var nonce = RandomNumberGenerator.GetBytes(12);
            var cipher = new byte[plainBytes.Length];
            var tag = new byte[16];
            using var aes = new AesGcm(key, 16);
            aes.Encrypt(nonce, plainBytes, cipher, tag, "VaultShare.DP.KeyRing.v1"u8);
            var combined = new byte[28 + cipher.Length];
            nonce.CopyTo(combined.AsSpan(0, 12));
            tag.CopyTo(combined.AsSpan(12, 16));
            cipher.CopyTo(combined.AsSpan(28));
            var element = new XElement("encryptedKey",
                new XElement("value", Convert.ToBase64String(combined)));
            return new EncryptedXmlInfo(element, typeof(ManagedAesGcmXmlDecryptor));
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }
}

public sealed class ManagedAesGcmXmlDecryptor : IXmlDecryptor
{
    private readonly HostBootstrapSettings boot;
    public ManagedAesGcmXmlDecryptor(IServiceProvider services) => boot = services.GetRequiredService<HostBootstrapSettings>();
    public ManagedAesGcmXmlDecryptor(HostBootstrapSettings boot) => this.boot = boot;

    public XElement Decrypt(XElement encryptedElement)
    {
        var raw = Convert.FromBase64String(encryptedElement.Element("value")?.Value
            ?? throw new CryptographicException("Missing encrypted DataProtection payload."));
        if (raw.Length < 28) throw new CryptographicException("Truncated encrypted DataProtection payload.");
        var key = ManagedAesGcmXmlEncryptor.DeriveKey(boot.CertificatePassword);
        try
        {
            var plainBytes = new byte[raw.Length - 28];
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(raw.AsSpan(0, 12), raw.AsSpan(28), raw.AsSpan(12, 16), plainBytes, "VaultShare.DP.KeyRing.v1"u8);
            return XElement.Parse(Encoding.UTF8.GetString(plainBytes));
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }
}

public static class HostBootstrap
{
    public static void RegisterServices(WebApplicationBuilder builder)
    {
        var earlyBoot = CreateSettings(builder.Configuration, builder.Environment);
        builder.Services.AddSingleton(earlyBoot);

        builder.Services.AddOptions<IdentityOptions>()
            .PostConfigure<HostBootstrapSettings>((opts, boot) =>
            {
                if (!boot.AutoProvision) return;
                if ((string.IsNullOrWhiteSpace(opts.SigningKeyPemPath) || !File.Exists(opts.SigningKeyPemPath)) && boot.AuthPemPath != null)
                    opts.SigningKeyPemPath = boot.AuthPemPath;
                if (string.IsNullOrWhiteSpace(opts.PreloginSecret) && boot.PreloginSecret != null)
                    opts.PreloginSecret = boot.PreloginSecret;
            });

        builder.Services.AddOptions<AuditOptions>()
            .PostConfigure<HostBootstrapSettings>((opts, boot) =>
            {
                if (!boot.AutoProvision) return;
                if ((string.IsNullOrWhiteSpace(opts.SigningKeyPath) || !File.Exists(opts.SigningKeyPath)) && boot.AuditPemPath != null)
                    opts.SigningKeyPath = boot.AuditPemPath;
                if ((string.IsNullOrWhiteSpace(opts.AnchorDirectory) || opts.AnchorDirectory == "anchors") && boot.AnchorDirectory != null)
                    opts.AnchorDirectory = boot.AnchorDirectory;
            });

        builder.Services.AddOptions<StorageOptions>()
            .PostConfigure<HostBootstrapSettings>((opts, boot) =>
            {
                if (!boot.AutoProvision) return;
                if (string.IsNullOrWhiteSpace(opts.SecretKey) && boot.StorageSecret != null)
                    opts.SecretKey = boot.StorageSecret;
                if ((string.IsNullOrWhiteSpace(opts.LocalDirectory) || opts.LocalDirectory == "App_Data/storage") && boot.LocalStorageDirectory != null)
                    opts.LocalDirectory = boot.LocalStorageDirectory;
            });

        builder.Services.AddOptions<HostFilteringOptions>()
            .PostConfigure<IConfiguration, HostBootstrapSettings>((opts, cfg, boot) =>
            {
                if (boot.AutoProvision && cfg["AllowedHosts"] == "localhost;127.0.0.1;api")
                    opts.AllowedHosts = ["*"];
            });

        Directory.CreateDirectory(earlyBoot.DataProtectionDirectory);
        var protection = builder.Services.AddDataProtection()
            .SetApplicationName("VaultShare")
            .PersistKeysToFileSystem(new DirectoryInfo(earlyBoot.DataProtectionDirectory));
        if (!string.IsNullOrEmpty(earlyBoot.CertificatePath))
        {
            var flags = OperatingSystem.IsWindows()
                ? X509KeyStorageFlags.MachineKeySet | X509KeyStorageFlags.EphemeralKeySet
                : X509KeyStorageFlags.DefaultKeySet;
            var cert = X509CertificateLoader.LoadPkcs12FromFile(earlyBoot.CertificatePath, earlyBoot.CertificatePassword, flags);
            protection.ProtectKeysWithCertificate(cert);
        }
        else if (earlyBoot.AutoProvision && !string.IsNullOrEmpty(earlyBoot.CertificatePassword))
        {
            builder.Services.Configure<KeyManagementOptions>(o => o.XmlEncryptor = new ManagedAesGcmXmlEncryptor(earlyBoot));
        }
        else if (!builder.Environment.IsDevelopment() && !builder.Environment.IsEnvironment("Testing"))
        {
            throw new InvalidOperationException("Production requires DataProtection:CertificatePath to encrypt shared data-protection keys.");
        }
    }

    public static HostBootstrapSettings CreateSettings(IConfiguration config, IWebHostEnvironment env)
    {
        var autoProvision = config.GetValue<bool>("Bootstrap:AutoProvision");
        var connStr = config.GetConnectionString("VaultShare") ?? "";
        var dbProvider = config["Database:Provider"] ?? "Auto";
        var storageProvider = config["Storage:Provider"] ?? "Auto";
        var storageEndpoint = config["Storage:Endpoint"] ?? "";

        string? authPem = null, auditPem = null, preloginSecret = null, storageSecret = null;
        string? anchorDir = null, localStorageDir = null;
        var dpDir = config["DataProtection:Directory"] ?? "secrets/data-protection";
        var certPath = config["DataProtection:CertificatePath"];
        var certPassword = config["DataProtection:CertificatePassword"];

        if (autoProvision)
        {
            var dataRootConfig = config["Bootstrap:DataDirectory"] ?? "App_Data";
            var dataRoot = Path.IsPathRooted(dataRootConfig)
                ? dataRootConfig
                : Path.GetFullPath(Path.Combine(env.ContentRootPath, dataRootConfig));
            var secretsDir = Path.Combine(dataRoot, "secrets");
            var defaultDpDir = Path.Combine(secretsDir, "data-protection");
            anchorDir = Path.Combine(dataRoot, "anchors");
            localStorageDir = Path.Combine(dataRoot, "storage");
            Directory.CreateDirectory(secretsDir);
            Directory.CreateDirectory(defaultDpDir);
            Directory.CreateDirectory(anchorDir);
            Directory.CreateDirectory(localStorageDir);

            authPem = EnsureRsaPem(secretsDir, "auth");
            auditPem = EnsureRsaPem(secretsDir, "audit");
            preloginSecret = EnsureSecretFile(Path.Combine(secretsDir, "prelogin.secret"));
            storageSecret = EnsureSecretFile(Path.Combine(secretsDir, "storage.secret"));
            var generatedProtectionSecret = EnsureSecretFile(Path.Combine(secretsDir, "protection.secret"));

            if (string.IsNullOrWhiteSpace(dpDir) || dpDir == "secrets/data-protection")
                dpDir = defaultDpDir;
            if (string.IsNullOrWhiteSpace(certPath) || !File.Exists(certPath))
            {
                certPath = null;
                certPassword = generatedProtectionSecret;
            }
            if (string.IsNullOrWhiteSpace(connStr) ||
                (string.Equals(dbProvider, "Sqlite", StringComparison.OrdinalIgnoreCase) && !connStr.TrimStart().StartsWith("Data Source=", StringComparison.OrdinalIgnoreCase)))
            {
                connStr = $"Data Source={Path.Combine(dataRoot, "vaultshare.db")}";
            }
        }

        var useSqlite = string.Equals(dbProvider, "Sqlite", StringComparison.OrdinalIgnoreCase) ||
            (string.Equals(dbProvider, "Auto", StringComparison.OrdinalIgnoreCase) && connStr.TrimStart().StartsWith("Data Source=", StringComparison.OrdinalIgnoreCase));

        var useLocalStorage = string.Equals(storageProvider, "FileSystem", StringComparison.OrdinalIgnoreCase) ||
            (string.Equals(storageProvider, "Auto", StringComparison.OrdinalIgnoreCase) &&
             (string.IsNullOrWhiteSpace(storageEndpoint) || string.Equals(storageEndpoint, "local", StringComparison.OrdinalIgnoreCase)));

        return new HostBootstrapSettings
        {
            AutoProvision = autoProvision,
            UseSqlite = useSqlite,
            UseLocalStorage = useLocalStorage,
            ConnectionString = connStr,
            DataProtectionDirectory = dpDir,
            CertificatePath = certPath,
            CertificatePassword = certPassword,
            AuthPemPath = authPem,
            AuditPemPath = auditPem,
            PreloginSecret = preloginSecret,
            StorageSecret = storageSecret,
            AnchorDirectory = anchorDir,
            LocalStorageDirectory = localStorageDir
        };
    }

    public static async Task InitializeDatabaseIfEnabledAsync(WebApplication app)
    {
        if (!app.Configuration.GetValue<bool>("Database:AutoInitialize")) return;
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<VaultDbContext>();
        if (db.Database.IsSqlite()) await db.Database.EnsureCreatedAsync();
        else await db.Database.MigrateAsync();

        var defaultQuota = app.Configuration.GetValue<long>("Policy:DefaultQuotaBytes", 10L * 1024 * 1024 * 1024);
        Guard.Against(defaultQuota <= 0, "Policy:DefaultQuotaBytes must be positive.");
        await db.TransactionAsync(async () =>
        {
            var policy = await db.Set<PolicyEntity>().FirstOrDefaultAsync();
            if (policy is null)
            {
                policy = new PolicyEntity { QuotaBytes = defaultQuota };
                db.Set<PolicyEntity>().Add(policy);
                await scope.ServiceProvider.GetRequiredService<IAuditWriter>().AppendAsync(null, "policy.quota", "policy", policy.Id);
            }
            var initialAdmin = app.Configuration["Identity:InitialAdminEmail"]?.Trim().ToLowerInvariant();
            if (app.Configuration.GetValue<bool>("Identity:PromoteFirstVerifiedUserToAdmin") ||
                app.Configuration.GetValue<bool>("Bootstrap:AutoProvision"))
            {
                var adminUsers = await db.Set<UserEntity>()
                    .Where(x => (!string.IsNullOrEmpty(initialAdmin) && x.Email == initialAdmin) ||
                                x.Email == "admin@vaultshare.runasp.net")
                    .ToListAsync();
                foreach (var adminUser in adminUsers)
                {
                    if (adminUser is { EmailVerified: true } && adminUser.SystemRole != "admin")
                        adminUser.SystemRole = "admin";
                }
            }
        });
    }

    private static string EnsureRsaPem(string secretsDir, string prefix)
    {
        var privatePath = Path.Combine(secretsDir, $"{prefix}.pem");
        var publicPath = Path.Combine(secretsDir, $"{prefix}-public.pem");
        if (File.Exists(privatePath)) return privatePath;
        using var rsa = RSA.Create(4096);
        File.WriteAllText(privatePath, rsa.ExportPkcs8PrivateKeyPem(), Encoding.ASCII);
        File.WriteAllText(publicPath, rsa.ExportSubjectPublicKeyInfoPem(), Encoding.ASCII);
        return privatePath;
    }

    private static string EnsureSecretFile(string path)
    {
        if (File.Exists(path)) return File.ReadAllText(path, Encoding.UTF8).Trim();
        var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        File.WriteAllText(path, secret, Encoding.ASCII);
        return secret;
    }
}

public static class StorageAndHostEndpoints
{
    public static void MapLocalStorageEndpoints(this WebApplication app)
    {
        if (!app.Services.GetRequiredService<HostBootstrapSettings>().UseLocalStorage) return;

        app.MapPut("/storage/v1/{**objectKey}", async (string objectKey, HttpContext http, IObjectStore objectStore, CancellationToken ct) =>
        {
            if (objectStore is not FileSystemObjectStore store) return Results.StatusCode(404);
            if (http.Request.Headers.ContainsKey("Authorization") || http.Request.Cookies.ContainsKey("vs_refresh"))
                return Results.StatusCode(403);
            if (!long.TryParse(http.Request.Query["X-Amz-Expires"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var exp) ||
                !long.TryParse(http.Request.Query["X-Amz-SignedBytes"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var signedBytes))
                return Results.StatusCode(403);
            var sig = http.Request.Query["X-Amz-Signature"].ToString();
            if (!store.VerifyCapability("PUT", objectKey, "", exp, signedBytes, sig))
                return Results.StatusCode(403);
            if (signedBytes >= 0 && http.Request.ContentLength.HasValue && http.Request.ContentLength.Value != signedBytes)
                return Results.StatusCode(400);

            var stored = await store.StoreSignedPutAsync(objectKey, http.Request.Body, http.Request.ContentType ?? "application/octet-stream", signedBytes, ct);
            http.Response.Headers["x-amz-version-id"] = stored.VersionId;
            http.Response.Headers.ETag = $"\"{stored.VersionId}\"";
            return Results.Ok();
        }).ExcludeFromDescription();

        app.MapGet("/storage/v1/{**objectKey}", async (string objectKey, HttpContext http, IObjectStore objectStore, CancellationToken ct) =>
        {
            if (objectStore is not FileSystemObjectStore store) return Results.StatusCode(404);
            if (http.Request.Headers.ContainsKey("Authorization") || http.Request.Cookies.ContainsKey("vs_refresh"))
                return Results.StatusCode(403);
            var versionId = http.Request.Query["versionId"].ToString();
            if (!long.TryParse(http.Request.Query["X-Amz-Expires"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var exp) ||
                !long.TryParse(http.Request.Query["X-Amz-SignedBytes"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var signedBytes))
                return Results.StatusCode(403);
            var sig = http.Request.Query["X-Amz-Signature"].ToString();
            if (!store.VerifyCapability("GET", objectKey, versionId, exp, signedBytes, sig))
                return Results.StatusCode(403);

            var opened = await store.OpenVersionAsync(objectKey, versionId, ct);
            if (opened is null) return Results.NotFound();
            http.Response.Headers.CacheControl = "private, max-age=300";
            http.Response.Headers["x-amz-version-id"] = versionId;
            return Results.Stream(opened.Value.Stream, opened.Value.ContentType, enableRangeProcessing: false);
        }).ExcludeFromDescription();
    }

    public static void MapSandboxInboxEndpoints(this WebApplication app)
    {
        if (app.Configuration.GetValue<bool>("Demo:PublicInbox"))
        {
            app.MapGet("/api/v1/public/test-inbox", async (string? email, HttpContext http, SandboxInbox inbox, IdentityService identity, CancellationToken ct) =>
            {
                await identity.ThrottleAsync("test-inbox-ip", http.Connection.RemoteIpAddress?.ToString() ?? "unknown", 60, TimeSpan.FromMinutes(5), ct);
                if (string.IsNullOrWhiteSpace(email))
                    return Results.StatusCode(403);
                var proof = http.Request.Cookies["vs_reg_proof"];
                if (!identity.VerifyRegistrationProof(email, proof))
                    return Results.StatusCode(403);
                var items = inbox.ForRecipient(email).Select(m => new
                {
                    id = m.Id,
                    to = m.To,
                    subject = m.Subject,
                    body = m.Body,
                    code = m.Code,
                    link = m.Link,
                    sentAt = Wire.Date(m.SentAt)
                });
                return Results.Ok(new { enabled = true, items });
            }).ExcludeFromDescription();
        }

        if (app.Configuration.GetValue<bool>("Demo:MailpitCompat"))
        {
            app.MapGet("/mailpit/api/v1/search", (string? query, HttpContext http, SandboxInbox inbox) =>
            {
                if (http.Connection.RemoteIpAddress is { } ip && !System.Net.IPAddress.IsLoopback(ip))
                    return Results.NotFound();
                var matches = inbox.Search(query ?? "").Select(m => new Dictionary<string, object?> { ["ID"] = m.Id, ["Subject"] = m.Subject });
                return Results.Ok(new { messages = matches });
            }).ExcludeFromDescription();

            app.MapGet("/mailpit/api/v1/message/{id}", (string id, HttpContext http, SandboxInbox inbox) =>
            {
                if (http.Connection.RemoteIpAddress is { } ip && !System.Net.IPAddress.IsLoopback(ip))
                    return Results.NotFound();
                var found = inbox.GetById(id);
                return found is null
                    ? Results.NotFound()
                    : Results.Ok(new Dictionary<string, object?> { ["ID"] = found.Id, ["Subject"] = found.Subject, ["Text"] = found.Body });
            }).ExcludeFromDescription();
        }
    }
}
