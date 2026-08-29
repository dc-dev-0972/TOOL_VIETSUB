using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using TOOL_VIETSUB.Data;
using TOOL_VIETSUB.Models;

namespace TOOL_VIETSUB.Showcase;

public sealed class ShowcaseService(
    ToolVietSubDbContext database,
    ShowcaseMediaStorage storage,
    ILogger<ShowcaseService> logger)
{
    public async Task<ShowcaseLandingResult> GetLandingAsync(CancellationToken cancellationToken)
    {
        ShowcaseVideo[] published;
        try
        {
            published = await database.ShowcaseVideos
                .AsNoTracking()
                .Where(item => item.StatusCode == ShowcaseVideoStatuses.Published
                    && item.DeletedAtUtc == null)
                .OrderBy(item => item.SortOrder)
                .ThenByDescending(item => item.PublishedAtUtc)
                .ToArrayAsync(cancellationToken);
        }
        catch (Exception exception) when (IsMissingShowcaseTable(exception))
        {
            logger.LogWarning("Showcase schema is not deployed yet; the landing page will use empty slots.");
            return new ShowcaseLandingResult(
                SchemaReady: false,
                ShowcaseCatalog.Categories.Select(item => new ShowcaseLandingItem(item, null)).ToArray());
        }

        var byCategory = published
            .GroupBy(item => item.CategoryCode, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        return new ShowcaseLandingResult(
            SchemaReady: true,
            ShowcaseCatalog.Categories.Select(category => new ShowcaseLandingItem(
                category,
                byCategory.TryGetValue(category.Code, out var video) ? ToPublicVideo(video) : null)).ToArray());
    }

    public async Task<IReadOnlyList<ShowcaseAdminVideo>> GetAdminVideosAsync(
        CancellationToken cancellationToken)
    {
        try
        {
            var entities = await database.ShowcaseVideos
                .AsNoTracking()
                .Where(item => item.DeletedAtUtc == null)
                .OrderBy(item => item.CategoryCode)
                .ThenBy(item => item.SortOrder)
                .ThenByDescending(item => item.UpdatedAtUtc)
                .ToArrayAsync(cancellationToken);
            return entities.Select(item => new ShowcaseAdminVideo(
                    item.ShowcaseVideoId,
                    item.CategoryCode,
                    item.Title,
                    item.Description,
                    item.OriginalFileName,
                    item.ContentType,
                    item.FileSizeBytes,
                    item.PosterFileName != null,
                    item.StatusCode,
                    item.SortOrder,
                    item.PublishedAtUtc,
                    item.CreatedAtUtc,
                    item.UpdatedAtUtc,
                    Convert.ToBase64String(item.RowVersion)))
                .ToArray();
        }
        catch (Exception exception) when (IsMissingShowcaseTable(exception))
        {
            throw new ShowcaseSchemaUnavailableException();
        }
    }

    public async Task<Guid> CreateAsync(
        Guid actorAdminId,
        ShowcaseUpload upload,
        string? ipAddress,
        CancellationToken cancellationToken)
    {
        var category = ShowcaseCatalog.GetRequired(upload.CategoryCode);
        var title = NormalizeRequired(upload.Title, 120, "Tiêu đề video");
        var description = NormalizeRequired(upload.Description, 500, "Mô tả video");
        await EnsureActiveAdminAsync(actorAdminId, cancellationToken);
        await EnsureSchemaReadyAsync(cancellationToken);

        StoredShowcaseMedia? videoMedia = null;
        StoredShowcaseMedia? posterMedia = null;
        try
        {
            videoMedia = await storage.SaveVideoAsync(
                upload.VideoStream,
                upload.VideoLength,
                cancellationToken);
            if (upload.PosterStream is not null && upload.PosterLength > 0)
            {
                posterMedia = await storage.SavePosterAsync(
                    upload.PosterStream,
                    upload.PosterLength,
                    cancellationToken);
            }

            var nowUtc = DateTime.UtcNow;
            var entity = new ShowcaseVideo
            {
                ShowcaseVideoId = Guid.NewGuid(),
                CategoryCode = category.Code,
                Title = title,
                Description = description,
                OriginalFileName = NormalizeFileName(upload.OriginalVideoFileName),
                StoredFileName = videoMedia.StoredFileName,
                ContentType = videoMedia.ContentType,
                FileSizeBytes = videoMedia.SizeBytes,
                ChecksumSha256 = videoMedia.Sha256,
                PosterFileName = posterMedia?.StoredFileName,
                PosterContentType = posterMedia?.ContentType,
                PosterSizeBytes = posterMedia?.SizeBytes,
                PosterChecksumSha256 = posterMedia?.Sha256,
                StatusCode = upload.PublishNow
                    ? ShowcaseVideoStatuses.Published
                    : ShowcaseVideoStatuses.Draft,
                SortOrder = NormalizeSortOrder(upload.SortOrder, category.SortOrder),
                CreatedByUserId = actorAdminId,
                UpdatedByUserId = actorAdminId,
                PublishedAtUtc = upload.PublishNow ? nowUtc : null,
                CreatedAtUtc = nowUtc,
                UpdatedAtUtc = nowUtc,
            };

            await using var transaction = await database.Database.BeginTransactionAsync(
                IsolationLevel.Serializable,
                cancellationToken);
            if (upload.PublishNow)
            {
                await HidePublishedInCategoryAsync(category.Code, actorAdminId, nowUtc, null, cancellationToken);
                // Flush the old Published row first so the filtered unique index cannot
                // observe two Published rows while EF orders commands in this transaction.
                await database.SaveChangesAsync(cancellationToken);
            }
            database.ShowcaseVideos.Add(entity);
            AddAudit(actorAdminId, "ADMIN_SHOWCASE_CREATE", ipAddress, new
            {
                entity.ShowcaseVideoId,
                entity.CategoryCode,
                entity.StatusCode,
                entity.FileSizeBytes,
            }, nowUtc);
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return entity.ShowcaseVideoId;
        }
        catch
        {
            if (videoMedia is not null) storage.DeleteVideo(videoMedia.StoredFileName);
            if (posterMedia is not null) storage.DeletePoster(posterMedia.StoredFileName);
            throw;
        }
    }

    public async Task UpdateMetadataAsync(
        Guid actorAdminId,
        Guid videoId,
        ShowcaseMetadataUpdate update,
        string? ipAddress,
        CancellationToken cancellationToken)
    {
        var category = ShowcaseCatalog.GetRequired(update.CategoryCode);
        var title = NormalizeRequired(update.Title, 120, "Tiêu đề video");
        var description = NormalizeRequired(update.Description, 500, "Mô tả video");
        var expectedRowVersion = DecodeRowVersion(update.RowVersion);
        await EnsureActiveAdminAsync(actorAdminId, cancellationToken);
        await using var transaction = await database.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);
        var entity = await RequireVideoAsync(videoId, cancellationToken);
        EnsureCurrentRowVersion(entity.RowVersion, expectedRowVersion);
        var nowUtc = DateTime.UtcNow;
        if (entity.StatusCode == ShowcaseVideoStatuses.Published
            && !string.Equals(entity.CategoryCode, category.Code, StringComparison.OrdinalIgnoreCase))
        {
            await HidePublishedInCategoryAsync(category.Code, actorAdminId, nowUtc, entity.ShowcaseVideoId, cancellationToken);
            await database.SaveChangesAsync(cancellationToken);
        }

        entity.CategoryCode = category.Code;
        entity.Title = title;
        entity.Description = description;
        entity.SortOrder = NormalizeSortOrder(update.SortOrder, category.SortOrder);
        entity.UpdatedByUserId = actorAdminId;
        entity.UpdatedAtUtc = nowUtc;
        AddAudit(actorAdminId, "ADMIN_SHOWCASE_UPDATE", ipAddress, new
        {
            entity.ShowcaseVideoId,
            entity.CategoryCode,
            entity.StatusCode,
        }, nowUtc);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task PublishAsync(
        Guid actorAdminId,
        Guid videoId,
        string? ipAddress,
        CancellationToken cancellationToken)
    {
        await EnsureActiveAdminAsync(actorAdminId, cancellationToken);
        await using var transaction = await database.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);
        var entity = await RequireVideoAsync(videoId, cancellationToken);
        var nowUtc = DateTime.UtcNow;
        await HidePublishedInCategoryAsync(
            entity.CategoryCode,
            actorAdminId,
            nowUtc,
            entity.ShowcaseVideoId,
            cancellationToken);
        await database.SaveChangesAsync(cancellationToken);
        entity.StatusCode = ShowcaseVideoStatuses.Published;
        entity.PublishedAtUtc = nowUtc;
        entity.UpdatedByUserId = actorAdminId;
        entity.UpdatedAtUtc = nowUtc;
        AddAudit(actorAdminId, "ADMIN_SHOWCASE_PUBLISH", ipAddress, new
        {
            entity.ShowcaseVideoId,
            entity.CategoryCode,
        }, nowUtc);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task HideAsync(
        Guid actorAdminId,
        Guid videoId,
        string? ipAddress,
        CancellationToken cancellationToken)
    {
        await EnsureActiveAdminAsync(actorAdminId, cancellationToken);
        var entity = await RequireVideoAsync(videoId, cancellationToken);
        var nowUtc = DateTime.UtcNow;
        entity.StatusCode = ShowcaseVideoStatuses.Hidden;
        entity.PublishedAtUtc = null;
        entity.UpdatedByUserId = actorAdminId;
        entity.UpdatedAtUtc = nowUtc;
        AddAudit(actorAdminId, "ADMIN_SHOWCASE_HIDE", ipAddress, new
        {
            entity.ShowcaseVideoId,
            entity.CategoryCode,
        }, nowUtc);
        await database.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAsync(
        Guid actorAdminId,
        Guid videoId,
        string? ipAddress,
        CancellationToken cancellationToken)
    {
        await EnsureActiveAdminAsync(actorAdminId, cancellationToken);
        var entity = await RequireVideoAsync(videoId, cancellationToken);
        var nowUtc = DateTime.UtcNow;
        entity.StatusCode = ShowcaseVideoStatuses.Hidden;
        entity.PublishedAtUtc = null;
        entity.DeletedAtUtc = nowUtc;
        entity.UpdatedByUserId = actorAdminId;
        entity.UpdatedAtUtc = nowUtc;
        AddAudit(actorAdminId, "ADMIN_SHOWCASE_DELETE", ipAddress, new
        {
            entity.ShowcaseVideoId,
            entity.CategoryCode,
        }, nowUtc);
        await database.SaveChangesAsync(cancellationToken);
        storage.DeleteVideo(entity.StoredFileName);
        storage.DeletePoster(entity.PosterFileName);
    }

    public Task<ShowcaseMediaDescriptor?> GetPublicMediaAsync(
        Guid videoId,
        bool poster,
        CancellationToken cancellationToken) =>
        GetMediaAsync(videoId, poster, publishedOnly: true, cancellationToken);

    public Task<ShowcaseMediaDescriptor?> GetAdminMediaAsync(
        Guid videoId,
        bool poster,
        CancellationToken cancellationToken) =>
        GetMediaAsync(videoId, poster, publishedOnly: false, cancellationToken);

    private async Task<ShowcaseMediaDescriptor?> GetMediaAsync(
        Guid videoId,
        bool poster,
        bool publishedOnly,
        CancellationToken cancellationToken)
    {
        ShowcaseVideo? entity;
        try
        {
            entity = await database.ShowcaseVideos.AsNoTracking().SingleOrDefaultAsync(
                item => item.ShowcaseVideoId == videoId
                    && item.DeletedAtUtc == null
                    && (!publishedOnly || item.StatusCode == ShowcaseVideoStatuses.Published),
                cancellationToken);
        }
        catch (Exception exception) when (IsMissingShowcaseTable(exception))
        {
            return null;
        }
        if (entity is null) return null;

        var storedFileName = poster ? entity.PosterFileName : entity.StoredFileName;
        var contentType = poster ? entity.PosterContentType : entity.ContentType;
        var checksum = poster ? entity.PosterChecksumSha256 : entity.ChecksumSha256;
        if (string.IsNullOrWhiteSpace(storedFileName)
            || string.IsNullOrWhiteSpace(contentType)
            || string.IsNullOrWhiteSpace(checksum))
        {
            return null;
        }
        var path = poster
            ? storage.GetPosterPath(storedFileName)
            : storage.GetVideoPath(storedFileName);
        return File.Exists(path)
            ? new ShowcaseMediaDescriptor(path, contentType, checksum, entity.UpdatedAtUtc)
            : null;
    }

    private async Task<ShowcaseVideo> RequireVideoAsync(Guid videoId, CancellationToken cancellationToken) =>
        await RequireVideoCoreAsync(videoId, cancellationToken);

    private async Task<ShowcaseVideo> RequireVideoCoreAsync(
        Guid videoId,
        CancellationToken cancellationToken)
    {
        try
        {
            return await database.ShowcaseVideos.SingleOrDefaultAsync(
                item => item.ShowcaseVideoId == videoId && item.DeletedAtUtc == null,
                cancellationToken)
                ?? throw new InvalidOperationException("Không tìm thấy video showcase.");
        }
        catch (Exception exception) when (IsMissingShowcaseTable(exception))
        {
            throw new ShowcaseSchemaUnavailableException();
        }
    }

    private async Task EnsureSchemaReadyAsync(CancellationToken cancellationToken)
    {
        try
        {
            _ = await database.ShowcaseVideos.AsNoTracking()
                .Select(item => item.ShowcaseVideoId)
                .Take(1)
                .AnyAsync(cancellationToken);
        }
        catch (Exception exception) when (IsMissingShowcaseTable(exception))
        {
            throw new ShowcaseSchemaUnavailableException();
        }
    }

    private async Task EnsureActiveAdminAsync(Guid actorAdminId, CancellationToken cancellationToken)
    {
        var active = await database.Users.AnyAsync(
            item => item.UserId == actorAdminId
                && item.RoleCode == "ADMIN"
                && item.StatusCode == "ACTIVE"
                && item.DeletedAtUtc == null,
            cancellationToken);
        if (!active) throw new UnauthorizedAccessException("Phiên quản trị không còn hợp lệ.");
    }

    private async Task HidePublishedInCategoryAsync(
        string categoryCode,
        Guid actorAdminId,
        DateTime nowUtc,
        Guid? exceptVideoId,
        CancellationToken cancellationToken)
    {
        var currentlyPublished = await database.ShowcaseVideos.Where(item =>
            item.CategoryCode == categoryCode
            && item.StatusCode == ShowcaseVideoStatuses.Published
            && item.DeletedAtUtc == null
            && (!exceptVideoId.HasValue || item.ShowcaseVideoId != exceptVideoId.Value))
            .ToArrayAsync(cancellationToken);
        foreach (var item in currentlyPublished)
        {
            item.StatusCode = ShowcaseVideoStatuses.Hidden;
            item.PublishedAtUtc = null;
            item.UpdatedByUserId = actorAdminId;
            item.UpdatedAtUtc = nowUtc;
        }
    }

    private void AddAudit(Guid actorAdminId, string eventCode, string? ipAddress, object details, DateTime nowUtc)
    {
        database.SecurityAuditLogs.Add(new SecurityAuditLog
        {
            UserId = actorAdminId,
            EventCode = eventCode,
            OutcomeCode = "SUCCESS",
            IpAddress = ipAddress,
            DeviceId = "WEB_ADMIN",
            DetailsJson = JsonSerializer.Serialize(details),
            CreatedAtUtc = nowUtc,
        });
    }

    private static ShowcasePublicVideo ToPublicVideo(ShowcaseVideo item) => new(
        item.ShowcaseVideoId,
        item.Title,
        item.Description,
        item.ContentType,
        item.PosterFileName is not null,
        item.UpdatedAtUtc);

    private static string NormalizeRequired(string? value, int maximumLength, string fieldName)
    {
        var normalized = value?.Trim();
        if (string.IsNullOrWhiteSpace(normalized))
        {
            throw new InvalidOperationException($"{fieldName} không được để trống.");
        }
        if (normalized.Length > maximumLength)
        {
            throw new InvalidOperationException($"{fieldName} không được vượt quá {maximumLength} ký tự.");
        }
        return normalized;
    }

    private static string NormalizeFileName(string fileName)
    {
        var normalized = Path.GetFileName(fileName.Trim());
        if (string.IsNullOrWhiteSpace(normalized)) return "video";
        return normalized.Length <= 260 ? normalized : normalized[..260];
    }

    private static int NormalizeSortOrder(int sortOrder, int fallback) =>
        sortOrder is >= 0 and <= 10_000 ? sortOrder : fallback;

    private static byte[] DecodeRowVersion(string value)
    {
        try
        {
            return Convert.FromBase64String(value);
        }
        catch (FormatException exception)
        {
            throw new InvalidOperationException("Phiên bản dữ liệu video không hợp lệ.", exception);
        }
    }

    private static void EnsureCurrentRowVersion(byte[] actual, byte[] expected)
    {
        if (!CryptographicOperations.FixedTimeEquals(actual, expected))
        {
            throw new DbUpdateConcurrencyException(
                "Video đã được quản trị viên khác cập nhật. Hãy tải lại trang trước khi lưu.");
        }
    }

    private static bool IsMissingShowcaseTable(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is SqlException { Number: 208 }) return true;
        }
        return false;
    }
}

