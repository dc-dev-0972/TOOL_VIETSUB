using System.Security.Cryptography;
using System.Text;
using TOOL_VIETSUB_APP.Core;
using TOOL_VIETSUB_APP.Jobs;

namespace TOOL_VIETSUB_APP.Tests;

public sealed class VoiceTimelineArtifactValidatorTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "TOOL_VIETSUB_TIMELINE_VALIDATOR_TEST",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task FindReusableAsync_RequiresMatchingReadyAndIntactWave()
    {
        var paths = new AppPaths(_root);
        var workspace = new ProjectWorkspaceService(paths);
        var project = await workspace.CreateAsync(Guid.NewGuid(), "Reusable voice timeline");
        project.SourceVideo = new LocalMediaReference
        {
            Metadata = new MediaMetadata { DurationSeconds = 1 },
        };
        var track = new SubtitleDocument();
        project.SubtitleTracks.Add(track);
        project.ActiveSubtitleTrackId = track.TrackId;
        var bytes = CreateWave(48_000, 1_000, channels: 2);
        var relativePath = Path.Combine("voice", "ready.wav");
        var path = paths.GetProjectPath(project.ProjectId, relativePath);
        await File.WriteAllBytesAsync(path, bytes);
        var timeline = new LocalMediaReference
        {
            Role = VoiceTimelinePreviewState.TimelineRole,
            WorkspaceRelativePath = relativePath,
            SizeBytes = bytes.Length,
            Sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
            SourceSubtitleTrackId = track.TrackId,
            SourceSubtitleTrackRevision = track.Revision,
            ArtifactStatus = SubtitleArtifactStatuses.Ready,
            Metadata = new MediaMetadata { DurationSeconds = 1, HasAudio = true },
        };
        project.AudioTracks.Add(timeline);

        var reusable = await VoiceTimelineArtifactValidator.FindReusableAsync(
            paths,
            project,
            track,
            CancellationToken.None);

        Assert.Same(timeline, reusable);

        timeline.IsStale = true;
        timeline.ArtifactStatus = SubtitleArtifactStatuses.Stale;
        Assert.Null(await VoiceTimelineArtifactValidator.FindReusableAsync(
            paths,
            project,
            track,
            CancellationToken.None));
    }

    [Fact]
    public async Task FindReusableAsync_WhenFileHashChanged_DoesNotReuseTimeline()
    {
        var paths = new AppPaths(_root);
        var workspace = new ProjectWorkspaceService(paths);
        var project = await workspace.CreateAsync(Guid.NewGuid(), "Changed voice timeline");
        project.SourceVideo = new LocalMediaReference
        {
            Metadata = new MediaMetadata { DurationSeconds = 1 },
        };
        var track = new SubtitleDocument();
        project.SubtitleTracks.Add(track);
        var original = CreateWave(48_000, 1_000, channels: 2);
        var relativePath = Path.Combine("voice", "changed.wav");
        var path = paths.GetProjectPath(project.ProjectId, relativePath);
        await File.WriteAllBytesAsync(path, original);
        project.AudioTracks.Add(new LocalMediaReference
        {
            Role = VoiceTimelinePreviewState.TimelineRole,
            WorkspaceRelativePath = relativePath,
            SizeBytes = original.Length,
            Sha256 = Convert.ToHexString(SHA256.HashData(original)).ToLowerInvariant(),
            SourceSubtitleTrackId = track.TrackId,
            SourceSubtitleTrackRevision = track.Revision,
            ArtifactStatus = SubtitleArtifactStatuses.Ready,
        });
        var changed = original.ToArray();
        changed[^1] = 1;
        await File.WriteAllBytesAsync(path, changed);

        Assert.Null(await VoiceTimelineArtifactValidator.FindReusableAsync(
            paths,
            project,
            track,
            CancellationToken.None));
    }

    private static byte[] CreateWave(int sampleRate, int durationMilliseconds, short channels)
    {
        var sampleCount = sampleRate * durationMilliseconds / 1_000;
        var dataSize = sampleCount * sizeof(short) * channels;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
        writer.Write("RIFF"u8);
        writer.Write(36 + dataSize);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write(channels);
        writer.Write(sampleRate);
        writer.Write(sampleRate * sizeof(short) * channels);
        writer.Write((short)(sizeof(short) * channels));
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(dataSize);
        for (var index = 0; index < sampleCount * channels; index++)
        {
            writer.Write((short)0);
        }
        writer.Flush();
        return stream.ToArray();
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
