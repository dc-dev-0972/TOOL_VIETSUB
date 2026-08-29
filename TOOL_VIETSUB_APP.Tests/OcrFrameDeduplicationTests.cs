using OpenCvSharp;
using TOOL_VIETSUB_APP.Core;
using TOOL_VIETSUB_APP.Jobs;

namespace TOOL_VIETSUB_APP.Tests;

public sealed class OcrFrameDeduplicationTests
{
    [Theory]
    [InlineData(500, 20 * 60, 500)]
    [InlineData(500, 60 * 60, 1000)]
    [InlineData(1500, 60 * 60, 1500)]
    [InlineData(50, 60 * 60, 1000)]
    public void EffectiveInterval_UsesLongFormFloor(
        int configured,
        double durationSeconds,
        int expected)
    {
        Assert.Equal(
            expected,
            OcrJobExecutor.ResolveEffectiveSampleInterval(configured, durationSeconds));
    }

    [Theory]
    [InlineData(1000, 1)]
    [InlineData(500, 3)]
    [InlineData(200, 9)]
    public void MaximumReuseFrames_ForcesOcrAtLeastEveryTwoSeconds(
        int intervalMilliseconds,
        int expected)
    {
        Assert.Equal(expected, OcrJobExecutor.ResolveMaximumReuseFrames(intervalMilliseconds));
    }

    [Fact]
    public void BalancedProfile_ScansFrequentlyButRefreshesPaddleEveryEightSeconds()
    {
        var job = new LocalJob();
        OcrProcessingProfiles.WriteJobParameters(job.Parameters, OcrProcessingProfiles.Balanced);

        var options = OcrProcessingProfiles.ResolveForJob(
            job,
            new ProjectSettings { OcrProcessingProfile = OcrProcessingProfiles.Fast },
            durationSeconds: 60 * 60);

        Assert.Equal(OcrProcessingProfiles.Balanced, options.Profile);
        Assert.Equal(250, options.SampleIntervalMilliseconds);
        Assert.Equal(8000, options.SafetyRefreshMilliseconds);
        Assert.Equal(31, options.MaximumReuseFrames);
        Assert.Equal(0.015, options.ChangeThresholdRatio, 6);
        Assert.True(options.ChangeDriven);
    }

    [Fact]
    public void LegacyJob_PreservesLongVideoCompatibilitySettings()
    {
        var options = OcrProcessingProfiles.ResolveForJob(
            new LocalJob(),
            new ProjectSettings
            {
                OcrSampleIntervalMilliseconds = 500,
                OcrProcessingProfile = OcrProcessingProfiles.Balanced,
            },
            durationSeconds: 60 * 60);

        Assert.Equal("LEGACY", options.Profile);
        Assert.Equal(1000, options.SampleIntervalMilliseconds);
        Assert.Equal(1, options.MaximumReuseFrames);
        Assert.False(options.ChangeDriven);
    }

    [Fact]
    public void OcrRegion_LegacyProjectMigratesFromCropTop()
    {
        var region = OcrRegionResolver.Normalize(null, 0.72);

        Assert.Equal(0, region.X);
        Assert.Equal(0.72, region.Y, 6);
        Assert.Equal(1, region.Width);
        Assert.Equal(0.28, region.Height, 6);
    }

    [Fact]
    public void OcrRegion_JobSnapshotDoesNotChangeWithProjectSettings()
    {
        var job = new LocalJob();
        OcrRegionResolver.WriteJobParameters(job.Parameters, new OcrRegionSettings
        {
            X = 0.08,
            Y = 0.66,
            Width = 0.84,
            Height = 0.18,
        });
        var settings = new ProjectSettings
        {
            OcrRegion = new OcrRegionSettings { X = 0, Y = 0.4, Width = 1, Height = 0.6 },
        };

        var resolved = OcrRegionResolver.ResolveForJob(job, settings);

        Assert.Equal(0.08, resolved.X, 6);
        Assert.Equal(0.66, resolved.Y, 6);
        Assert.Equal(0.84, resolved.Width, 6);
        Assert.Equal(0.18, resolved.Height, 6);
    }

    [Fact]
    public void OcrRegion_LegacyJobKeepsLegacyCropWhenProjectRegionChanges()
    {
        var settings = new ProjectSettings
        {
            OcrCropTopRatio = 0.6,
            OcrRegion = new OcrRegionSettings { X = 0.1, Y = 0.7, Width = 0.8, Height = 0.2 },
        };

        var resolved = OcrRegionResolver.ResolveForJob(new LocalJob(), settings);

        Assert.Equal(0, resolved.X);
        Assert.Equal(0.6, resolved.Y, 6);
        Assert.Equal(1, resolved.Width);
        Assert.Equal(0.4, resolved.Height, 6);
    }

