using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using VaultShare.Application;
using VaultShare.Domain;

namespace VaultShare.Infrastructure;

public sealed class ProviderModelCacheKeyFactory : IModelCacheKeyFactory
{
    public object Create(DbContext context, bool designTime) => (context.GetType(), context.Database.ProviderName, designTime);
}

public sealed class SqlitePragmaInterceptor : DbConnectionInterceptor
{
    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData) => ApplyPragmas(connection);
    public override async Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA foreign_keys=ON; PRAGMA busy_timeout=10000;";
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }
    private static void ApplyPragmas(DbConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA foreign_keys=ON; PRAGMA busy_timeout=10000;";
        cmd.ExecuteNonQuery();
    }
}

public sealed class VaultDbContext(DbContextOptions<VaultDbContext> options) : DbContext(options), IVaultDb
{
    private static readonly SemaphoreSlim SqliteWriteGate = new(1, 1);

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) =>
        optionsBuilder.ReplaceService<IModelCacheKeyFactory, ProviderModelCacheKeyFactory>();

    public Task ReloadAsync(Entity entity, CancellationToken cancellationToken = default) => Entry(entity).ReloadAsync(cancellationToken);
    protected override void OnModelCreating(ModelBuilder model)
    {
        var isSqlite = Database.IsSqlite();
        var sqliteDateConverter = new DateTimeOffsetToBinaryConverter();
        foreach (var type in typeof(Entity).Assembly.GetTypes().Where(t => !t.IsAbstract && typeof(Entity).IsAssignableFrom(t)))
        {
            var entity = model.Entity(type);
            entity.HasKey(nameof(Entity.Id));
            if (isSqlite)
            {
                entity.Ignore(nameof(Entity.RowVersion));
                foreach (var dtProp in type.GetProperties().Where(p => p.PropertyType == typeof(DateTimeOffset) || p.PropertyType == typeof(DateTimeOffset?)))
                    entity.Property(dtProp.Name).HasConversion(sqliteDateConverter);
            }
            else
            {
                entity.Property(nameof(Entity.RowVersion)).IsRowVersion();
            }
            foreach (var property in type.GetProperties().Where(p => p.PropertyType == typeof(string)))
            {
                var length = property.Name switch
                {
                    "Email" => 320, "DisplayName" => 80, "Name" => 200,
                    "TokenHash" or "Hash" or "PrevHash" or "HeadHash" => property.Name == "Hash" && type == typeof(RecoveryCodeEntity) ? 512 : 128,
                    "CredentialId" => 1024, "ObjectKey" or "StoragePfx" => 512,
                    "Key" => 256, "Type" or "Kind" or "Role" or "Status" or "State" or "SystemRole" or "Category" => 64,
                    "Action" => 80, "Date" => 10, _ => 0
                };
                if (length > 0) entity.Property(property.Name).HasMaxLength(length);
            }
        }
        model.Entity<UserEntity>().HasIndex(x => x.Email).IsUnique();
        model.Entity<MemberEntity>().HasIndex(x => new { x.VaultId, x.UserId }).IsUnique();
        model.Entity<FileEntity>().HasIndex(x => new { x.VaultId, x.State, x.DeletedAt });
        model.Entity<VersionEntity>().HasIndex(x => new { x.FileId, x.VersionNo }).IsUnique();
        model.Entity<ChunkEntity>().HasIndex(x => new { x.VersionId, x.Index }).IsUnique();
        model.Entity<WrappedKeyEntity>().HasIndex(x => new { x.UserId, x.VersionId }).IsUnique();
        model.Entity<ShareEntity>().HasIndex(x => new { x.FileId, x.UserId }).IsUnique();
        model.Entity<FavoriteEntity>().HasIndex(x => new { x.FileId, x.UserId }).IsUnique();
        model.Entity<FileAccessEntity>().HasIndex(x => new { x.UserId, x.At });
        model.Entity<LinkEntity>().HasIndex(x => x.TokenHash).IsUnique();
        model.Entity<InvitationEntity>().HasIndex(x => x.TokenHash).IsUnique();
        model.Entity<PendingGrantEntity>().HasIndex(x => new { x.VaultId, x.UserId }).IsUnique();
        model.Entity<NotificationPrefEntity>().HasIndex(x => new { x.UserId, x.Key }).IsUnique();
        model.Entity<KeyHistoryEntity>().HasIndex(x => new { x.UserId, x.KeyVersion }).IsUnique();
        model.Entity<RefreshTokenEntity>().HasIndex(x => x.TokenHash).IsUnique();
        model.Entity<FactorEntity>().HasIndex(x => x.CredentialId).IsUnique().HasFilter("[CredentialId] IS NOT NULL");
        model.Entity<ChallengeEntity>().HasIndex(x => new { x.Kind, x.TokenHash });
        model.Entity<ChallengeEntity>().HasIndex(x => x.ExpiresAt);
        model.Entity<RateLimitEntity>().HasIndex(x => x.Key).IsUnique();
        model.Entity<AuditEntryEntity>().HasIndex(x => x.Seq).IsUnique();
        model.Entity<AuditEntryEntity>().HasIndex(x => new { x.Timestamp, x.ActorId });
        model.Entity<AuditEntryEntity>().HasIndex(x => new { x.VaultId, x.Seq });
        model.Entity<AuditAnchorEntity>().HasIndex(x => x.Date).IsUnique();
        model.Entity<WorkItemEntity>().HasIndex(x => new { x.State, x.AvailableAt, x.LeaseUntil });
        model.Entity<UploadSessionEntity>().HasIndex(x => new { x.State, x.ExpiresAt });
        model.Entity<SessionEntity>().HasIndex(x => new { x.UserId, x.RevokedAt });
        model.Entity<NotificationEntity>().HasIndex(x => new { x.UserId, x.Read, x.CreatedAt });

        Foreign<VaultEntity, UserEntity>(model, "OwnerId");
        Foreign<MemberEntity, VaultEntity>(model, "VaultId"); Foreign<MemberEntity, UserEntity>(model, "UserId");
        Foreign<FileEntity, VaultEntity>(model, "VaultId"); Foreign<VersionEntity, FileEntity>(model, "FileId");
        Foreign<ChunkEntity, VersionEntity>(model, "VersionId"); Foreign<WrappedKeyEntity, VersionEntity>(model, "VersionId");
        Foreign<WrappedKeyEntity, UserEntity>(model, "UserId"); Foreign<ShareEntity, FileEntity>(model, "FileId");
        Foreign<ShareEntity, UserEntity>(model, "UserId"); Foreign<LinkEntity, VersionEntity>(model, "VersionId");
        Foreign<FavoriteEntity, FileEntity>(model, "FileId"); Foreign<FileAccessEntity, FileEntity>(model, "FileId");
        Foreign<InvitationEntity, VaultEntity>(model, "VaultId"); Foreign<PendingGrantEntity, VaultEntity>(model, "VaultId");
        Foreign<SessionEntity, UserEntity>(model, "UserId"); Foreign<RefreshTokenEntity, SessionEntity>(model, "SessionId");
        Foreign<FactorEntity, UserEntity>(model, "UserId"); Foreign<RecoveryCodeEntity, UserEntity>(model, "UserId");
        Foreign<KeyHistoryEntity, UserEntity>(model, "UserId"); Foreign<NotificationEntity, UserEntity>(model, "UserId");
    }

    private static void Foreign<T, P>(ModelBuilder model, string property) where T : class where P : class =>
        model.Entity<T>().HasOne<P>().WithMany().HasForeignKey(property).OnDelete(DeleteBehavior.Restrict);

    public async Task<T> TransactionAsync<T>(Func<Task<T>> operation, CancellationToken cancellationToken = default)
    {
        if (Database.CurrentTransaction != null) return await operation();
        var useGate = Database.IsSqlite();
        if (useGate) await SqliteWriteGate.WaitAsync(cancellationToken);
        try
        {
            await using var transaction = await Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            // A database-owned lock makes security-changing writes consistent across API replicas.
            await LockAsync("vaultshare:write", cancellationToken);
            try
            {
                var result = await operation();
                await SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return result;
            }
            catch { await transaction.RollbackAsync(cancellationToken); ChangeTracker.Clear(); throw; }
        }
        finally
        {
            if (useGate) SqliteWriteGate.Release();
        }
    }

    public async Task TransactionAsync(Func<Task> operation, CancellationToken cancellationToken = default) =>
        await TransactionAsync(async () => { await operation(); return true; }, cancellationToken);

    public async Task LockAsync(string resource, CancellationToken cancellationToken = default)
    {
        if (Database.CurrentTransaction == null) throw new InvalidOperationException("A transaction is required for a database lease.");
        if (Database.IsSqlServer())
            await Database.ExecuteSqlInterpolatedAsync($"DECLARE @result int; EXEC @result = sys.sp_getapplock @Resource={resource}, @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000; IF @result < 0 THROW 51000, 'Database lease unavailable', 1;", cancellationToken);
    }
}
