using System.Security.Cryptography;
using TOOL_VIETSUB_APP.Core;

namespace TOOL_VIETSUB_APP.Media;

public sealed class BackgroundMusicService
{
    public const string Role = "BACKGROUND_MUSIC";
    private const long MaximumFileSizeBytes = 10L * 1024 * 1024 * 1024;
    private static readonly HashSet<string> SupportedExtensions =
        new([".mp3", ".wav", ".m4a", ".aac"], StringComparer.OrdinalIgnoreCase);

    private readonly AppPaths _paths;
    private readonly ProjectWorkspaceService _projects;
    private readonly IMediaInspector _inspector;

    public BackgroundMusicService(
        AppPaths paths,
        ProjectWorkspaceService projects,
        IMediaInspector inspector)
    {
        _paths = paths;
        _projects = projects;
        _inspector = inspector;
    }

    public async Task<LocalMediaReference> ImportAsync(
        ProjectManifest project,
        string sourcePath,
        CancellationToken cancellationToken = default)
    {
        var fullSourcePath = Path.GetFullPath(sourcePath);
        var source = new FileInfo(fullSourcePath);
        if (!source.Exists)
        {
            throw new MediaInspectionException("BACKGROUND_MUSIC_NOT_FOUND", "Không tìm thấy file nhạc nền đã chọn.");
        }

        if (!SupportedExtensions.Contains(source.Extension))
        {
            throw new MediaInspectionException(
                "BACKGROUND_MUSIC_EXTENSION_UNSUPPORTED",
                "Nhạc nền chỉ hỗ trợ MP3, WAV, M4A và AAC.");
        }

        if (source.Length <= 0)
        {
            throw new MediaInspectionException("BACKGROUND_MUSIC_EMPTY", "File nhạc nền không có dữ liệu.");
        }

        if (source.Length > MaximumFileSizeBytes)
        {
            throw new MediaInspectionException(
                "BACKGROUND_MUSIC_TOO_LARGE",
                "File nhạc nền vượt giới hạn 10 GB.");
        }

        var metadata = await _inspector.InspectAsync(fullSourcePath, cancellationToken);
        if (!metadata.HasAudio || metadata.DurationSeconds <= 0)
        {
            throw new MediaInspectionException(
                "BACKGROUND_MUSIC_AUDIO_MISSING",
                "File đã chọn không chứa luồng âm thanh hợp lệ.");
        }

        var mediaId = Guid.NewGuid();
        var relativePath = Path.Combine(
            "music",
            $"background-{mediaId:N}{source.Extension.ToLowerInvariant()}");
        var destinationPath = _paths.GetProjectPath(project.ProjectId, relativePath);
        EnsureFreeDiskSpace(destinationPath, source.Length);
        var sha256 = await CopyAndHashAsync(fullSourcePath, destinationPath, cancellationToken);
        var destination = new FileInfo(destinationPath);
        var media = new LocalMediaReference
        {
            MediaId = mediaId,
            Role = Role,
            ImportMode = "COPY",
            OriginalPath = fullSourcePath,
            WorkspaceRelativePath = relativePath,
            FileName = source.Name,
            SizeBytes = destination.Length,
            Sha256 = sha256,
            SourceLastWriteAtUtc = destination.LastWriteTimeUtc,
            Metadata = metadata,
        };

        var previousTracks = project.AudioTracks
            .Where(item => string.Equals(item.Role, Role, StringComparison.Ordinal))
            .ToArray();
        var previousEnabled = project.Settings.BackgroundMusicEnabled;
        var previousTrimStart = project.Settings.BackgroundMusicTrimStartSeconds;
        project.AudioTracks.RemoveAll(item => string.Equals(item.Role, Role, StringComparison.Ordinal));
        project.AudioTracks.Add(media);
        project.Settings.BackgroundMusicEnabled = true;
        if (project.Settings.BackgroundMusicTrimStartSeconds >= metadata.DurationSeconds)
        {
            project.Settings.BackgroundMusicTrimStartSeconds = 0;
        }

        try
        {
            await _projects.SaveAsync(project, cancellationToken);
        }
        catch
        {
            project.AudioTracks.Remove(media);
            project.AudioTracks.AddRange(previousTracks);
            project.Settings.BackgroundMusicEnabled = previousEnabled;
            project.Settings.BackgroundMusicTrimStartSeconds = previousTrimStart;
            TryDelete(destinationPath);
            throw;
        }

        foreach (var previous in previousTracks)
        {
            TryDeleteWorkspaceCopy(project.ProjectId, previous);
        }

        return media;
    }

