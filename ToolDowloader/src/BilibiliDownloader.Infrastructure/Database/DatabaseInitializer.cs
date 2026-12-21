using BilibiliDownloader.Application.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BilibiliDownloader.Infrastructure.Database;

public sealed class DatabaseInitializer(
    IDbContextFactory<AppDbContext> contextFactory,
    IHistoryService historyService,
    IChannelCatalogService channelCatalogService,
    ILogger<DatabaseInitializer> logger) : IDatabaseInitializer
{
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await context.Database.EnsureCreatedAsync(cancellationToken).ConfigureAwait(false);
        await ApplyChannelSchemaAsync(context, cancellationToken).ConfigureAwait(false);
        await context.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", cancellationToken).ConfigureAwait(false);
        await context.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys=ON;", cancellationToken).ConfigureAwait(false);
        await context.Database.ExecuteSqlRawAsync("PRAGMA busy_timeout=5000;", cancellationToken).ConfigureAwait(false);
        await historyService.MarkRunningAsInterruptedAsync(cancellationToken).ConfigureAwait(false);
        await channelCatalogService.MarkInterruptedAsync(cancellationToken).ConfigureAwait(false);
        logger.LogInformation("SQLite database initialized");
    }

    private static async Task ApplyChannelSchemaAsync(
        AppDbContext context,
        CancellationToken cancellationToken)
    {
        string[] statements =
        [
            """
            CREATE TABLE IF NOT EXISTS Channels (
                Id TEXT NOT NULL CONSTRAINT PK_Channels PRIMARY KEY,
                RemoteChannelId INTEGER NOT NULL,
                CanonicalUrl TEXT NOT NULL,
                DisplayName TEXT NOT NULL,
                AvatarUrl TEXT NULL,
                ReportedVideoCount INTEGER NOT NULL,
                LastScanStartedAtUtc TEXT NULL,
                LastScanCompletedAtUtc TEXT NULL,
                LastScanStatus INTEGER NULL,
                CreatedAtUtc TEXT NOT NULL,
                UpdatedAtUtc TEXT NOT NULL
            );
            """,
            "CREATE UNIQUE INDEX IF NOT EXISTS IX_Channels_RemoteChannelId ON Channels (RemoteChannelId);",
            """
            CREATE TABLE IF NOT EXISTS ChannelScanSessions (
                Id TEXT NOT NULL CONSTRAINT PK_ChannelScanSessions PRIMARY KEY,
                ChannelId TEXT NOT NULL,
                Mode INTEGER NOT NULL,
                Status INTEGER NOT NULL,
                NextPageNumber INTEGER NOT NULL,
                PagesScanned INTEGER NOT NULL,
                VideosDiscovered INTEGER NOT NULL,
                PartsDiscovered INTEGER NOT NULL,
                NewItems INTEGER NOT NULL,
                DuplicateItems INTEGER NOT NULL,
                StartedAtUtc TEXT NOT NULL,
                CompletedAtUtc TEXT NULL,
                ErrorCode TEXT NULL,
                ErrorMessage TEXT NULL,
                CONSTRAINT FK_ChannelScanSessions_Channels_ChannelId FOREIGN KEY (ChannelId) REFERENCES Channels (Id) ON DELETE CASCADE
            );
            """,
            "CREATE INDEX IF NOT EXISTS IX_ChannelScanSessions_ChannelId_StartedAtUtc ON ChannelScanSessions (ChannelId, StartedAtUtc);",
            """
            CREATE TABLE IF NOT EXISTS ChannelCatalogItems (
                Id TEXT NOT NULL CONSTRAINT PK_ChannelCatalogItems PRIMARY KEY,
                ChannelId TEXT NOT NULL,
                Bvid TEXT NOT NULL,
                PageNumber INTEGER NOT NULL,
                Title TEXT NOT NULL,
                PartTitle TEXT NOT NULL,
                Author TEXT NOT NULL,
                ThumbnailUrl TEXT NOT NULL,
                SourceUrl TEXT NOT NULL,
                DurationSeconds INTEGER NOT NULL,
                PublishedAtUtc TEXT NULL,
                IsMultipart INTEGER NOT NULL,
                CatalogState INTEGER NOT NULL,
                LastDownloadJobId TEXT NULL,
                CompletedOutputPath TEXT NULL,
                LastSeenAtUtc TEXT NOT NULL,
                CreatedAtUtc TEXT NOT NULL,
                UpdatedAtUtc TEXT NOT NULL,
                CONSTRAINT FK_ChannelCatalogItems_Channels_ChannelId FOREIGN KEY (ChannelId) REFERENCES Channels (Id) ON DELETE CASCADE
            );
            """,
            "CREATE UNIQUE INDEX IF NOT EXISTS IX_ChannelCatalogItems_ChannelId_Bvid_PageNumber ON ChannelCatalogItems (ChannelId, Bvid, PageNumber);",
            "CREATE INDEX IF NOT EXISTS IX_ChannelCatalogItems_ChannelId_PublishedAtUtc ON ChannelCatalogItems (ChannelId, PublishedAtUtc);",
            "CREATE INDEX IF NOT EXISTS IX_ChannelCatalogItems_CatalogState ON ChannelCatalogItems (CatalogState);",
            """
            CREATE TABLE IF NOT EXISTS ChannelDownloadPlans (
                Id TEXT NOT NULL CONSTRAINT PK_ChannelDownloadPlans PRIMARY KEY,
                ChannelId TEXT NOT NULL,
                Status INTEGER NOT NULL,
                RequestedQuality INTEGER NOT NULL,
                OutputDirectory TEXT NOT NULL,
                SkipCompleted INTEGER NOT NULL,
                TotalItems INTEGER NOT NULL,
                CompletedItems INTEGER NOT NULL,
                FailedItems INTEGER NOT NULL,
                CreatedAtUtc TEXT NOT NULL,
                StartedAtUtc TEXT NULL,
                CompletedAtUtc TEXT NULL,
                CONSTRAINT FK_ChannelDownloadPlans_Channels_ChannelId FOREIGN KEY (ChannelId) REFERENCES Channels (Id) ON DELETE CASCADE
            );
            """,
            "CREATE INDEX IF NOT EXISTS IX_ChannelDownloadPlans_ChannelId_CreatedAtUtc ON ChannelDownloadPlans (ChannelId, CreatedAtUtc);",
            """
            CREATE TABLE IF NOT EXISTS ChannelDownloadPlanItems (
                Id TEXT NOT NULL CONSTRAINT PK_ChannelDownloadPlanItems PRIMARY KEY,
                PlanId TEXT NOT NULL,
                CatalogItemId TEXT NOT NULL,
                DownloadJobId TEXT NULL,
                Status INTEGER NOT NULL,
                AttemptCount INTEGER NOT NULL,
                LastErrorCode TEXT NULL,
                LastErrorMessage TEXT NULL,
                UpdatedAtUtc TEXT NOT NULL,
                CONSTRAINT FK_ChannelDownloadPlanItems_ChannelDownloadPlans_PlanId FOREIGN KEY (PlanId) REFERENCES ChannelDownloadPlans (Id) ON DELETE CASCADE,
                CONSTRAINT FK_ChannelDownloadPlanItems_ChannelCatalogItems_CatalogItemId FOREIGN KEY (CatalogItemId) REFERENCES ChannelCatalogItems (Id) ON DELETE RESTRICT
            );
            """,
            "CREATE UNIQUE INDEX IF NOT EXISTS IX_ChannelDownloadPlanItems_PlanId_CatalogItemId ON ChannelDownloadPlanItems (PlanId, CatalogItemId);",
            "CREATE INDEX IF NOT EXISTS IX_ChannelDownloadPlanItems_DownloadJobId ON ChannelDownloadPlanItems (DownloadJobId);",
            """
            CREATE TABLE IF NOT EXISTS BilibiliRateLimitStates (
                Id INTEGER NOT NULL CONSTRAINT PK_BilibiliRateLimitStates PRIMARY KEY,
                CooldownUntilUtc TEXT NULL,
                ConsecutiveRateLimits INTEGER NOT NULL,
                LastRateLimitedAtUtc TEXT NULL,
                UpdatedAtUtc TEXT NOT NULL
            );
            """,
            "INSERT OR IGNORE INTO BilibiliRateLimitStates (Id, ConsecutiveRateLimits, UpdatedAtUtc) VALUES (1, 0, CURRENT_TIMESTAMP);",
            "PRAGMA user_version = 2;"
        ];
        foreach (var statement in statements)
        {
            await context.Database.ExecuteSqlRawAsync(statement, cancellationToken).ConfigureAwait(false);
        }
    }
}
