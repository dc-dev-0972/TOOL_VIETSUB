using TOOL_VIETSUB_APP.Core;
using TOOL_VIETSUB_APP.Media;

namespace TOOL_VIETSUB_APP.Tests;

public sealed class BackgroundMusicServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "TOOL_VIETSUB_BACKGROUND_MUSIC_TEST",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Import_CopiesMusicAndPersistsPortableReference()
    {
        var paths = new AppPaths(_root);
        var projects = new ProjectWorkspaceService(paths);
        var project = await projects.CreateAsync(Guid.NewGuid(), "Nhạc nền");
        var sourcePath = Path.Combine(_root, "background.mp3");
        await File.WriteAllBytesAsync(sourcePath, [1, 2, 3, 4, 5]);
        var service = new BackgroundMusicService(paths, projects, new FakeInspector(42));

        var music = await service.ImportAsync(project, sourcePath);

        Assert.Equal(BackgroundMusicService.Role, music.Role);
        Assert.Equal("COPY", music.ImportMode);
        Assert.Equal("background.mp3", music.FileName);
        Assert.Equal(42, music.Metadata.DurationSeconds);
        Assert.True(project.Settings.BackgroundMusicEnabled);
        Assert.Single(project.AudioTracks, item => item.Role == BackgroundMusicService.Role);
        Assert.True(File.Exists(paths.GetProjectPath(project.ProjectId, music.WorkspaceRelativePath!)));

        var reopened = await projects.OpenAsync(project.ProjectId);
        var restored = BackgroundMusicService.Find(reopened);
        Assert.NotNull(restored);
        Assert.Equal(music.Sha256, restored!.Sha256);
        Assert.True(reopened.Settings.BackgroundMusicEnabled);
    }

    [Fact]
    public async Task Replace_DeletesPreviousWorkspaceCopyOnlyAfterNewMusicIsSaved()
    {
        var paths = new AppPaths(_root);
        var projects = new ProjectWorkspaceService(paths);
        var project = await projects.CreateAsync(Guid.NewGuid(), "Thay nhạc nền");
        var firstPath = Path.Combine(_root, "first.mp3");
        var secondPath = Path.Combine(_root, "second.m4a");
        await File.WriteAllBytesAsync(firstPath, [1, 2, 3]);
        await File.WriteAllBytesAsync(secondPath, [4, 5, 6, 7]);
        var service = new BackgroundMusicService(paths, projects, new FakeInspector(30));
        var first = await service.ImportAsync(project, firstPath);
        var firstWorkspacePath = paths.GetProjectPath(project.ProjectId, first.WorkspaceRelativePath!);

        var second = await service.ImportAsync(project, secondPath);

        Assert.False(File.Exists(firstWorkspacePath));
        Assert.True(File.Exists(paths.GetProjectPath(project.ProjectId, second.WorkspaceRelativePath!)));
        Assert.Equal(second.MediaId, BackgroundMusicService.Find(project)!.MediaId);
        Assert.Single(project.AudioTracks, item => item.Role == BackgroundMusicService.Role);
    }

    [Fact]
    public async Task Remove_DisablesTrackAndDeletesWorkspaceCopy()
    {
        var paths = new AppPaths(_root);
        var projects = new ProjectWorkspaceService(paths);
        var project = await projects.CreateAsync(Guid.NewGuid(), "Xóa nhạc nền");
        var sourcePath = Path.Combine(_root, "remove.wav");
        await File.WriteAllBytesAsync(sourcePath, [8, 9, 10]);
        var service = new BackgroundMusicService(paths, projects, new FakeInspector(12));
        var music = await service.ImportAsync(project, sourcePath);
        var workspacePath = paths.GetProjectPath(project.ProjectId, music.WorkspaceRelativePath!);

        await service.RemoveAsync(project);

        Assert.False(project.Settings.BackgroundMusicEnabled);
        Assert.Null(BackgroundMusicService.Find(project));
        Assert.False(File.Exists(workspacePath));
    }

    [Fact]
    public async Task Import_RejectsUnsupportedExtensionBeforeCopying()
    {
        var paths = new AppPaths(_root);
        var projects = new ProjectWorkspaceService(paths);
        var project = await projects.CreateAsync(Guid.NewGuid(), "Nhạc không hỗ trợ");
        var sourcePath = Path.Combine(_root, "background.flac");
        await File.WriteAllBytesAsync(sourcePath, [1]);
        var service = new BackgroundMusicService(paths, projects, new FakeInspector(10));

        var exception = await Assert.ThrowsAsync<MediaInspectionException>(() =>
            service.ImportAsync(project, sourcePath));

        Assert.Equal("BACKGROUND_MUSIC_EXTENSION_UNSUPPORTED", exception.Code);
        Assert.Null(BackgroundMusicService.Find(project));
    }

    private sealed class FakeInspector(double durationSeconds) : IMediaInspector
    {
        public Task<MediaMetadata> InspectAsync(string filePath, CancellationToken cancellationToken) =>
            Task.FromResult(new MediaMetadata
            {
                DurationSeconds = durationSeconds,
                AudioCodec = "mp3",
                AudioTrackCount = 1,
                AudioSampleRate = 48_000,
                AudioChannels = 2,
                HasAudio = true,
                Container = "mp3",
            });
    }

    public void Dispose()
    {
        if (!Directory.Exists(_root)) return;
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }
        Directory.Delete(_root, recursive: true);
    }
}
