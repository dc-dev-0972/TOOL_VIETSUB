using TOOL_VIETSUB_APP.Core;
using TOOL_VIETSUB_APP.Media;

namespace TOOL_VIETSUB_APP.Tests;

public sealed class ProjectCoverThumbnailServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "TOOL_VIETSUB_TESTS",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public void TryParseCoverPath_AcceptsValidShaAndRejectsTraversal()
    {
        var sha = new string('b', 64);
        var url = ProjectCoverThumbnailService.GetCoverUrl(sha);
        var uri = new Uri(url);

        Assert.True(ProjectCoverThumbnailService.TryParseCoverPath(uri.AbsolutePath, out var parsedSha));
        Assert.Equal(sha, parsedSha);

        Assert.False(ProjectCoverThumbnailService.TryParseCoverPath("/project-thumbnail/v1/../../secret.jpg", out _));
        Assert.False(ProjectCoverThumbnailService.TryParseCoverPath("/project-thumbnail/v1/not-a-sha.jpg", out _));
        Assert.False(ProjectCoverThumbnailService.TryParseCoverPath("/project-thumbnail/v2/" + sha + ".jpg", out _));
    }

    [Fact]
    public async Task TryResolveCachedPath_ReturnsCachedCoverOnlyWhenUsable()
    {
        var paths = new AppPaths(_root);
        await using var service = new ProjectCoverThumbnailService(paths, () => null);
        var sha = new string('c', 64);
        var requestPath = $"/project-thumbnail/v1/{sha}.jpg";

        Assert.Null(service.TryResolveCachedPath(requestPath));

        var cachePath = service.GetCachePath(sha);
        Directory.CreateDirectory(Path.GetDirectoryName(cachePath)!);
        await File.WriteAllBytesAsync(cachePath, new byte[256]);

        Assert.Equal(cachePath, service.TryResolveCachedPath(requestPath));
        Assert.Equal(ProjectCoverThumbnailService.GetCoverUrl(sha), service.TryGetCachedUrl(sha));
    }

    [Fact]
    public void GetTimestamp_SelectsRepresentativeEarlyFrameWithinBounds()
    {
        Assert.Equal(12d, ProjectCoverThumbnailService.GetTimestamp(100d), precision: 3);
        Assert.Equal(15d, ProjectCoverThumbnailService.GetTimestamp(300d), precision: 3);
        Assert.InRange(ProjectCoverThumbnailService.GetTimestamp(1d), 0.05d, 0.9d);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
