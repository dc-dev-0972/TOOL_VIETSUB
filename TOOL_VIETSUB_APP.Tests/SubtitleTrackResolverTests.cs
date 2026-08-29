using TOOL_VIETSUB_APP.Core;

namespace TOOL_VIETSUB_APP.Tests;

public sealed class SubtitleTrackResolverTests
{
    [Fact]
    public void Normalize_LegacyProject_SelectsNewestNonEmptyTrackWithoutDeletingOlderData()
    {
        var whisperCue = new SubtitleCue
        {
            OriginalText = "旧语音字幕",
            TranslatedText = "Phụ đề giọng nói cũ",
        };
        var ocrCue = new SubtitleCue
        {
            OriginalText = "新硬字幕",
        };
        var whisper = new SubtitleDocument
        {
            Source = "WHISPER_LOCAL",
            Cues = [whisperCue],
        };
        var ocr = new SubtitleDocument
        {
            Source = "PADDLE_OCR_LOCAL",
            Cues = [ocrCue],
        };
        var project = new ProjectManifest
        {
            SubtitleTracks = [whisper, ocr],
        };

        SubtitleTrackResolver.Normalize(project);

        Assert.Equal(ocr.TrackId, project.ActiveSubtitleTrackId);
        Assert.Equal("Phụ đề giọng nói cũ", whisper.Cues[0].TranslatedText);
        Assert.Equal("Giọng nói · Whisper", whisper.DisplayName);
        Assert.Equal("Phụ đề cứng · OCR", ocr.DisplayName);
    }

    [Fact]
    public void Normalize_MultiTrackProject_BindsCueAudioButQuarantinesUnboundTimeline()
    {
        var whisperCue = new SubtitleCue { OriginalText = "voice" };
        var ocrCue = new SubtitleCue { OriginalText = "ocr" };
        var whisper = new SubtitleDocument
        {
            Source = "WHISPER_LOCAL",
            Cues = [whisperCue],
        };
        var ocr = new SubtitleDocument
        {
            Source = "PADDLE_OCR_LOCAL",
            Cues = [ocrCue],
        };
        var cueAudio = new LocalMediaReference
        {
            Role = "VOICE_CUE",
            CueId = whisperCue.CueId,
        };
        var legacyTimeline = new LocalMediaReference
        {
            Role = VoiceTimelinePreviewState.TimelineRole,
        };
        var project = new ProjectManifest
        {
            SubtitleTracks = [whisper, ocr],
            AudioTracks = [cueAudio, legacyTimeline],
        };

        SubtitleTrackResolver.Normalize(project);

        Assert.Equal(whisper.TrackId, cueAudio.SourceSubtitleTrackId);
        Assert.Equal(whisper.Revision, cueAudio.SourceSubtitleTrackRevision);
        Assert.Equal(SubtitleArtifactStatuses.Ready, cueAudio.ArtifactStatus);
        Assert.Null(legacyTimeline.SourceSubtitleTrackId);
        Assert.True(legacyTimeline.IsStale);
        Assert.Equal(SubtitleArtifactStatuses.LegacyUnbound, legacyTimeline.ArtifactStatus);
    }

    [Fact]
    public void ResolveJobTrack_PinsTrackAndRejectsChangedRevision()
    {
        var track = new SubtitleDocument
        {
            Source = "PADDLE_OCR_LOCAL",
            Revision = 3,
            Cues = [new SubtitleCue { OriginalText = "字幕" }],
        };
        var project = new ProjectManifest
        {
            ActiveSubtitleTrackId = track.TrackId,
            SubtitleTracks = [track],
        };
        var job = new LocalJob();

        var resolved = SubtitleTrackResolver.ResolveJobTrack(project, job, "missing");

        Assert.Same(track, resolved);
        Assert.Equal(track.TrackId, job.InputSubtitleTrackId);
        Assert.Equal(3, job.InputSubtitleTrackRevision);

        track.Revision = 4;
        var exception = Assert.Throws<InvalidOperationException>(() =>
            SubtitleTrackResolver.ResolveJobTrack(project, job, "missing"));
        Assert.Contains("đã thay đổi", exception.Message);
    }