    public async Task RemoveAsync(
        ProjectManifest project,
        CancellationToken cancellationToken = default)
    {
        var previousTracks = project.AudioTracks
            .Where(item => string.Equals(item.Role, Role, StringComparison.Ordinal))
            .ToArray();
        var previousEnabled = project.Settings.BackgroundMusicEnabled;
        project.AudioTracks.RemoveAll(item => string.Equals(item.Role, Role, StringComparison.Ordinal));
        project.Settings.BackgroundMusicEnabled = false;

        try
        {
            await _projects.SaveAsync(project, cancellationToken);
        }
        catch
        {
            project.AudioTracks.AddRange(previousTracks);
            project.Settings.BackgroundMusicEnabled = previousEnabled;
            throw;
        }

        foreach (var previous in previousTracks)
        {
            TryDeleteWorkspaceCopy(project.ProjectId, previous);
        }
    }

    public static LocalMediaReference? Find(ProjectManifest project) =>
        project.AudioTracks.LastOrDefault(item =>
            string.Equals(item.Role, Role, StringComparison.Ordinal)
            && !string.IsNullOrWhiteSpace(item.WorkspaceRelativePath));

    private static async Task<string> CopyAndHashAsync(
        string sourcePath,
        string destinationPath,
        CancellationToken cancellationToken)
    {
        var partialPath = destinationPath + ".partial";
        Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
        TryDelete(partialPath);
        try
        {
            await using var input = new FileStream(
                sourcePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                1024 * 1024,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            await using var output = new FileStream(
                partialPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                1024 * 1024,
                FileOptions.Asynchronous | FileOptions.SequentialScan | FileOptions.WriteThrough);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[1024 * 1024];
            int read;
            while ((read = await input.ReadAsync(buffer, cancellationToken)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                hash.AppendData(buffer, 0, read);
            }

            await output.FlushAsync(cancellationToken);
            output.Flush(flushToDisk: true);
            output.Close();
            File.Move(partialPath, destinationPath);
            return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
        }
        catch
        {
            TryDelete(partialPath);
            throw;
        }
    }

    private void TryDeleteWorkspaceCopy(Guid projectId, LocalMediaReference media)
    {
        if (!string.Equals(media.ImportMode, "COPY", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(media.WorkspaceRelativePath))
        {
            return;
        }

        TryDelete(_paths.GetProjectPath(projectId, media.WorkspaceRelativePath));
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path);
        }
        catch (IOException)
        {
            // The manifest no longer references this file. A later workspace cleanup may remove it.
        }
        catch (UnauthorizedAccessException)
        {
            // Keep the project usable even if Windows temporarily locks the old media file.
        }
    }

    private static void EnsureFreeDiskSpace(string destinationPath, long requiredBytes)
    {
        var root = Path.GetPathRoot(Path.GetFullPath(destinationPath));
        if (string.IsNullOrWhiteSpace(root)) return;
        var drive = new DriveInfo(root);
        var reserve = Math.Max(256L * 1024 * 1024, requiredBytes / 20);
        if (drive.AvailableFreeSpace < requiredBytes + reserve)
        {
            throw new IOException("Không đủ dung lượng để sao chép nhạc nền vào project.");
        }
    }
}
