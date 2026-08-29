using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using TOOL_VIETSUB.Updates;

namespace TOOL_VIETSUB_APP.Tests;

public sealed class ReleaseManifestStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "tool-vietsub-release-store-tests",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task GetLatestAsync_LoadsOnlyMatchingInstallerFromReleaseRoot()
    {
        var releaseDirectory = Path.Combine(_root, "Releases", "stable", "win-x64");
        Directory.CreateDirectory(releaseDirectory);
        var installerPath = Path.Combine(releaseDirectory, "TOOL_VIETSUB_Setup_1.2.3_win-x64.exe");
        await File.WriteAllBytesAsync(installerPath, new byte[] { 1, 2, 3, 4 });
        var manifest = CreateManifest(Path.GetFileName(installerPath), 4);
        await File.WriteAllTextAsync(
            Path.Combine(releaseDirectory, "latest.json"),
            JsonSerializer.Serialize(manifest, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        var store = CreateStore();

        var result = await store.GetLatestAsync("stable", "win-x64", CancellationToken.None);

        Assert.Equal(manifest, result);
        Assert.Equal(Path.GetFullPath(installerPath), store.ResolveInstallerPath(result!));
    }

    [Fact]
    public async Task GetLatestAsync_RejectsInstallerPathTraversal()
    {
        var releaseDirectory = Path.Combine(_root, "Releases", "stable", "win-x64");
        Directory.CreateDirectory(releaseDirectory);
        var manifest = CreateManifest("..\\outside.exe", 4);
        await File.WriteAllTextAsync(
            Path.Combine(releaseDirectory, "latest.json"),
            JsonSerializer.Serialize(manifest, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        var store = CreateStore();

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            store.GetLatestAsync("stable", "win-x64", CancellationToken.None));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private ReleaseManifestStore CreateStore()
    {
        var environment = new TestWebHostEnvironment
        {
            ContentRootPath = _root,
            WebRootPath = Path.Combine(_root, "wwwroot"),
        };
        return new ReleaseManifestStore(
            Options.Create(new AppUpdateOptions
            {
                ReleaseDirectory = Path.Combine(_root, "Releases"),
            }),
            environment);
    }

    private static AppUpdateReleaseManifest CreateManifest(string installerFileName, long size) => new(
        1,
        "TOOL_VIETSUB",
        "stable",
        "win-x64",
        "1.2.3",
        "1.0.0",
        false,
        new DateTimeOffset(2026, 8, 26, 8, 0, 0, TimeSpan.Zero),
        installerFileName,
        size,
        new string('a', 64),
        null,
        "Test release",
        "test-signature");

    private sealed class TestWebHostEnvironment : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "TOOL_VIETSUB.Tests";

        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();

        public string WebRootPath { get; set; } = string.Empty;

        public string EnvironmentName { get; set; } = "Testing";

        public string ContentRootPath { get; set; } = string.Empty;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
