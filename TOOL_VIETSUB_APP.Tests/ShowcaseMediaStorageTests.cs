using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using TOOL_VIETSUB.Data;
using TOOL_VIETSUB.Models;
using TOOL_VIETSUB.Showcase;

namespace TOOL_VIETSUB_APP.Tests;

public sealed class ShowcaseMediaStorageTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "tool-vietsub-showcase-tests",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task SaveVideoAsync_DetectsMp4AndPersistsChecksum()
    {
        var bytes = new byte[]
        {
            0x00, 0x00, 0x00, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p',
            (byte)'i', (byte)'s', (byte)'o', (byte)'m', 0x00, 0x00, 0x02, 0x00,
            (byte)'i', (byte)'s', (byte)'o', (byte)'m', (byte)'m', (byte)'p', (byte)'4', (byte)'2'
        };
        var storage = CreateStorage();

        var result = await storage.SaveVideoAsync(
            new MemoryStream(bytes),
            bytes.Length,
            CancellationToken.None);

        Assert.Equal("video/mp4", result.ContentType);
        Assert.EndsWith(".mp4", result.StoredFileName, StringComparison.Ordinal);
        Assert.Equal(bytes.Length, result.SizeBytes);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), result.Sha256);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(storage.GetVideoPath(result.StoredFileName)));
    }

    [Fact]
    public async Task SaveVideoAsync_DetectsWebMHeader()
    {
        var bytes = new byte[] { 0x1A, 0x45, 0xDF, 0xA3, 0x9F, 0x42, 0x86, 0x81 };
        var result = await CreateStorage().SaveVideoAsync(
            new MemoryStream(bytes),
            bytes.Length,
            CancellationToken.None);

        Assert.Equal("video/webm", result.ContentType);
        Assert.EndsWith(".webm", result.StoredFileName, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SavePosterAsync_DetectsPngHeader()
    {
        var bytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00 };
        var result = await CreateStorage().SavePosterAsync(
            new MemoryStream(bytes),
            bytes.Length,
            CancellationToken.None);

        Assert.Equal("image/png", result.ContentType);
        Assert.EndsWith(".png", result.StoredFileName, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SaveVideoAsync_RejectsUnknownContentAndRemovesPartialFile()
    {
        var bytes = "MZ executable payload"u8.ToArray();
        var storage = CreateStorage();

        var exception = await Assert.ThrowsAsync<ShowcaseMediaException>(() =>
            storage.SaveVideoAsync(new MemoryStream(bytes), bytes.Length, CancellationToken.None));

        Assert.Equal("SHOWCASE_MEDIA_TYPE_INVALID", exception.Code);
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(_root, "videos")));
    }

    [Fact]
    public async Task SaveVideoAsync_RejectsDeclaredLengthMismatch()
    {
        var bytes = new byte[]
        {
            0x00, 0x00, 0x00, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p',
            (byte)'i', (byte)'s', (byte)'o', (byte)'m'
        };
        var storage = CreateStorage();

        var exception = await Assert.ThrowsAsync<ShowcaseMediaException>(() =>
            storage.SaveVideoAsync(new MemoryStream(bytes), bytes.Length + 1, CancellationToken.None));

        Assert.Equal("SHOWCASE_MEDIA_LENGTH_MISMATCH", exception.Code);
    }

    [Fact]
    public async Task SaveVideoAsync_RejectsDeclaredSizeAboveLimitBeforeReading()
    {
        var storage = CreateStorage(maxVideoBytes: 8);

        var exception = await Assert.ThrowsAsync<ShowcaseMediaException>(() =>
            storage.SaveVideoAsync(new MemoryStream(new byte[9]), 9, CancellationToken.None));

        Assert.Equal("SHOWCASE_MEDIA_TOO_LARGE", exception.Code);
    }

    [Fact]
    public void StoredPath_RejectsTraversal()
    {
        var storage = CreateStorage();

        Assert.Throws<InvalidDataException>(() => storage.GetVideoPath("..\\secret.mp4"));
        Assert.Throws<InvalidDataException>(() => storage.GetPosterPath("../secret.png"));
    }

    [Fact]
    public void Catalog_ContainsExactlyFiveStableCategories()
    {
        Assert.Equal(
            ["OCR", "TRANSLATE", "VOICE", "CLEAN", "BATCH"],
            ShowcaseCatalog.Categories.Select(item => item.Code));
        Assert.Equal(5, ShowcaseCatalog.Categories.Select(item => item.SortOrder).Distinct().Count());
    }

    [Fact]
    public void EfModel_EnforcesOnePublishedVideoPerCategory()
    {
        var options = new DbContextOptionsBuilder<ToolVietSubDbContext>()
            .UseSqlServer("Server=(local);Database=tool_vietsub_model_only;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;
        using var database = new ToolVietSubDbContext(options);
        var entity = database.Model.FindEntityType(typeof(ShowcaseVideo));

        Assert.NotNull(entity);
        var publishedIndex = Assert.Single(
            entity.GetIndexes(),
            index => index.GetDatabaseName() == "UX_showcase_videos_published_category");
        Assert.True(publishedIndex.IsUnique);
        Assert.Contains("PUBLISHED", publishedIndex.GetFilter(), StringComparison.Ordinal);
    }

    private ShowcaseMediaStorage CreateStorage(long maxVideoBytes = 1_024) => new(
        Options.Create(new ShowcaseMediaOptions
        {
            RootDirectory = _root,
            MaxVideoBytes = maxVideoBytes,
            MaxPosterBytes = 1_024
        }),
        new TestWebHostEnvironment { ContentRootPath = _root });

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private sealed class TestWebHostEnvironment : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "TOOL_VIETSUB_APP.Tests";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = string.Empty;
        public string EnvironmentName { get; set; } = "Test";
        public string ContentRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
