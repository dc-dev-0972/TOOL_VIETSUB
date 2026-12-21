using BilibiliDownloader.Application.DTOs;
using BilibiliDownloader.Domain.Entities;
using BilibiliDownloader.Domain.Enums;
using BilibiliDownloader.Infrastructure.Database;
using BilibiliDownloader.Infrastructure.Bilibili;
using BilibiliDownloader.Tests.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Data.Sqlite;

namespace BilibiliDownloader.Tests.Database;

public sealed class ChannelPersistenceTests
{
    [Fact]
    public async Task Catalog_UpsertSameParts_IsIdempotent()
    {
        using var directory = new TemporaryDirectory();
        var factory = CreateFactory(directory.Path);
        await EnsureCreatedAsync(factory);
        var service = new ChannelCatalogService(factory);
        var channel = await service.UpsertChannelAsync(new BilibiliChannelDto
        {
            ChannelId = 2,
            CanonicalUrl = "https://space.bilibili.com/2/video",
            DisplayName = "Channel",
            ReportedVideoCount = 1
        });
        var now = DateTime.UtcNow;
        var item = CreateItem(channel.Id, now, "Original title");

        var first = await service.UpsertItemsAsync(channel.Id, [item], now);
        var second = await service.UpsertItemsAsync(
            channel.Id,
            [CreateItem(channel.Id, now.AddMinutes(1), "Updated title")],
            now.AddMinutes(1));
        var stored = await service.GetItemsAsync(channel.Id);

        Assert.Equal((1, 0), first);
        Assert.Equal((0, 1), second);
        Assert.Single(stored);
        Assert.Equal("Updated title", stored[0].Title);
    }

