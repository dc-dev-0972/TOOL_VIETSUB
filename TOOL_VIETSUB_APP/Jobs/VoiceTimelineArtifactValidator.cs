using System.Security.Cryptography;
using TOOL_VIETSUB_APP.Core;

namespace TOOL_VIETSUB_APP.Jobs;

internal static class VoiceTimelineArtifactValidator
{
    public static async Task<LocalMediaReference?> FindReusableAsync(
        AppPaths paths,
        ProjectManifest project,
        SubtitleDocument track,
        CancellationToken cancellationToken)
    {
        foreach (var timeline in project.AudioTracks
            .Where(item => item.Role == VoiceTimelinePreviewState.TimelineRole
                && SubtitleTrackResolver.ArtifactMatches(item, track)
                && string.Equals(
                    item.ArtifactStatus,
                    SubtitleArtifactStatuses.Ready,
                    StringComparison.OrdinalIgnoreCase))
            .Reverse())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(timeline.WorkspaceRelativePath)
                || timeline.SizeBytes <= 0
                || string.IsNullOrWhiteSpace(timeline.Sha256))
            {
                continue;
            }

            var timelinePath = paths.GetProjectPath(
                project.ProjectId,
                timeline.WorkspaceRelativePath);
            try
            {
                var file = new FileInfo(timelinePath);
                if (!file.Exists || file.Length != timeline.SizeBytes)
                {
                    continue;
                }

                await using var stream = new FileStream(
                    timelinePath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete,
                    64 * 1024,
                    FileOptions.Asynchronous | FileOptions.SequentialScan);
                var hash = Convert.ToHexString(
                        await SHA256.HashDataAsync(stream, cancellationToken))
                    .ToLowerInvariant();
                if (!string.Equals(hash, timeline.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var wave = WaveFileMetadata.Read(timelinePath);
                var expectedDuration = project.SourceVideo?.Metadata.DurationSeconds ?? 0;
                if (wave.DurationSeconds <= 0
                    || (expectedDuration > 0
                        && Math.Abs(wave.DurationSeconds - expectedDuration) > 2))
                {
                    continue;
                }

                return timeline;
            }
            catch (Exception exception) when (
                exception is IOException
                    or UnauthorizedAccessException
                    or LocalJobException
                    or EndOfStreamException)
            {
                // A stale/corrupt candidate is not reusable; try an older one.
            }
        }

        return null;
    }
}