    [Fact]
    public void VideoFilter_CropsSelectedRegionBeforeScaling()
    {
        var filter = OcrJobExecutor.BuildVideoFilter(2, new OcrRegionSettings
        {
            X = 0.05,
            Y = 0.7,
            Width = 0.9,
            Height = 0.2,
        });

        Assert.Equal(
            "fps=2,crop=iw*0.9:ih*0.2:iw*0.05:ih*0.7,scale='min(1280,iw)':-2",
            filter);
    }

    [Fact]
    public void RawVideoPlan_UsesFixedEvenDimensionsForFrameBoundaries()
    {
        var plan = OcrJobExecutor.BuildRawVideoPlan(
            4,
            new OcrRegionSettings
            {
                X = 0,
                Y = 0.8146210596914822,
                Width = 1,
                Height = 0.10954617680038563,
            },
            new MediaMetadata { Width = 480, Height = 852 },
            maximumInputWidth: 1080);

        Assert.NotNull(plan);
        Assert.Equal(480, plan.Width);
        Assert.Equal(92, plan.Height);
        Assert.Equal(
            "fps=4,crop=480:92:0:694,scale=480:92:flags=fast_bilinear,format=bgr24",
            plan.Filter);
    }

    [Fact]
    public void RawVideoPlan_UsesDisplayDimensionsForQuarterTurnVideo()
    {
        var plan = OcrJobExecutor.BuildRawVideoPlan(
            2,
            new OcrRegionSettings { X = 0, Y = 0.75, Width = 1, Height = 0.25 },
            new MediaMetadata
            {
                Width = 1920,
                Height = 1080,
                RotationDegrees = 90,
            },
            maximumInputWidth: 960);

        Assert.NotNull(plan);
        Assert.Equal(960, plan.Width);
        Assert.Equal(426, plan.Height);
        Assert.Contains("crop=1080:480:0:1440", plan.Filter);
    }

    [Fact]
    public void RawFrameArguments_AvoidJpegEncoding()
    {
        var arguments = TOOL_VIETSUB_APP.Media.FfmpegOcrFrameReader.BuildRawArguments(
            "video.mp4",
            "fps=4,format=bgr24",
            startSeconds: 12.5);

        Assert.Contains("rawvideo", arguments);
        Assert.Contains("bgr24", arguments);
        Assert.DoesNotContain("mjpeg", arguments);
        Assert.DoesNotContain("image2pipe", arguments);
    }

    [Fact]
    public void ProgressMessage_UsesWholeVideoProgressAndReportsEta()
    {
        var message = OcrJobExecutor.BuildProgressMessage(
            absoluteProcessedFrames: 720,
            totalEstimatedFrames: 2944,
            attemptProcessedFrames: 360,
            recognizedFrames: 220,
            reusedFrames: 140,
            elapsed: TimeSpan.FromMinutes(3));

        Assert.Contains("720/2", message);
        Assert.Contains("frame/s", message);
        Assert.Contains("còn ~19 phút", message);
    }

    [Fact]
    public void NearDuplicate_IdenticalFrames_ReturnsTrue()
    {
        using var first = new Mat(new OpenCvSharp.Size(640, 180), MatType.CV_8UC3, Scalar.Black);
        Cv2.PutText(first, "HELLO", new Point(180, 110), HersheyFonts.HersheySimplex, 1.5, Scalar.White, 3);
        using var second = first.Clone();
        using var firstSignature = OcrJobExecutor.BuildFrameSignature(first);
        using var secondSignature = OcrJobExecutor.BuildFrameSignature(second);

        Assert.True(OcrJobExecutor.IsNearDuplicate(firstSignature, secondSignature));
    }

    [Fact]
    public void NearDuplicate_DifferentSubtitle_ReturnsFalse()
    {
        using var first = new Mat(new OpenCvSharp.Size(640, 180), MatType.CV_8UC3, Scalar.Black);
        using var second = new Mat(new OpenCvSharp.Size(640, 180), MatType.CV_8UC3, Scalar.Black);
        Cv2.PutText(first, "HELLO", new Point(100, 110), HersheyFonts.HersheySimplex, 1.5, Scalar.White, 3);
        Cv2.PutText(second, "GOODBYE", new Point(100, 110), HersheyFonts.HersheySimplex, 1.5, Scalar.White, 3);
        using var firstSignature = OcrJobExecutor.BuildFrameSignature(first);
        using var secondSignature = OcrJobExecutor.BuildFrameSignature(second);

        Assert.False(OcrJobExecutor.IsNearDuplicate(firstSignature, secondSignature));
    }

    [Fact]
    public void NearDuplicate_MovingDarkBackgroundWithStableWhiteSubtitle_ReturnsTrue()
    {
        using var first = new Mat(new OpenCvSharp.Size(640, 240), MatType.CV_8UC3, new Scalar(25, 35, 45));
        using var second = new Mat(new OpenCvSharp.Size(640, 240), MatType.CV_8UC3, new Scalar(70, 55, 35));
        Cv2.PutText(first, "SAME SUBTITLE", new Point(120, 145), HersheyFonts.HersheySimplex, 1.2, Scalar.White, 3);
        Cv2.PutText(second, "SAME SUBTITLE", new Point(120, 145), HersheyFonts.HersheySimplex, 1.2, Scalar.White, 3);
        using var firstSignature = OcrJobExecutor.BuildFrameSignature(first);
        using var secondSignature = OcrJobExecutor.BuildFrameSignature(second);

        Assert.True(OcrJobExecutor.IsNearDuplicate(firstSignature, secondSignature));
    }

