using Microsoft.EntityFrameworkCore;
using VaultShare.Domain;
using Microsoft.AspNetCore.Http;

namespace VaultShare.Application;

public record AuthSession(UserEntity User, SessionEntity Session)
{
    public Guid UserId => User.Id;
    public Guid SessionId => Session.Id;
}
public interface IRequestSecurity
{
    Task<AuthSession> RequireAsync(HttpContext context, bool allowOnboarding = false, CancellationToken ct = default);
    Task StepUpAsync(HttpContext context, AuthSession auth, string action, CancellationToken ct = default);
}

public interface IVaultDb
{
    DbSet<T> Set<T>() where T : class;
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
    Task<T> TransactionAsync<T>(Func<Task<T>> operation, CancellationToken cancellationToken = default);
    Task TransactionAsync(Func<Task> operation, CancellationToken cancellationToken = default);
    Task LockAsync(string resource, CancellationToken cancellationToken = default);
    Task ReloadAsync(Entity entity, CancellationToken cancellationToken = default);
}

public sealed class ApiException(int status, string code, string detail, string? action = null, Dictionary<string, string[]>? errors = null) : Exception(detail)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public string? Action { get; } = action;
    public Dictionary<string, string[]>? Errors { get; } = errors;
}
public static class Guard
{
    public static void Against(bool condition, string detail, string code = "VALIDATION_FAILED", int status = 400)
    { if (condition) throw new ApiException(status, code, detail); }
    public static byte[] Base64(string? value, int? length = null, string field = "value")
    {
        try { var bytes = Convert.FromBase64String(value ?? ""); if (bytes.Length == 0 || (length.HasValue && bytes.Length != length)) throw new FormatException(); return bytes; }
        catch (FormatException) { throw new ApiException(400, "VALIDATION_FAILED", $"Invalid {field}."); }
    }
}
public interface IAuditWriter
{
    Task AppendAsync(Guid? actorId, string action, string resourceType, Guid resourceId, Guid? vaultId = null, CancellationToken ct = default);
}
public interface INotifications
{
    Task SendAsync(Guid userId, string key, string category, string title, string body, Guid? fileId = null, string? link = null, bool email = false, CancellationToken ct = default);
    void QueueMail(string to, string subject, string body);
    void QueueVerificationMail(string to, string subject, string body) => QueueMail(to, subject, body);
}
public record StoredObject(string Key, string VersionId, long SizeBytes);
public record ObjectInspection(string Key, string VersionId, long SizeBytes, byte[] Digest, byte[] Tag);
public interface IObjectStore
{
    Task<string> PutUrlAsync(string key, DateTimeOffset expiresAt, CancellationToken ct = default);
    Task<string> PutSizedUrlAsync(string key, DateTimeOffset expiresAt, long expectedBytes, CancellationToken ct = default) => PutUrlAsync(key, expiresAt, ct);
    Task<string> GetUrlAsync(string key, string versionId, DateTimeOffset expiresAt, CancellationToken ct = default);
    Task<ObjectInspection> InspectAsync(string key, CancellationToken ct = default);
    Task DeleteAsync(string key, string versionId, CancellationToken ct = default);
    Task DeletePrefixAsync(string prefix, CancellationToken ct = default);
    Task PrunePrefixAsync(string prefix, IReadOnlyList<StoredObject> keep, CancellationToken ct = default) => throw new NotSupportedException("This storage adapter does not support version reconciliation.");
    Task<StoredObject> PutAsync(string key, Stream content, string contentType, CancellationToken ct = default);
    Task<bool> HealthyAsync(CancellationToken ct = default);
}
public static class Wire
{
    public static string Date(DateTimeOffset date) => date.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture);
    public static string Id(Guid id) => id.ToString("D");
}
