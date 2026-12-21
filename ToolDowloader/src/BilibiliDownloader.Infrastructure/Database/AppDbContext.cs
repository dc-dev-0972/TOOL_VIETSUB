using BilibiliDownloader.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace BilibiliDownloader.Infrastructure.Database;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<DownloadHistory> DownloadHistories => Set<DownloadHistory>();
    public DbSet<AppSettings> AppSettings => Set<AppSettings>();
    public DbSet<BilibiliChannel> Channels => Set<BilibiliChannel>();
    public DbSet<ChannelScanSession> ChannelScanSessions => Set<ChannelScanSession>();
    public DbSet<ChannelCatalogItem> ChannelCatalogItems => Set<ChannelCatalogItem>();
    public DbSet<ChannelDownloadPlan> ChannelDownloadPlans => Set<ChannelDownloadPlan>();
    public DbSet<ChannelDownloadPlanItem> ChannelDownloadPlanItems => Set<ChannelDownloadPlanItem>();
    public DbSet<BilibiliRateLimitState> BilibiliRateLimitStates => Set<BilibiliRateLimitState>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var history = modelBuilder.Entity<DownloadHistory>();
        history.ToTable("DownloadHistories");
        history.HasKey(item => item.Id);
        history.Property(item => item.VideoId).HasMaxLength(32).IsRequired();
        history.Property(item => item.SourceUrl).HasMaxLength(2048).IsRequired();
        history.Property(item => item.Title).HasMaxLength(500).IsRequired();
        history.Property(item => item.Quality).HasMaxLength(32).IsRequired();
        history.Property(item => item.Format).HasMaxLength(16).IsRequired();
        history.Property(item => item.FilePath).HasMaxLength(2048);
        history.Property(item => item.ErrorCode).HasMaxLength(64);
        history.Property(item => item.ErrorMessage).HasMaxLength(1000);
        history.HasIndex(item => item.CreatedAtUtc);
        history.HasIndex(item => item.VideoId);
        history.HasIndex(item => item.Status);

        var settings = modelBuilder.Entity<AppSettings>();
        settings.ToTable("AppSettings");
        settings.HasKey(item => item.Id);
        settings.Property(item => item.DownloadFolder).HasMaxLength(2048).IsRequired();
        settings.Property(item => item.FfmpegPath).HasMaxLength(2048);
        settings.Property(item => item.DefaultFormat).HasMaxLength(16).IsRequired();

        var channel = modelBuilder.Entity<BilibiliChannel>();
        channel.ToTable("Channels");
        channel.HasKey(item => item.Id);
        channel.HasIndex(item => item.RemoteChannelId).IsUnique();
        channel.Property(item => item.CanonicalUrl).HasMaxLength(2048).IsRequired();
        channel.Property(item => item.DisplayName).HasMaxLength(500).IsRequired();
        channel.Property(item => item.AvatarUrl).HasMaxLength(2048);

        var scan = modelBuilder.Entity<ChannelScanSession>();
        scan.ToTable("ChannelScanSessions");
        scan.HasKey(item => item.Id);
        scan.HasIndex(item => new { item.ChannelId, item.StartedAtUtc });
        scan.Property(item => item.ErrorCode).HasMaxLength(64);
        scan.Property(item => item.ErrorMessage).HasMaxLength(1000);
        scan.HasOne(item => item.Channel)
            .WithMany()
            .HasForeignKey(item => item.ChannelId)
            .OnDelete(DeleteBehavior.Cascade);

        var catalog = modelBuilder.Entity<ChannelCatalogItem>();
        catalog.ToTable("ChannelCatalogItems");
        catalog.HasKey(item => item.Id);
        catalog.HasIndex(item => new { item.ChannelId, item.Bvid, item.PageNumber }).IsUnique();
        catalog.HasIndex(item => new { item.ChannelId, item.PublishedAtUtc });
        catalog.HasIndex(item => item.CatalogState);
        catalog.Property(item => item.Bvid).HasMaxLength(32).IsRequired();
        catalog.Property(item => item.Title).HasMaxLength(500).IsRequired();
        catalog.Property(item => item.PartTitle).HasMaxLength(500).IsRequired();
        catalog.Property(item => item.Author).HasMaxLength(500).IsRequired();
        catalog.Property(item => item.ThumbnailUrl).HasMaxLength(2048).IsRequired();
        catalog.Property(item => item.SourceUrl).HasMaxLength(2048).IsRequired();
        catalog.Property(item => item.CompletedOutputPath).HasMaxLength(2048);
        catalog.HasOne(item => item.Channel)
            .WithMany()
            .HasForeignKey(item => item.ChannelId)
            .OnDelete(DeleteBehavior.Cascade);

        var plan = modelBuilder.Entity<ChannelDownloadPlan>();
        plan.ToTable("ChannelDownloadPlans");
        plan.HasKey(item => item.Id);
        plan.HasIndex(item => new { item.ChannelId, item.CreatedAtUtc });
        plan.Property(item => item.OutputDirectory).HasMaxLength(2048).IsRequired();
        plan.HasOne(item => item.Channel)
            .WithMany()
            .HasForeignKey(item => item.ChannelId)
            .OnDelete(DeleteBehavior.Cascade);

        var planItem = modelBuilder.Entity<ChannelDownloadPlanItem>();
        planItem.ToTable("ChannelDownloadPlanItems");
        planItem.HasKey(item => item.Id);
        planItem.HasIndex(item => new { item.PlanId, item.CatalogItemId }).IsUnique();
        planItem.HasIndex(item => item.DownloadJobId);
        planItem.Property(item => item.LastErrorCode).HasMaxLength(64);
        planItem.Property(item => item.LastErrorMessage).HasMaxLength(1000);
        planItem.HasOne(item => item.Plan)
            .WithMany()
            .HasForeignKey(item => item.PlanId)
            .OnDelete(DeleteBehavior.Cascade);
        planItem.HasOne(item => item.CatalogItem)
            .WithMany()
            .HasForeignKey(item => item.CatalogItemId)
            .OnDelete(DeleteBehavior.Restrict);

        var rateLimit = modelBuilder.Entity<BilibiliRateLimitState>();
        rateLimit.ToTable("BilibiliRateLimitStates");
        rateLimit.HasKey(item => item.Id);
        rateLimit.Property(item => item.CooldownUntilUtc);
        rateLimit.Property(item => item.LastRateLimitedAtUtc);
        rateLimit.Property(item => item.UpdatedAtUtc).IsRequired();
    }
}
