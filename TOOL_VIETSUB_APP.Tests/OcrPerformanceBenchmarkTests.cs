using System.Security.Cryptography;
using TOOL_VIETSUB_APP.Core;
using TOOL_VIETSUB_APP.Jobs;
using TOOL_VIETSUB_APP.Media;
using TOOL_VIETSUB_APP.LocalAi;
using OpenCvSharp;
using Xunit.Abstractions;

namespace TOOL_VIETSUB_APP.Tests;

public sealed class OcrPerformanceBenchmarkTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "TOOL_VIETSUB_OCR_BENCHMARK",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task SelectedVideo_ReportsChangeDrivenPerformance()
    {
        var videoPath = Environment.GetEnvironmentVariable("TOOL_VIETSUB_OCR_BENCHMARK_VIDEO");
        var ffmpegPath = Environment.GetEnvironmentVariable("TOOL_VIETSUB_FFMPEG_PATH");
        var ffprobePath = Environment.GetEnvironmentVariable("TOOL_VIETSUB_FFPROBE_PATH");
        if (string.IsNullOrWhiteSpace(videoPath)
            || string.IsNullOrWhiteSpace(ffmpegPath)
            || string.IsNullOrWhiteSpace(ffprobePath))
        {
            return;
        }

        Directory.CreateDirectory(_root);
        var paths = new AppPaths(Path.Combine(_root, "app"));
        var workspace = new ProjectWorkspaceService(paths);
        var inspector = new FfprobeMediaInspector(paths);
        var metadata = await inspector.InspectAsync(videoPath, CancellationToken.None);
        var file = new FileInfo(videoPath);
        await using var sourceStream = file.OpenRead();
        var sha256 = Convert.ToHexString(await SHA256.HashDataAsync(sourceStream))
            .ToLowerInvariant();
        var project = await workspace.CreateAsync(Guid.NewGuid(), "OCR benchmark");
        project.SourceLanguageCode = "zh";
        project.Settings.OcrLanguageCode = "zh";
        project.Settings.OcrProcessingProfile = OcrProcessingProfiles.Balanced;
        project.Settings.OcrRegion = new OcrRegionSettings
        {
            X = 0,
            Y = 0.8146210596914822,
            Width = 1,
            Height = 0.10954617680038563,
        };
        project.SourceVideo = new LocalMediaReference
        {
            OriginalPath = file.FullName,
            FileName = file.Name,
            ImportMode = "LINK",
            SizeBytes = file.Length,
            Sha256 = sha256,
            Metadata = metadata,
        };
        await workspace.SaveAsync(project);

        var job = new LocalJob
        {
            AttemptCount = 1,
            Steps =
            [
                new LocalJobStep { Code = "OCR_EXTRACT_FRAMES" },
                new LocalJobStep { Code = "OCR_RECOGNIZE" },
            ],
        };
        OcrRegionResolver.WriteJobParameters(job.Parameters, project.Settings.OcrRegion);
        OcrProcessingProfiles.WriteJobParameters(
            job.Parameters,
            project.Settings.OcrProcessingProfile);

        await new OcrJobExecutor(
                paths,
                workspace,
                project,
                ffmpegPath,
                languageCode: "zh")
            .ExecuteAsync(job, _ => ValueTask.CompletedTask, CancellationToken.None);

        var metrics = Assert.IsType<RecognitionJobMetrics>(job.RecognitionMetrics);
        output.WriteLine(
            "Duration={0:0.0}s Elapsed={1:0.0}s Frames={2} OCR={3} Reused={4} AvgOCR={5:0.0}ms Direct={6} Full={7} Cues={8}",
            metrics.MediaDurationSeconds,
            metrics.ElapsedSeconds,
            metrics.ProcessedFrames,
            metrics.RecognizedFrames,
            metrics.ReusedFrames,
            metrics.AverageOcrMilliseconds,
            metrics.DirectRecognitionFrames,
            metrics.FullDetectionFrames,
            project.SubtitleTracks.SelectMany(track => track.Cues).Count());
        foreach (var cue in project.SubtitleTracks.SelectMany(track => track.Cues).Take(30))
        {
            output.WriteLine(
                "{0:0.00}-{1:0.00}: {2}",
                cue.StartMilliseconds / 1000d,
                cue.EndMilliseconds / 1000d,
                cue.OriginalText.Replace('\n', ' '));
        }
        Assert.True(metrics.ProcessedFrames > 0);
        Assert.True(metrics.RecognizedFrames < metrics.ProcessedFrames);
    }

    [Fact]
    public async Task SelectedFrame_ReportsDirectRecognitionPath()
    {
        var framePath = Environment.GetEnvironmentVariable("TOOL_VIETSUB_OCR_BENCHMARK_FRAME");
        if (string.IsNullOrWhiteSpace(framePath))
        {
            return;
        }

        using var image = Cv2.ImRead(framePath, ImreadModes.Color);
        using (var mask = OcrSubtitleLineSegmenter.BuildGlyphMask(image))
        {
            var maskPath = framePath + ".mask.png";
            Cv2.ImWrite(maskPath, mask);
            var rowCounts = Enumerable.Range(0, mask.Rows)
                .Select(row => Cv2.CountNonZero(mask.Row(row)))
                .ToArray();
            output.WriteLine(
                "Mask={0} NonZero={1} ActiveRows={2}",
                maskPath,
                Cv2.CountNonZero(mask),
                string.Join(",", rowCounts
                    .Select((count, row) => (count, row))
                    .Where(item => item.count >= 3)
                    .Select(item => $"{item.row}:{item.count}")));
        }
        var segmented = OcrSubtitleLineSegmenter.TrySegment(image, out var crops);
        try
        {
            output.WriteLine(
                "Segmented={0} Lines={1} Shapes={2}",
                segmented,
                crops.Count,
                string.Join(",", crops.Select(crop => $"{crop.Width}x{crop.Height}")));
            for (var index = 0; index < crops.Count; index++)
            {
                Cv2.ImWrite($"{framePath}.line-{index}.png", crops[index]);
            }
        }
        finally
        {
            foreach (var crop in crops) crop.Dispose();
        }

        using var recognizer = new PaddleLocalOcrRecognizer("zh");
        var started = DateTime.UtcNow;
        var lines = await recognizer.RecognizeAsync(image, CancellationToken.None);
        var elapsed = DateTime.UtcNow - started;
        var diagnostics = recognizer.GetDiagnostics();
        output.WriteLine(
            "Elapsed={0:0.0}ms Direct={1} Full={2} Text={3}",
            elapsed.TotalMilliseconds,
            diagnostics.DirectRecognitionFrames,
            diagnostics.FullDetectionFrames,
            string.Join(" | ", lines.Select(line => $"{line.Text} ({line.Confidence:0.00})")));
        Assert.NotEmpty(lines);
    }

    [Fact]
    public async Task SelectedVideo_ReportsTemporalSignatureDistribution()
    {
        var videoPath = Environment.GetEnvironmentVariable("TOOL_VIETSUB_OCR_BENCHMARK_VIDEO");
        var ffmpegPath = Environment.GetEnvironmentVariable("TOOL_VIETSUB_FFMPEG_PATH");
        var ffprobePath = Environment.GetEnvironmentVariable("TOOL_VIETSUB_FFPROBE_PATH");
        if (string.IsNullOrWhiteSpace(videoPath)
            || string.IsNullOrWhiteSpace(ffmpegPath)
            || string.IsNullOrWhiteSpace(ffprobePath))
        {
            return;
        }

        Directory.CreateDirectory(_root);
        var paths = new AppPaths(Path.Combine(_root, "signature-app"));
        var metadata = await new FfprobeMediaInspector(paths)
            .InspectAsync(videoPath, CancellationToken.None);
        var region = new OcrRegionSettings
        {
            X = 0,
            Y = 0.8146210596914822,
            Width = 1,
            Height = 0.10954617680038563,
        };
        var plan = Assert.IsType<OcrRawVideoPlan>(OcrJobExecutor.BuildRawVideoPlan(
            4,
            region,
            metadata,
            1080));
        var reader = new FfmpegOcrFrameReader();
        Mat? previousRaw = null;
        Mat? previousStable = null;
        var samples = new List<(double Seconds, double Ratio, int Pixels)>();
        var index = 0;
        try
        {
            await foreach (var pixels in reader.ReadRawAsync(
                ffmpegPath,
                videoPath,
                plan.Filter,
                plan.Width,
                plan.Height,
                0,
                CancellationToken.None))
            {
                using var image = Mat.FromPixelData(
                    plan.Height,
                    plan.Width,
                    MatType.CV_8UC3,
                    pixels);
                using var raw = OcrJobExecutor.BuildFrameSignature(image);
                if (previousRaw is not null)
                {
                    using var stable = OcrFrameChangeTracker.BuildTemporallyStableSignature(
                        previousRaw,
                        raw);
                    if (previousStable is not null)
                    {
                        samples.Add((
                            index / 4d,
                            OcrJobExecutor.CalculateSignatureDifferenceRatio(previousStable, stable),
                            Cv2.CountNonZero(stable)));
                    }
                    previousStable?.Dispose();
                    previousStable = stable.Clone();
                }
                previousRaw?.Dispose();
                previousRaw = raw.Clone();
                index++;
            }
        }
        finally
        {
            previousRaw?.Dispose();
            previousStable?.Dispose();
        }

        var sorted = samples.Select(sample => sample.Ratio).Order().ToArray();
        output.WriteLine(
            "Samples={0} P50={1:0.0000} P75={2:0.0000} P90={3:0.0000} P95={4:0.0000}",
            samples.Count,
            Percentile(sorted, 0.50),
            Percentile(sorted, 0.75),
            Percentile(sorted, 0.90),
            Percentile(sorted, 0.95));
        output.WriteLine(
            "Changes={0}",
            string.Join(" ", samples
                .Where(sample => sample.Ratio > 0.0045)
                .Select(sample => $"{sample.Seconds:0.00}s:{sample.Ratio:0.000}")));
        Assert.NotEmpty(samples);
    }

    private static double Percentile(IReadOnlyList<double> sorted, double percentile)
    {
        if (sorted.Count == 0) return 0;
        var index = (int)Math.Round((sorted.Count - 1) * percentile);
        return sorted[Math.Clamp(index, 0, sorted.Count - 1)];
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
