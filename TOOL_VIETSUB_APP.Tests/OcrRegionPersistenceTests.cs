using TOOL_VIETSUB_APP.Core;

namespace TOOL_VIETSUB_APP.Tests;

public sealed class OcrRegionPersistenceTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "TOOL_VIETSUB_OCR_REGION_TESTS",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Open_LegacyManifestMigratesCropTopToRegion()
    {
        var paths = new AppPaths(_root);
        var workspace = new ProjectWorkspaceService(paths);
        var project = await workspace.CreateAsync(Guid.NewGuid(), "OCR legacy");
        project.Settings.OcrCropTopRatio = 0.74;
        project.Settings.OcrRegion = null;
        await workspace.SaveAsync(project);

        var reopened = await new ProjectWorkspaceService(paths).OpenAsync(project.ProjectId);

        Assert.NotNull(reopened.Settings.OcrRegion);
        Assert.Equal(0, reopened.Settings.OcrRegion.X);
        Assert.Equal(0.74, reopened.Settings.OcrRegion.Y, 6);
        Assert.Equal(1, reopened.Settings.OcrRegion.Width);
        Assert.Equal(0.26, reopened.Settings.OcrRegion.Height, 6);
    }

    [Fact]
    public async Task SaveAndOpen_PreservesSelectedOcrRegion()
    {
        var paths = new AppPaths(_root);
        var workspace = new ProjectWorkspaceService(paths);
        var project = await workspace.CreateAsync(Guid.NewGuid(), "OCR region");
        project.Settings.OcrRegion = new OcrRegionSettings
        {
            X = 0.07,
            Y = 0.68,
            Width = 0.86,
            Height = 0.19,
        };
        await workspace.SaveAsync(project);

        var reopened = await new ProjectWorkspaceService(paths).OpenAsync(project.ProjectId);

        Assert.NotNull(reopened.Settings.OcrRegion);
        Assert.Equal(0.07, reopened.Settings.OcrRegion.X, 6);
        Assert.Equal(0.68, reopened.Settings.OcrRegion.Y, 6);
        Assert.Equal(0.86, reopened.Settings.OcrRegion.Width, 6);
        Assert.Equal(0.19, reopened.Settings.OcrRegion.Height, 6);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