    [Fact]
    public void Activate_ChangesOnlySelectionAndPreservesBothTracks()
    {
        var whisper = new SubtitleDocument
        {
            Source = "WHISPER_LOCAL",
            Cues = [new SubtitleCue { OriginalText = "voice", TranslatedText = "giọng" }],
        };
        var ocr = new SubtitleDocument
        {
            Source = "PADDLE_OCR_LOCAL",
            Cues = [new SubtitleCue { OriginalText = "ocr" }],
        };
        var project = new ProjectManifest
        {
            ActiveSubtitleTrackId = ocr.TrackId,
            SubtitleTracks = [whisper, ocr],
        };

        SubtitleTrackResolver.Activate(project, whisper.TrackId);

        Assert.Equal(whisper.TrackId, project.ActiveSubtitleTrackId);
        Assert.Equal(2, project.SubtitleTracks.Count);
        Assert.Equal("giọng", whisper.Cues[0].TranslatedText);
        Assert.Equal("ocr", ocr.Cues[0].OriginalText);
    }

    [Fact]
    public void Normalize_PinsLegacyInterruptedTranslationToMostRecentRecognitionTrack()
    {
        var whisper = new SubtitleDocument
        {
            Source = "WHISPER_LOCAL",
            Cues = [new SubtitleCue { OriginalText = "voice" }],
        };
        var ocr = new SubtitleDocument
        {
            Source = "PADDLE_OCR_LOCAL",
            Revision = 2,
            Cues = [new SubtitleCue { OriginalText = "ocr" }],
        };
        var startedAt = DateTime.UtcNow.AddHours(-2);
        var whisperJob = new LocalJob
        {
            JobType = "TRANSCRIBE_LOCAL",
            Status = LocalJobStatus.Completed,
            CreatedAtUtc = startedAt,
            UpdatedAtUtc = startedAt.AddMinutes(10),
        };
        var ocrJob = new LocalJob
        {
            JobType = "OCR_LOCAL",
            Status = LocalJobStatus.Completed,
            CreatedAtUtc = startedAt.AddMinutes(20),
            UpdatedAtUtc = startedAt.AddMinutes(30),
        };
        var translationJob = new LocalJob
        {
            JobType = "TRANSLATE_CLOUD",
            Status = LocalJobStatus.Interrupted,
            CreatedAtUtc = startedAt.AddMinutes(40),
            UpdatedAtUtc = startedAt.AddMinutes(45),
        };
        var project = new ProjectManifest
        {
            SubtitleTracks = [whisper, ocr],
            Jobs = [whisperJob, ocrJob, translationJob],
        };

        SubtitleTrackResolver.Normalize(project);

        Assert.Equal(ocr.TrackId, translationJob.InputSubtitleTrackId);
        Assert.Equal(ocr.Revision, translationJob.InputSubtitleTrackRevision);
    }
}

public sealed class SubtitleTrackPersistenceTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "TOOL_VIETSUB_TESTS",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task SaveAndOpen_PreservesActiveTrackRevisionAndDisplayName()
    {
        var paths = new AppPaths(_root);
        var workspace = new ProjectWorkspaceService(paths);
        var project = await workspace.CreateAsync(Guid.NewGuid(), "Track persistence");
        var whisper = new SubtitleDocument
        {
            Source = "WHISPER_LOCAL",
            DisplayName = "Giọng nói tùy chỉnh",
            Revision = 2,
            Cues = [new SubtitleCue { OriginalText = "one", TranslatedText = "một" }],
        };
        var ocr = new SubtitleDocument
        {
            Source = "PADDLE_OCR_LOCAL",
            Revision = 4,
            Cues = [new SubtitleCue { OriginalText = "二" }],
        };
        project.SubtitleTracks.AddRange([whisper, ocr]);
        project.ActiveSubtitleTrackId = whisper.TrackId;

        await workspace.SaveAsync(project);
        var reopened = await new ProjectWorkspaceService(paths).OpenAsync(project.ProjectId);

        Assert.Equal(whisper.TrackId, reopened.ActiveSubtitleTrackId);
        var reopenedWhisper = Assert.Single(reopened.SubtitleTracks, track => track.TrackId == whisper.TrackId);
        Assert.Equal(2, reopenedWhisper.Revision);
        Assert.Equal("Giọng nói tùy chỉnh", reopenedWhisper.DisplayName);
        Assert.Equal("một", Assert.Single(reopenedWhisper.Cues).TranslatedText);
        Assert.Equal(4, Assert.Single(reopened.SubtitleTracks, track => track.TrackId == ocr.TrackId).Revision);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }
}