public sealed record ShowcaseLandingResult(
    bool SchemaReady,
    IReadOnlyList<ShowcaseLandingItem> Items);

public sealed record ShowcaseLandingItem(
    ShowcaseCategory Category,
    ShowcasePublicVideo? Video);

public sealed record ShowcasePublicVideo(
    Guid VideoId,
    string Title,
    string Description,
    string ContentType,
    bool HasPoster,
    DateTime UpdatedAtUtc);

public sealed record ShowcaseAdminVideo(
    Guid VideoId,
    string CategoryCode,
    string Title,
    string Description,
    string OriginalFileName,
    string ContentType,
    long FileSizeBytes,
    bool HasPoster,
    string StatusCode,
    int SortOrder,
    DateTime? PublishedAtUtc,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    string RowVersion);

public sealed record ShowcaseUpload(
    string CategoryCode,
    string Title,
    string Description,
    string OriginalVideoFileName,
    Stream VideoStream,
    long VideoLength,
    Stream? PosterStream,
    long PosterLength,
    int SortOrder,
    bool PublishNow);

public sealed record ShowcaseMetadataUpdate(
    string CategoryCode,
    string Title,
    string Description,
    int SortOrder,
    string RowVersion);

public sealed record ShowcaseMediaDescriptor(
    string PhysicalPath,
    string ContentType,
    string Sha256,
    DateTime UpdatedAtUtc);

public sealed class ShowcaseSchemaUnavailableException()
    : InvalidOperationException("Chưa triển khai database showcase. Hãy chạy migration TOOL_VIETSUB_SHOWCASE_V10.sql.");
