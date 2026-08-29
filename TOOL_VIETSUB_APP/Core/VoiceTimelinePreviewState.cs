namespace TOOL_VIETSUB_APP.Core;

public static class VoiceTimelinePreviewState
{
    public const string TimelineRole = "VOICE_TIMELINE";

    public static void MarkStale(ProjectManifest project)
    {
        foreach (var timeline in project.AudioTracks.Where(item =>
            item.Role == TimelineRole))
        {
            timeline.IsStale = true;
            timeline.ArtifactStatus = SubtitleArtifactStatuses.Stale;
        }
    }

    public static void MarkStale(ProjectManifest project, Guid subtitleTrackId)
    {
        foreach (var timeline in project.AudioTracks.Where(item =>
            item.Role == TimelineRole && item.SourceSubtitleTrackId == subtitleTrackId))
        {
            timeline.IsStale = true;
            timeline.ArtifactStatus = SubtitleArtifactStatuses.Stale;
        }
    }
}