    [Fact]
    public async Task DatabaseInitializer_CalledTwice_KeepsSchemaAndData()
    {
        using var directory = new TemporaryDirectory();
        var factory = CreateFactory(directory.Path);
        var history = new HistoryService(factory);
        var catalog = new ChannelCatalogService(factory);
        var initializer = new DatabaseInitializer(
            factory,
            history,
            catalog,
            NullLogger<DatabaseInitializer>.Instance);

        await initializer.InitializeAsync();
        await catalog.UpsertChannelAsync(new BilibiliChannelDto
        {
            ChannelId = 99,
            CanonicalUrl = "https://space.bilibili.com/99/video",
            DisplayName = "Persistent channel"
        });
        await initializer.InitializeAsync();

        var channel = Assert.Single(await catalog.GetChannelsAsync());
        Assert.Equal(99, channel.RemoteChannelId);
        await using (var stateContext = await factory.CreateDbContextAsync())
        {
            Assert.Single(await stateContext.BilibiliRateLimitStates.ToArrayAsync());
        }
        await using var context = await factory.CreateDbContextAsync();
        await context.Database.OpenConnectionAsync();
        await using var command = context.Database.GetDbConnection().CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        var version = Convert.ToInt32(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(2, version);
    }

    [Fact]
    public async Task RateLimitCoordinator_PersistsGlobalEscalatingCooldown()
    {
        using var directory = new TemporaryDirectory();
        var factory = CreateFactory(directory.Path);
        await EnsureCreatedAsync(factory);

        var first = new BilibiliRateLimitCoordinator(
            factory,
            NullLogger<BilibiliRateLimitCoordinator>.Instance);
        await first.RegisterRateLimitAsync();

        await using (var context = await factory.CreateDbContextAsync())
        {
            var state = Assert.Single(await context.BilibiliRateLimitStates.ToArrayAsync());
            Assert.Equal(1, state.ConsecutiveRateLimits);
            Assert.True(state.CooldownUntilUtc > DateTime.UtcNow.AddMinutes(4));
        }

        var second = new BilibiliRateLimitCoordinator(
            factory,
            NullLogger<BilibiliRateLimitCoordinator>.Instance);
        await second.RegisterRateLimitAsync();

        await using var reloaded = await factory.CreateDbContextAsync();
        var escalated = Assert.Single(await reloaded.BilibiliRateLimitStates.ToArrayAsync());
        Assert.Equal(2, escalated.ConsecutiveRateLimits);
        Assert.True(escalated.CooldownUntilUtc > DateTime.UtcNow.AddMinutes(14));
    }

    [Fact]
    public async Task StartScan_InterruptedSession_ResumesCheckpoint()
    {
        using var directory = new TemporaryDirectory();
        var factory = CreateFactory(directory.Path);
        await EnsureCreatedAsync(factory);
        var service = new ChannelCatalogService(factory);
        var channel = await service.UpsertChannelAsync(new BilibiliChannelDto
        {
            ChannelId = 7,
            CanonicalUrl = "https://space.bilibili.com/7/video",
            DisplayName = "Resume channel"
        });
        var first = await service.StartScanAsync(channel.Id, ChannelScanMode.Full);
        await service.UpdateScanAsync(
            first.Id,
            ChannelScanStatus.Interrupted,
            nextPageNumber: 4,
            pagesScanned: 3,
            videosDiscovered: 90,
            partsDiscovered: 95,
            newItems: 95,
            duplicateItems: 0);

        var resumed = await service.StartScanAsync(channel.Id, ChannelScanMode.Full);

        Assert.Equal(first.Id, resumed.Id);
        Assert.Equal(4, resumed.NextPageNumber);
        Assert.Equal(3, resumed.PagesScanned);
        Assert.Equal(ChannelScanStatus.Scanning, resumed.Status);
    }

    [Fact]
    public async Task DatabaseInitializer_LegacyDatabase_AddsChannelSchemaWithoutLosingHistory()
    {
        using var directory = new TemporaryDirectory();
        var databasePath = Path.Combine(directory.Path, "legacy.db");
        await using (var connection = new SqliteConnection($"Data Source={databasePath};Pooling=False"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE DownloadHistories (
                    Id TEXT NOT NULL PRIMARY KEY,
                    VideoId TEXT NOT NULL,
                    SourceUrl TEXT NOT NULL,
                    Title TEXT NOT NULL,
                    Quality TEXT NOT NULL,
                    Format TEXT NOT NULL,
                    FilePath TEXT NULL,
                    FileSize INTEGER NULL,
                    Status INTEGER NOT NULL,
                    ErrorCode TEXT NULL,
                    ErrorMessage TEXT NULL,
                    CreatedAtUtc TEXT NOT NULL,
                    StartedAtUtc TEXT NULL,
                    CompletedAtUtc TEXT NULL
                );
                CREATE TABLE AppSettings (
                    Id INTEGER NOT NULL PRIMARY KEY,
                    DownloadFolder TEXT NOT NULL,
                    FfmpegPath TEXT NULL,
                    MaximumConcurrentDownloads INTEGER NOT NULL,
                    DefaultQuality INTEGER NOT NULL,
                    DefaultFormat TEXT NOT NULL,
                    AutoOpenFolder INTEGER NOT NULL,
                    DeleteTemporaryFiles INTEGER NOT NULL,
                    StartDownloadAutomatically INTEGER NOT NULL,
                    MaxFileSizeBytes INTEGER NOT NULL,
                    MaxRetryCount INTEGER NOT NULL,
                    NetworkTimeoutSeconds INTEGER NOT NULL,
                    FfmpegTimeoutMinutes INTEGER NOT NULL,
                    UpdatedAtUtc TEXT NOT NULL
                );
                INSERT INTO DownloadHistories (
                    Id, VideoId, SourceUrl, Title, Quality, Format, Status, CreatedAtUtc)
                VALUES (
                    '11111111-1111-1111-1111-111111111111',
                    'BV1BLBeB9E9c',
                    'https://www.bilibili.com/video/BV1BLBeB9E9c/',
                    'Legacy video',
                    '1080P',
                    'MP4',
                    4,
                    '2026-08-01 00:00:00');
                """;
            await command.ExecuteNonQueryAsync();
        }

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={databasePath};Pooling=False")
            .Options;
        var factory = new TestDbContextFactory(options);
        var history = new HistoryService(factory);
        var catalog = new ChannelCatalogService(factory);
        var initializer = new DatabaseInitializer(
            factory,
            history,
            catalog,
            NullLogger<DatabaseInitializer>.Instance);

        await initializer.InitializeAsync();

        var legacy = Assert.Single(await history.GetRecentAsync());
        Assert.Equal("Legacy video", legacy.Title);
        await catalog.UpsertChannelAsync(new BilibiliChannelDto
        {
            ChannelId = 101,
            CanonicalUrl = "https://space.bilibili.com/101/video",
            DisplayName = "Migrated channel"
        });
        Assert.Single(await catalog.GetChannelsAsync());
    }

    private static ChannelCatalogItem CreateItem(Guid channelId, DateTime now, string title) => new()
    {
        Id = Guid.NewGuid(),
        ChannelId = channelId,
        Bvid = "BV1BLBeB9E9c",
        PageNumber = 1,
        Title = title,
        PartTitle = "Part",
        Author = "Author",
        ThumbnailUrl = string.Empty,
        SourceUrl = "https://www.bilibili.com/video/BV1BLBeB9E9c/",
        LastSeenAtUtc = now,
        CreatedAtUtc = now,
        UpdatedAtUtc = now
    };

    private static TestDbContextFactory CreateFactory(string directory)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={Path.Combine(directory, "test.db")};Pooling=False")
            .Options;
        return new TestDbContextFactory(options);
    }

    private static async Task EnsureCreatedAsync(IDbContextFactory<AppDbContext> factory)
    {
        await using var context = await factory.CreateDbContextAsync();
        await context.Database.EnsureCreatedAsync();
    }

    private sealed class TestDbContextFactory(DbContextOptions<AppDbContext> options)
        : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options);

        public Task<AppDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateDbContext());
    }
}