    [Fact]
    public void SubtitleLineSegmenter_CropsOneCleanHorizontalLine()
    {
        using var image = new Mat(new OpenCvSharp.Size(640, 160), MatType.CV_8UC3, Scalar.Black);
        Cv2.PutText(
            image,
            "HELLO SUBVID",
            new Point(120, 105),
            HersheyFonts.HersheyDuplex,
            1.5,
            Scalar.White,
            3,
            LineTypes.AntiAlias);

        Assert.True(TOOL_VIETSUB_APP.LocalAi.OcrSubtitleLineSegmenter.TrySegment(image, out var lines));
        try
        {
            var line = Assert.Single(lines);
            Assert.True(line.Width < image.Width);
            Assert.True(line.Height < image.Height);
            Assert.True(line.Width > line.Height * 2);
        }
        finally
        {
            foreach (var line in lines) line.Dispose();
        }
    }

    [Fact]
    public void SubtitleLineSegmenter_RejectsBrightBackgroundWithoutGlyphContrast()
    {
        using var image = new Mat(
            new OpenCvSharp.Size(640, 160),
            MatType.CV_8UC3,
            new Scalar(230, 230, 230));

        Assert.False(TOOL_VIETSUB_APP.LocalAi.OcrSubtitleLineSegmenter.TrySegment(image, out var lines));
        Assert.Empty(lines);
    }

    [Fact]
    public void ChangeTracker_RecognizesOnlyAfterTemporalStateIsStable()
    {
        using var first = new Mat(new OpenCvSharp.Size(320, 96), MatType.CV_8UC1, Scalar.Black);
        using var second = new Mat(new OpenCvSharp.Size(320, 96), MatType.CV_8UC1, Scalar.Black);
        Cv2.Rectangle(first, new Rect(80, 40, 80, 20), Scalar.White, -1);
        Cv2.Rectangle(second, new Rect(170, 40, 80, 20), Scalar.White, -1);
        using var tracker = new OcrFrameChangeTracker(31, 0.015);

        Assert.Equal(OcrFrameDecisionKind.Hold, tracker.Analyze(first, 0).Kind);
        var initial = tracker.Analyze(first, 250);
        Assert.Equal(OcrFrameDecisionKind.Recognize, initial.Kind);
        Assert.Equal(0, initial.TimestampMilliseconds);
        Assert.Equal(OcrFrameDecisionKind.Reuse, tracker.Analyze(first, 500).Kind);
        Assert.Equal(OcrFrameDecisionKind.Hold, tracker.Analyze(second, 750).Kind);
        var changed = tracker.Analyze(second, 1000);
        Assert.Equal(OcrFrameDecisionKind.Recognize, changed.Kind);
        Assert.Equal(750, changed.TimestampMilliseconds);
    }

    [Fact]
    public void ChangeTracker_PerformsPeriodicSafetyRecognition()
    {
        using var signature = new Mat(
            new OpenCvSharp.Size(320, 96),
            MatType.CV_8UC1,
            Scalar.Black);
        Cv2.Rectangle(signature, new Rect(80, 40, 80, 20), Scalar.White, -1);
        using var tracker = new OcrFrameChangeTracker(2, 0.015);

        Assert.Equal(OcrFrameDecisionKind.Hold, tracker.Analyze(signature, 0).Kind);
        Assert.Equal(OcrFrameDecisionKind.Recognize, tracker.Analyze(signature, 250).Kind);
        Assert.Equal(OcrFrameDecisionKind.Reuse, tracker.Analyze(signature, 500).Kind);
        Assert.Equal(OcrFrameDecisionKind.Reuse, tracker.Analyze(signature, 750).Kind);
        Assert.Equal(OcrFrameDecisionKind.Recognize, tracker.Analyze(signature, 1000).Kind);
    }


    [Fact]
    public void JpegParser_HandlesMarkersSplitAcrossBuffers()
    {
        var parser = new TOOL_VIETSUB_APP.Media.JpegFrameParser(1024);

        Assert.Empty(parser.Append([0x00, 0xFF]));
        Assert.Empty(parser.Append([0xD8, 0x01, 0x02, 0xFF]));
        var frames = parser.Append([0xD9, 0xFF, 0xD8, 0x03, 0xFF, 0xD9]);

        Assert.Equal(2, frames.Count);
        Assert.Equal([0xFF, 0xD8, 0x01, 0x02, 0xFF, 0xD9], frames[0]);
        Assert.Equal([0xFF, 0xD8, 0x03, 0xFF, 0xD9], frames[1]);
    }
}
