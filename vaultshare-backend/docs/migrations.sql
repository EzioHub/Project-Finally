IF OBJECT_ID(N'[__EFMigrationsHistory]') IS NULL
BEGIN
    CREATE TABLE [__EFMigrationsHistory] (
        [MigrationId] nvarchar(150) NOT NULL,
        [ProductVersion] nvarchar(32) NOT NULL,
        CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
    );
END;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE TABLE [AuditAnchorEntity] (
        [Id] uniqueidentifier NOT NULL,
        [Date] nvarchar(10) NOT NULL,
        [HeadSeq] bigint NOT NULL,
        [HeadHash] nvarchar(128) NOT NULL,
        [Signature] nvarchar(max) NOT NULL,
        [PublicKey] nvarchar(max) NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_AuditAnchorEntity] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE TABLE [AuditEntryEntity] (
        [Id] uniqueidentifier NOT NULL,
        [Seq] bigint NOT NULL,
        [Timestamp] datetimeoffset NOT NULL,
        [ActorId] uniqueidentifier NULL,
        [Action] nvarchar(80) NOT NULL,
        [ResourceType] nvarchar(max) NOT NULL,
        [ResourceId] uniqueidentifier NOT NULL,
        [VaultId] uniqueidentifier NULL,
        [PrevHash] nvarchar(128) NOT NULL,
        [Hash] nvarchar(128) NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_AuditEntryEntity] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE TABLE [AvatarEntity] (
        [Id] uniqueidentifier NOT NULL,
        [UserId] uniqueidentifier NOT NULL,
        [ObjectKey] nvarchar(512) NOT NULL,
        [ObjectVersionId] nvarchar(max) NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_AvatarEntity] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE TABLE [ChallengeEntity] (
        [Id] uniqueidentifier NOT NULL,
        [UserId] uniqueidentifier NULL,
        [SessionId] uniqueidentifier NULL,
        [Kind] nvarchar(64) NOT NULL,
        [TokenHash] nvarchar(128) NOT NULL,
        [Payload] nvarchar(max) NOT NULL,
        [Action] nvarchar(80) NULL,
        [Email] nvarchar(320) NULL,
        [Attempts] int NOT NULL,
        [UsedAt] datetimeoffset NULL,
        [ExpiresAt] datetimeoffset NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_ChallengeEntity] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE TABLE [NotificationPrefEntity] (
        [Id] uniqueidentifier NOT NULL,
        [UserId] uniqueidentifier NOT NULL,
        [Key] nvarchar(256) NOT NULL,
        [Enabled] bit NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_NotificationPrefEntity] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE TABLE [PolicyEntity] (
        [Id] uniqueidentifier NOT NULL,
        [RetentionDays] int NOT NULL,
        [QuotaBytes] bigint NOT NULL,
        [LinkMaxDays] int NOT NULL,
        [MfaRequired] bit NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_PolicyEntity] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE TABLE [RateLimitEntity] (
        [Id] uniqueidentifier NOT NULL,
        [Key] nvarchar(256) NOT NULL,
        [Count] int NOT NULL,
        [WindowStart] datetimeoffset NOT NULL,
        [BlockedUntil] datetimeoffset NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_RateLimitEntity] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE TABLE [UploadSessionEntity] (
        [Id] uniqueidentifier NOT NULL,
        [VersionId] uniqueidentifier NOT NULL,
        [FileId] uniqueidentifier NOT NULL,
        [CreatedBy] uniqueidentifier NOT NULL,
        [ChargedOwnerId] uniqueidentifier NOT NULL,
        [Kind] nvarchar(64) NOT NULL,
        [State] nvarchar(64) NOT NULL,
        [StoragePfx] nvarchar(512) NOT NULL,
        [ReservedBytes] bigint NOT NULL,
        [ExpectedGeneration] int NOT NULL,
        [RecipientSnapshot] nvarchar(max) NOT NULL,
        [CommitHash] nvarchar(max) NULL,
        [ExpiresAt] datetimeoffset NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_UploadSessionEntity] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE TABLE [UserEntity] (
        [Id] uniqueidentifier NOT NULL,
        [Email] nvarchar(320) NOT NULL,
        [DisplayName] nvarchar(80) NOT NULL,
        [AvatarUrl] nvarchar(max) NULL,
        [Locale] nvarchar(max) NOT NULL,
        [Status] nvarchar(64) NOT NULL,
        [EmailVerified] bit NOT NULL,
        [SystemRole] nvarchar(64) NOT NULL,
        [LastActiveAt] datetimeoffset NULL,
        [SaltAuth] nvarchar(max) NOT NULL,
        [SaltWrap] nvarchar(max) NOT NULL,
        [VerifierHash] nvarchar(max) NOT NULL,
        [PublicKey] nvarchar(max) NOT NULL,
        [SealedPrivateKey] nvarchar(max) NOT NULL,
        [SealedRecoveryKey] nvarchar(max) NOT NULL,
        [KeyVersion] int NOT NULL,
        [Fingerprint] nvarchar(max) NOT NULL,
        [KeysCreatedAt] datetimeoffset NULL,
        [IdleLockMinutes] int NOT NULL,
        [QuotaBytes] bigint NOT NULL,
        [UsedBytes] bigint NOT NULL,
        [ReservedBytes] bigint NOT NULL,
        [RekeyStagingBytes] bigint NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_UserEntity] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE TABLE [WorkItemEntity] (
        [Id] uniqueidentifier NOT NULL,
        [Kind] nvarchar(64) NOT NULL,
        [Payload] nvarchar(max) NOT NULL,
        [State] nvarchar(64) NOT NULL,
        [Attempts] int NOT NULL,
        [AvailableAt] datetimeoffset NOT NULL,
        [LeaseUntil] datetimeoffset NULL,
        [LeaseOwner] nvarchar(max) NULL,
        [LastError] nvarchar(max) NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_WorkItemEntity] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE TABLE [FactorEntity] (
        [Id] uniqueidentifier NOT NULL,
        [UserId] uniqueidentifier NOT NULL,
        [Type] nvarchar(64) NOT NULL,
        [Label] nvarchar(max) NOT NULL,
        [ProtectedSecret] nvarchar(max) NULL,
        [CredentialId] nvarchar(1024) NULL,
        [PublicKey] nvarchar(max) NULL,
        [SignCount] bigint NOT NULL,
        [Confirmed] bit NOT NULL,
        [LastTotpStep] bigint NULL,
        [LastUsedAt] datetimeoffset NULL,
        [IsBackupEligible] bit NOT NULL,
        [IsBackedUp] bit NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_FactorEntity] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_FactorEntity_UserEntity_UserId] FOREIGN KEY ([UserId]) REFERENCES [UserEntity] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE TABLE [KeyHistoryEntity] (
        [Id] uniqueidentifier NOT NULL,
        [UserId] uniqueidentifier NOT NULL,
        [KeyVersion] int NOT NULL,
        [Fingerprint] nvarchar(max) NOT NULL,
        [Algorithm] nvarchar(max) NOT NULL,
        [RetiredAt] datetimeoffset NULL,
        [State] nvarchar(64) NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_KeyHistoryEntity] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_KeyHistoryEntity_UserEntity_UserId] FOREIGN KEY ([UserId]) REFERENCES [UserEntity] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE TABLE [NotificationEntity] (
        [Id] uniqueidentifier NOT NULL,
        [UserId] uniqueidentifier NOT NULL,
        [Key] nvarchar(256) NOT NULL,
        [Category] nvarchar(64) NOT NULL,
        [Title] nvarchar(max) NOT NULL,
        [Body] nvarchar(max) NOT NULL,
        [Link] nvarchar(max) NULL,
        [FileId] uniqueidentifier NULL,
        [Read] bit NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_NotificationEntity] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_NotificationEntity_UserEntity_UserId] FOREIGN KEY ([UserId]) REFERENCES [UserEntity] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE TABLE [RecoveryCodeEntity] (
        [Id] uniqueidentifier NOT NULL,
        [UserId] uniqueidentifier NOT NULL,
        [Hash] nvarchar(512) NOT NULL,
        [UsedAt] datetimeoffset NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_RecoveryCodeEntity] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_RecoveryCodeEntity_UserEntity_UserId] FOREIGN KEY ([UserId]) REFERENCES [UserEntity] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE TABLE [SessionEntity] (
        [Id] uniqueidentifier NOT NULL,
        [UserId] uniqueidentifier NOT NULL,
        [RevokedAt] datetimeoffset NULL,
        [LastActiveAt] datetimeoffset NOT NULL,
        [ExpiresAt] datetimeoffset NOT NULL,
        [UserAgent] nvarchar(max) NOT NULL,
        [IpMasked] nvarchar(max) NOT NULL,
        [Remember] bit NOT NULL,
        [MfaSatisfied] bit NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_SessionEntity] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_SessionEntity_UserEntity_UserId] FOREIGN KEY ([UserId]) REFERENCES [UserEntity] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE TABLE [VaultEntity] (
        [Id] uniqueidentifier NOT NULL,
        [Name] nvarchar(200) NOT NULL,
        [Description] nvarchar(max) NOT NULL,
        [OwnerId] uniqueidentifier NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_VaultEntity] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_VaultEntity_UserEntity_OwnerId] FOREIGN KEY ([OwnerId]) REFERENCES [UserEntity] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE TABLE [RefreshTokenEntity] (
        [Id] uniqueidentifier NOT NULL,
        [UserId] uniqueidentifier NOT NULL,
        [SessionId] uniqueidentifier NOT NULL,
        [TokenHash] nvarchar(128) NOT NULL,
        [UsedAt] datetimeoffset NULL,
        [ExpiresAt] datetimeoffset NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_RefreshTokenEntity] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_RefreshTokenEntity_SessionEntity_SessionId] FOREIGN KEY ([SessionId]) REFERENCES [SessionEntity] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE TABLE [FileEntity] (
        [Id] uniqueidentifier NOT NULL,
        [VaultId] uniqueidentifier NOT NULL,
        [EncName] nvarchar(max) NOT NULL,
        [NameIv] nvarchar(max) NOT NULL,
        [MimeType] nvarchar(max) NOT NULL,
        [OwnerId] uniqueidentifier NOT NULL,
        [State] nvarchar(64) NOT NULL,
        [DeletedAt] datetimeoffset NULL,
        [DeletedBy] uniqueidentifier NULL,
        [PurgeAt] datetimeoffset NULL,
        [UpdatedAt] datetimeoffset NOT NULL,
        [UpdatedBy] uniqueidentifier NOT NULL,
        [NextVersionNo] int NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_FileEntity] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_FileEntity_VaultEntity_VaultId] FOREIGN KEY ([VaultId]) REFERENCES [VaultEntity] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE TABLE [InvitationEntity] (
        [Id] uniqueidentifier NOT NULL,
        [TokenHash] nvarchar(128) NOT NULL,
        [Email] nvarchar(320) NOT NULL,
        [VaultId] uniqueidentifier NOT NULL,
        [Role] nvarchar(64) NOT NULL,
        [InvitedBy] uniqueidentifier NOT NULL,
        [Status] nvarchar(64) NOT NULL,
        [ExpiresAt] datetimeoffset NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_InvitationEntity] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_InvitationEntity_VaultEntity_VaultId] FOREIGN KEY ([VaultId]) REFERENCES [VaultEntity] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE TABLE [MemberEntity] (
        [Id] uniqueidentifier NOT NULL,
        [VaultId] uniqueidentifier NOT NULL,
        [UserId] uniqueidentifier NOT NULL,
        [Role] nvarchar(64) NOT NULL,
        [Status] nvarchar(64) NOT NULL,
        [JoinedAt] datetimeoffset NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_MemberEntity] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_MemberEntity_UserEntity_UserId] FOREIGN KEY ([UserId]) REFERENCES [UserEntity] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_MemberEntity_VaultEntity_VaultId] FOREIGN KEY ([VaultId]) REFERENCES [VaultEntity] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE TABLE [PendingGrantEntity] (
        [Id] uniqueidentifier NOT NULL,
        [VaultId] uniqueidentifier NOT NULL,
        [UserId] uniqueidentifier NOT NULL,
        [InvitationId] uniqueidentifier NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_PendingGrantEntity] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_PendingGrantEntity_VaultEntity_VaultId] FOREIGN KEY ([VaultId]) REFERENCES [VaultEntity] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE TABLE [FavoriteEntity] (
        [Id] uniqueidentifier NOT NULL,
        [UserId] uniqueidentifier NOT NULL,
        [FileId] uniqueidentifier NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_FavoriteEntity] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_FavoriteEntity_FileEntity_FileId] FOREIGN KEY ([FileId]) REFERENCES [FileEntity] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE TABLE [FileAccessEntity] (
        [Id] uniqueidentifier NOT NULL,
        [UserId] uniqueidentifier NOT NULL,
        [FileId] uniqueidentifier NOT NULL,
        [Action] nvarchar(80) NOT NULL,
        [At] datetimeoffset NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_FileAccessEntity] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_FileAccessEntity_FileEntity_FileId] FOREIGN KEY ([FileId]) REFERENCES [FileEntity] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE TABLE [ShareEntity] (
        [Id] uniqueidentifier NOT NULL,
        [FileId] uniqueidentifier NOT NULL,
        [UserId] uniqueidentifier NOT NULL,
        [Role] nvarchar(64) NOT NULL,
        [SharedBy] uniqueidentifier NOT NULL,
        [SharedAt] datetimeoffset NOT NULL,
        [ExpiresAt] datetimeoffset NULL,
        [LastUsedAt] datetimeoffset NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_ShareEntity] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_ShareEntity_FileEntity_FileId] FOREIGN KEY ([FileId]) REFERENCES [FileEntity] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_ShareEntity_UserEntity_UserId] FOREIGN KEY ([UserId]) REFERENCES [UserEntity] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE TABLE [VersionEntity] (
        [Id] uniqueidentifier NOT NULL,
        [FileId] uniqueidentifier NOT NULL,
        [VersionNo] int NOT NULL,
        [SizeBytes] bigint NOT NULL,
        [CiphertextBytes] bigint NOT NULL,
        [ChunkCount] int NOT NULL,
        [Digest] nvarchar(max) NOT NULL,
        [EncNote] nvarchar(max) NULL,
        [NoteIv] nvarchar(max) NULL,
        [StoragePfx] nvarchar(512) NOT NULL,
        [Committed] bit NOT NULL,
        [CreatedBy] uniqueidentifier NOT NULL,
        [CommitHash] nvarchar(max) NULL,
        [Generation] int NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_VersionEntity] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_VersionEntity_FileEntity_FileId] FOREIGN KEY ([FileId]) REFERENCES [FileEntity] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE TABLE [ChunkEntity] (
        [Id] uniqueidentifier NOT NULL,
        [VersionId] uniqueidentifier NOT NULL,
        [Index] int NOT NULL,
        [Iv] nvarchar(max) NOT NULL,
        [Tag] nvarchar(max) NOT NULL,
        [Digest] nvarchar(max) NOT NULL,
        [ObjectKey] nvarchar(512) NOT NULL,
        [ObjectVersionId] nvarchar(max) NOT NULL,
        [SizeBytes] bigint NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_ChunkEntity] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_ChunkEntity_VersionEntity_VersionId] FOREIGN KEY ([VersionId]) REFERENCES [VersionEntity] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE TABLE [LinkEntity] (
        [Id] uniqueidentifier NOT NULL,
        [Generation] int NOT NULL,
        [TokenHash] nvarchar(128) NOT NULL,
        [ProtectedToken] nvarchar(max) NOT NULL,
        [FileId] uniqueidentifier NOT NULL,
        [VersionId] uniqueidentifier NOT NULL,
        [CreatedBy] uniqueidentifier NOT NULL,
        [ReWrapped] nvarchar(max) NULL,
        [PassphraseSalt] nvarchar(max) NULL,
        [EncName] nvarchar(max) NOT NULL,
        [NameIv] nvarchar(max) NOT NULL,
        [ExpiresAt] datetimeoffset NOT NULL,
        [MaxDownloads] int NOT NULL,
        [Downloads] int NOT NULL,
        [RequireSignIn] bit NOT NULL,
        [AllowDownload] bit NOT NULL,
        [Revoked] bit NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_LinkEntity] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_LinkEntity_VersionEntity_VersionId] FOREIGN KEY ([VersionId]) REFERENCES [VersionEntity] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE TABLE [WrappedKeyEntity] (
        [Id] uniqueidentifier NOT NULL,
        [VersionId] uniqueidentifier NOT NULL,
        [UserId] uniqueidentifier NOT NULL,
        [KeyVersion] int NOT NULL,
        [Wrapped] nvarchar(max) NOT NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [RowVersion] rowversion NOT NULL,
        CONSTRAINT [PK_WrappedKeyEntity] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_WrappedKeyEntity_UserEntity_UserId] FOREIGN KEY ([UserId]) REFERENCES [UserEntity] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_WrappedKeyEntity_VersionEntity_VersionId] FOREIGN KEY ([VersionId]) REFERENCES [VersionEntity] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE UNIQUE INDEX [IX_AuditAnchorEntity_Date] ON [AuditAnchorEntity] ([Date]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE UNIQUE INDEX [IX_AuditEntryEntity_Seq] ON [AuditEntryEntity] ([Seq]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE INDEX [IX_AuditEntryEntity_Timestamp_ActorId] ON [AuditEntryEntity] ([Timestamp], [ActorId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE INDEX [IX_AuditEntryEntity_VaultId_Seq] ON [AuditEntryEntity] ([VaultId], [Seq]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE INDEX [IX_ChallengeEntity_ExpiresAt] ON [ChallengeEntity] ([ExpiresAt]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE INDEX [IX_ChallengeEntity_Kind_TokenHash] ON [ChallengeEntity] ([Kind], [TokenHash]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE UNIQUE INDEX [IX_ChunkEntity_VersionId_Index] ON [ChunkEntity] ([VersionId], [Index]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_FactorEntity_CredentialId] ON [FactorEntity] ([CredentialId]) WHERE [CredentialId] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE INDEX [IX_FactorEntity_UserId] ON [FactorEntity] ([UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE UNIQUE INDEX [IX_FavoriteEntity_FileId_UserId] ON [FavoriteEntity] ([FileId], [UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE INDEX [IX_FileAccessEntity_FileId] ON [FileAccessEntity] ([FileId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE INDEX [IX_FileAccessEntity_UserId_At] ON [FileAccessEntity] ([UserId], [At]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE INDEX [IX_FileEntity_VaultId_State_DeletedAt] ON [FileEntity] ([VaultId], [State], [DeletedAt]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE UNIQUE INDEX [IX_InvitationEntity_TokenHash] ON [InvitationEntity] ([TokenHash]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE INDEX [IX_InvitationEntity_VaultId] ON [InvitationEntity] ([VaultId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE UNIQUE INDEX [IX_KeyHistoryEntity_UserId_KeyVersion] ON [KeyHistoryEntity] ([UserId], [KeyVersion]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE UNIQUE INDEX [IX_LinkEntity_TokenHash] ON [LinkEntity] ([TokenHash]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE INDEX [IX_LinkEntity_VersionId] ON [LinkEntity] ([VersionId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE INDEX [IX_MemberEntity_UserId] ON [MemberEntity] ([UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE UNIQUE INDEX [IX_MemberEntity_VaultId_UserId] ON [MemberEntity] ([VaultId], [UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE INDEX [IX_NotificationEntity_UserId_Read_CreatedAt] ON [NotificationEntity] ([UserId], [Read], [CreatedAt]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE UNIQUE INDEX [IX_NotificationPrefEntity_UserId_Key] ON [NotificationPrefEntity] ([UserId], [Key]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE UNIQUE INDEX [IX_PendingGrantEntity_VaultId_UserId] ON [PendingGrantEntity] ([VaultId], [UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE UNIQUE INDEX [IX_RateLimitEntity_Key] ON [RateLimitEntity] ([Key]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE INDEX [IX_RecoveryCodeEntity_UserId] ON [RecoveryCodeEntity] ([UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE INDEX [IX_RefreshTokenEntity_SessionId] ON [RefreshTokenEntity] ([SessionId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE UNIQUE INDEX [IX_RefreshTokenEntity_TokenHash] ON [RefreshTokenEntity] ([TokenHash]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE INDEX [IX_SessionEntity_UserId_RevokedAt] ON [SessionEntity] ([UserId], [RevokedAt]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE UNIQUE INDEX [IX_ShareEntity_FileId_UserId] ON [ShareEntity] ([FileId], [UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE INDEX [IX_ShareEntity_UserId] ON [ShareEntity] ([UserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE INDEX [IX_UploadSessionEntity_State_ExpiresAt] ON [UploadSessionEntity] ([State], [ExpiresAt]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE UNIQUE INDEX [IX_UserEntity_Email] ON [UserEntity] ([Email]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE INDEX [IX_VaultEntity_OwnerId] ON [VaultEntity] ([OwnerId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE UNIQUE INDEX [IX_VersionEntity_FileId_VersionNo] ON [VersionEntity] ([FileId], [VersionNo]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE INDEX [IX_WorkItemEntity_State_AvailableAt_LeaseUntil] ON [WorkItemEntity] ([State], [AvailableAt], [LeaseUntil]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE UNIQUE INDEX [IX_WrappedKeyEntity_UserId_VersionId] ON [WrappedKeyEntity] ([UserId], [VersionId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    CREATE INDEX [IX_WrappedKeyEntity_VersionId] ON [WrappedKeyEntity] ([VersionId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026152750_InitialSchema'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261026152750_InitialSchema', N'10.0.14');
END;

COMMIT;
GO

