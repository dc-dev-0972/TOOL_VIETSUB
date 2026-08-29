using System.Globalization;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using OpenCvSharp;
using TOOL_VIETSUB_APP.Core;
using TOOL_VIETSUB_APP.LocalAi;
using TOOL_VIETSUB_APP.Media;
using TOOL_VIETSUB_APP.Subtitles;

namespace TOOL_VIETSUB_APP.Jobs;

public sealed class OcrJobExecutor : ILocalJobExecutor
{
    private readonly AppPaths _paths;
    private readonly ProjectWorkspaceService _workspace;
    private readonly ProjectManifest _project;
    private readonly string _ffmpegPath;
    private readonly FfmpegOcrFrameReader _frameReader;
    private readonly Func<ILocalOcrRecognizer> _recognizerFactory;
    private readonly string _languageCode;

    public OcrJobExecutor(
        AppPaths paths,
        ProjectWorkspaceService workspace,
        ProjectManifest project,
        string? ffmpegPath = null,
        FfmpegOcrFrameReader? frameReader = null,
        Func<ILocalOcrRecognizer>? recognizerFactory = null,
        string? languageCode = null)
    {
        _paths = paths;
        _workspace = workspace;
        _project = project;
        _ffmpegPath = ffmpegPath ?? MediaToolLocator.Locate(paths, "ffmpeg", "TOOL_VIETSUB_FFMPEG_PATH");
        _frameReader = frameReader ?? new FfmpegOcrFrameReader();
        _languageCode = LocalLanguageCodes.NormalizeSource(languageCode)
            ?? LocalLanguageCodes.NormalizeSource(project.Settings.OcrLanguageCode)
            ?? LocalLanguageCodes.ResolveProjectSource(project)
            ?? (recognizerFactory is not null
                ? "en"
                : throw new LocalModelException(
                    "OCR_LANGUAGE_REQUIRED",
                    "Hãy chọn tiếng Trung hoặc tiếng Anh trước khi chạy OCR."));
        _recognizerFactory = recognizerFactory ?? (() => new PaddleLocalOcrRecognizer(_languageCode));
    }

    public async Task ExecuteAsync(
        LocalJob job,
        Func<JobProgressUpdate, ValueTask> reportProgress,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var reusedFrames = 0;
        var recognizedFrames = 0;
        var processedFrames = 0;
        var resumeFrameOffset = 0;
        var totalEstimatedFrames = 0;
        var frameExtractionSeconds = 0d;
        var changeDetectionSeconds = 0d;
        var ocrInferenceSeconds = 0d;
        var directRecognitionFrames = 0;
        var fullDetectionFrames = 0;
        var source = _project.SourceVideo
            ?? throw new LocalJobException("MEDIA_SOURCE_MISSING", "Dự án chưa có video nguồn.", retryable: false);
        var sourcePath = source.ImportMode == "COPY" && source.WorkspaceRelativePath is not null
            ? _paths.GetProjectPath(_project.ProjectId, source.WorkspaceRelativePath)
            : Path.GetFullPath(source.OriginalPath);
        var sourceFile = new FileInfo(sourcePath);
        if (!sourceFile.Exists || sourceFile.Length != source.SizeBytes)
        {
            throw new LocalJobException(
                "MEDIA_SOURCE_CHANGED",
                "Video nguồn đã bị di chuyển hoặc thay đổi kể từ khi nhập.",
                retryable: false);
        }

        if (string.IsNullOrWhiteSpace(source.Sha256)
            || !string.Equals(
                await CalculateHashAsync(sourcePath, cancellationToken),
                source.Sha256,
                StringComparison.OrdinalIgnoreCase))
        {
            throw new LocalJobException(
                "MEDIA_SOURCE_CHANGED",
                "Nội dung video nguồn đã thay đổi kể từ khi nhập.",
                retryable: false);
        }

        var processingOptions = OcrProcessingProfiles.ResolveForJob(
            job,
            _project.Settings,
            source.Metadata.DurationSeconds);
        var interval = processingOptions.SampleIntervalMilliseconds;
        var ocrRegion = OcrRegionResolver.ResolveForJob(job, _project.Settings);
        try
        {
            var track = job.InputSubtitleTrackId is null
                ? SubtitleTrackResolver.GetOrCreateSourceTrack(_project, "PADDLE_OCR_LOCAL", _languageCode)
                : SubtitleTrackResolver.ResolveJobTrack(
                    _project,
                    job,
                    "Không tìm thấy track OCR của job.");
            job.InputSubtitleTrackId ??= track.TrackId;
            job.InputSubtitleTrackRevision ??= track.Revision;
            track.LanguageCode = _languageCode;

            if (job.AttemptCount <= 1)
            {
                if (track.Cues.Count > 0)
                {
                    SubtitleTrackResolver.MarkTrackArtifactsStale(_project, track);
                    SubtitleTrackResolver.BeginRevision(track);
                    job.InputSubtitleTrackRevision = track.Revision;
                }
                track.Cues.RemoveAll(cue => !cue.OriginalLocked);
            }

            var locked = track.Cues.Where(cue => cue.OriginalLocked).ToArray();
            var checkpoint = job.AttemptCount > 1
                ? track.Cues.Where(cue => !cue.OriginalLocked).Select(cue => cue.EndMilliseconds).DefaultIfEmpty(0).Max()
                : 0;
            var extractionStart = checkpoint <= 0
                ? 0
                : checkpoint / interval * interval;
            totalEstimatedFrames = Math.Max(
                1,
                (int)Math.Ceiling(source.Metadata.DurationSeconds * 1000d / interval));
            resumeFrameOffset = Math.Clamp(
                (int)(extractionStart / interval),
                0,
                totalEstimatedFrames - 1);
            var remainingEstimatedFrames = Math.Max(1, totalEstimatedFrames - resumeFrameOffset);
            var resumePercent = Math.Clamp(
                resumeFrameOffset * 100d / totalEstimatedFrames,
                0,
                99.5);

            await reportProgress(new JobProgressUpdate(
                "OCR_EXTRACT_FRAMES",
                extractionStart > 0 ? 100 : 0,
                extractionStart > 0 ? ToJobProgress(resumePercent) : 0,
                BuildStartMessage(
                    processingOptions,
                    totalEstimatedFrames,
                    remainingEstimatedFrames,
                    extractionStart)));
            var fps = 1000d / interval;
            var rawVideoPlan = processingOptions.ChangeDriven
                ? BuildRawVideoPlan(
                    fps,
                    ocrRegion,
                    source.Metadata,
                    processingOptions.MaximumInputWidth)
                : null;
            var filter = rawVideoPlan?.Filter
                ?? BuildVideoFilter(fps, ocrRegion, processingOptions.MaximumInputWidth);
            var frameStream = rawVideoPlan is null
                ? _frameReader.ReadAsync(
                    _ffmpegPath,
                    sourcePath,
                    filter,
                    extractionStart / 1000d,
                    cancellationToken)
                : _frameReader.ReadRawAsync(
                    _ffmpegPath,
                    sourcePath,
                    filter,
                    rawVideoPlan.Width,
                    rawVideoPlan.Height,
                    extractionStart / 1000d,
                    cancellationToken);
            var accumulator = new OcrCueAccumulator(interval);
            using var recognizer = _recognizerFactory();
            Mat? previousSignature = null;
            IReadOnlyList<OcrTextLine> previousLines = [];
            var framesSinceRecognition = int.MaxValue;
            var maximumReuseFrames = processingOptions.MaximumReuseFrames;
            using var changeTracker = processingOptions.ChangeDriven
                ? new OcrFrameChangeTracker(
                    maximumReuseFrames,
                    processingOptions.ChangeThresholdRatio)
                : null;
            var progressTimer = Stopwatch.StartNew();
            var checkpointTimer = Stopwatch.StartNew();
            var processingTimer = Stopwatch.StartNew();
            var frameReadTimer = Stopwatch.StartNew();
            var extractionReady = false;
            try
            {
                await foreach (var encodedFrame in frameStream)
                {
                    frameExtractionSeconds += frameReadTimer.Elapsed.TotalSeconds;
                    cancellationToken.ThrowIfCancellationRequested();
                    var timestamp = extractionStart + (long)processedFrames * interval;
                    processedFrames++;
                    if (timestamp < checkpoint)
                    {
                        frameReadTimer.Restart();
                        continue;
                    }

                    using var image = rawVideoPlan is null
                        ? Cv2.ImDecode(encodedFrame, ImreadModes.Color)
                        : Mat.FromPixelData(
                            rawVideoPlan.Height,
                            rawVideoPlan.Width,
                            MatType.CV_8UC3,
                            encodedFrame);
                    if (image.Empty())
                    {
                        throw new LocalJobException("OCR_FRAME_INVALID", "Khung hình OCR không hợp lệ.");
                    }

                    if (!extractionReady)
                    {
                        extractionReady = true;
                        await reportProgress(new JobProgressUpdate(
                            "OCR_EXTRACT_FRAMES",
                            100,
                            ToJobProgress(resumePercent),
                            "Đã mở luồng frame OCR; đang nhận dạng trực tiếp, không ghi ảnh tạm."));
                    }

                    var changeDetectionTimer = Stopwatch.StartNew();
                    using var signature = BuildFrameSignature(image);
                    IReadOnlyList<OcrTextLine> lines;
                    var decision = changeTracker?.Analyze(signature, timestamp);
                    var reusePrevious = decision is null
                        ? previousSignature is not null
                            && framesSinceRecognition < maximumReuseFrames
                            && IsNearDuplicate(previousSignature, signature)
                        : decision.Value.Kind is OcrFrameDecisionKind.Hold
                            or OcrFrameDecisionKind.Reuse;
                    var shouldAccumulate = decision?.Kind != OcrFrameDecisionKind.Hold;
                    var resultTimestamp = decision?.Kind == OcrFrameDecisionKind.Recognize
                        ? decision.Value.TimestampMilliseconds
                        : timestamp;
                    changeDetectionTimer.Stop();
                    changeDetectionSeconds += changeDetectionTimer.Elapsed.TotalSeconds;
                    if (reusePrevious)
                    {
                        lines = previousLines;
                        reusedFrames++;
                        framesSinceRecognition++;
                    }
                    else
                    {
                        var inferenceTimer = Stopwatch.StartNew();
                        lines = recognizer is ILocalOcrMatRecognizer matRecognizer
                            ? await matRecognizer.RecognizeAsync(image, cancellationToken)
                            : throw new LocalJobException(
                                "OCR_MEMORY_INPUT_UNSUPPORTED",
                                "Bộ nhận dạng OCR không hỗ trợ xử lý frame trực tiếp trong bộ nhớ.",
                                retryable: false);
                        inferenceTimer.Stop();
                        ocrInferenceSeconds += inferenceTimer.Elapsed.TotalSeconds;
                        recognizedFrames++;
                        framesSinceRecognition = 0;
                        previousLines = lines;
                        if (changeTracker is null)
                        {
                            previousSignature?.Dispose();
                            previousSignature = signature.Clone();
                        }
                    }
                    var text = string.Join('\n', lines.Select(line => line.Text));
                    var confidence = lines.Count == 0 ? 0 : lines.Average(line => line.Confidence);
                    if (shouldAccumulate)
                    {
                        accumulator.Add(resultTimestamp, text, confidence);
                    }
                    if (checkpointTimer.Elapsed >= TimeSpan.FromSeconds(15))
                    {
                        track.Cues = MergeCues(locked, track.Cues, accumulator.Completed, checkpoint);
                        await _workspace.SaveAsync(_project, cancellationToken);
                        checkpointTimer.Restart();
                    }

                    if (progressTimer.Elapsed >= TimeSpan.FromSeconds(2))
                    {
                        var absoluteProcessedFrames = Math.Min(
                            totalEstimatedFrames,
                            resumeFrameOffset + processedFrames);
                        var stepPercent = Math.Clamp(
                            absoluteProcessedFrames * 100d / totalEstimatedFrames,
                            0,
                            99.5);
                        await reportProgress(new JobProgressUpdate(
                            "OCR_RECOGNIZE",
                            stepPercent,
                            ToJobProgress(stepPercent),
                            BuildProgressMessage(
                                absoluteProcessedFrames,
                                totalEstimatedFrames,
                                processedFrames,
                                recognizedFrames,
                                reusedFrames,
                                processingTimer.Elapsed)));
                        progressTimer.Restart();
                    }

                    frameReadTimer.Restart();
                }
            }
            finally
            {
                previousSignature?.Dispose();
            }
            if (recognizer is ILocalOcrDiagnostics diagnostics)
            {
                var snapshot = diagnostics.GetDiagnostics();
                directRecognitionFrames = (int)Math.Clamp(
                    snapshot.DirectRecognitionFrames,
                    0,
                    int.MaxValue);
                fullDetectionFrames = (int)Math.Clamp(
                    snapshot.FullDetectionFrames,
                    0,
                    int.MaxValue);
            }
            if (!extractionReady)
            {
                throw new LocalJobException("OCR_FRAMES_EMPTY", "Không trích được khung hình để OCR.");
            }
            accumulator.Complete();
            track.Cues = MergeCues(locked, track.Cues, accumulator.Completed, checkpoint);
            track.UpdatedAtUtc = DateTime.UtcNow;
            if (track.Cues.Count == 0)
            {
                throw new LocalJobException(
                    "OCR_TEXT_NOT_DETECTED",
                    "Không phát hiện phụ đề cứng trong vùng OCR.",
                    retryable: false);
            }

            var relativeOutput = Path.Combine("subtitles", $"ocr-{track.TrackId:N}.srt");
            var outputPath = _paths.GetProjectPath(_project.ProjectId, relativeOutput);
            var partialPath = outputPath + ".partial";
            try
            {
                await File.WriteAllTextAsync(
                    partialPath,
                    SrtService.Serialize(track.Cues),
                    new UTF8Encoding(false),
                    cancellationToken);
                File.Move(partialPath, outputPath, overwrite: true);
            }
            finally
            {
                if (File.Exists(partialPath))
                {
                    File.Delete(partialPath);
                }
            }

            job.Steps.Single(item => item.Code == "OCR_RECOGNIZE").OutputRelativePath = relativeOutput;
            await _workspace.SaveAsync(_project, cancellationToken);
            await reportProgress(new JobProgressUpdate(
                "OCR_RECOGNIZE",
                100,
                100,
                $"OCR hoàn tất với {track.Cues.Count} phân đoạn."));
        }
        finally
        {
            stopwatch.Stop();
            var mediaDuration = Math.Max(0, source.Metadata.DurationSeconds);
            job.RecognitionMetrics = new RecognitionJobMetrics
            {
                Engine = "PADDLE_OCR_LOCAL_CPU",
                MediaDurationSeconds = mediaDuration,
                ElapsedSeconds = stopwatch.Elapsed.TotalSeconds,
                RealtimeFactor = mediaDuration <= 0
                    ? 0
                    : stopwatch.Elapsed.TotalSeconds / mediaDuration,
                ReusedFrames = reusedFrames,
                ProcessedFrames = totalEstimatedFrames <= 0
                    ? processedFrames
                    : Math.Min(totalEstimatedFrames, resumeFrameOffset + processedFrames),
                RecognizedFrames = recognizedFrames,
                EffectiveSampleIntervalMilliseconds = interval,
                ProcessingProfile = processingOptions.Profile,
                FrameExtractionSeconds = frameExtractionSeconds,
                ChangeDetectionSeconds = changeDetectionSeconds,
                OcrInferenceSeconds = ocrInferenceSeconds,
                AverageOcrMilliseconds = recognizedFrames <= 0
                    ? 0
                    : ocrInferenceSeconds * 1000d / recognizedFrames,
                DirectRecognitionFrames = directRecognitionFrames,
                FullDetectionFrames = fullDetectionFrames,
            };
        }
    }

    internal static int ResolveEffectiveSampleInterval(int configuredInterval, double durationSeconds)
    {
        var normalized = Math.Clamp(configuredInterval, 200, 5000);
        return durationSeconds >= 30 * 60
            ? Math.Max(normalized, 1000)
            : normalized;
    }

    internal static int ResolveMaximumReuseFrames(int intervalMilliseconds) =>
        Math.Max(1, 2000 / Math.Max(1, intervalMilliseconds) - 1);

    internal static string BuildVideoFilter(double framesPerSecond, OcrRegionSettings region) =>
        BuildVideoFilter(framesPerSecond, region, 1280);

    internal static string BuildVideoFilter(
        double framesPerSecond,
        OcrRegionSettings region,
        int maximumInputWidth)
    {
        var normalized = OcrRegionResolver.Normalize(region);
        return FormattableString.Invariant(
            $"fps={Math.Max(0.001, framesPerSecond):0.######},crop=iw*{normalized.Width:0.######}:ih*{normalized.Height:0.######}:iw*{normalized.X:0.######}:ih*{normalized.Y:0.######},scale='min({Math.Clamp(maximumInputWidth, 320, 1280)},iw)':-2");
    }

    internal static OcrRawVideoPlan? BuildRawVideoPlan(
        double framesPerSecond,
        OcrRegionSettings region,
        MediaMetadata metadata,
        int maximumInputWidth)
    {
        if (metadata.Width < 2 || metadata.Height < 2)
        {
            return null;
        }

        var normalized = OcrRegionResolver.Normalize(region);
        var quarterTurn = Math.Abs(metadata.RotationDegrees) % 180 == 90;
        var sourceWidth = quarterTurn ? metadata.Height : metadata.Width;
        var sourceHeight = quarterTurn ? metadata.Width : metadata.Height;
        var cropWidth = EvenFloor(Math.Clamp(
            (int)Math.Floor(sourceWidth * normalized.Width),
            2,
            sourceWidth));
        var cropHeight = EvenFloor(Math.Clamp(
            (int)Math.Floor(sourceHeight * normalized.Height),
            2,
            sourceHeight));
        var cropX = EvenFloor(Math.Clamp(
            (int)Math.Floor(sourceWidth * normalized.X),
            0,
            sourceWidth - cropWidth));
        var cropY = EvenFloor(Math.Clamp(
            (int)Math.Floor(sourceHeight * normalized.Y),
            0,
            sourceHeight - cropHeight));
        cropWidth = Math.Min(cropWidth, sourceWidth - cropX);
        cropHeight = Math.Min(cropHeight, sourceHeight - cropY);
        if (cropWidth < 2 || cropHeight < 2)
        {
            return null;
        }

        var targetWidth = EvenFloor(Math.Min(
            cropWidth,
            Math.Clamp(maximumInputWidth, 320, 1280)));
        var targetHeight = EvenFloor(Math.Max(
            2,
            (int)Math.Round(cropHeight * targetWidth / (double)cropWidth)));
        var filter = FormattableString.Invariant(
            $"fps={Math.Max(0.001, framesPerSecond):0.######},crop={cropWidth}:{cropHeight}:{cropX}:{cropY},scale={targetWidth}:{targetHeight}:flags=fast_bilinear,format=bgr24");
        return new OcrRawVideoPlan(filter, targetWidth, targetHeight);
    }

    private static int EvenFloor(int value) => value - value % 2;

    private static double ToJobProgress(double recognitionProgress) =>
        1 + Math.Clamp(recognitionProgress, 0, 100) * 0.99;

    private static string BuildStartMessage(
        OcrProcessingOptions options,
        int totalEstimatedFrames,
        int remainingEstimatedFrames,
        long extractionStart)
    {
        var mode = options.Profile switch
        {
            OcrProcessingProfiles.Fast => "nhanh",
            OcrProcessingProfiles.Accurate => "chính xác",
            "LEGACY" => "tương thích job cũ",
            _ => "cân bằng",
        };
        var resume = extractionStart > 0
            ? $" Tiếp tục từ {TimeSpan.FromMilliseconds(extractionStart):hh\\:mm\\:ss}, còn khoảng {remainingEstimatedFrames:N0}/{totalEstimatedFrames:N0} frame."
            : string.Empty;
        var strategy = options.ChangeDriven
            ? "; Paddle chỉ chạy khi chữ thay đổi"
            : string.Empty;
        return $"Đang mở luồng OCR chế độ {mode}: khoảng {totalEstimatedFrames:N0} frame nhẹ, mỗi {options.SampleIntervalMilliseconds} ms{strategy}.{resume}";
    }

    internal static string BuildProgressMessage(
        int absoluteProcessedFrames,
        int totalEstimatedFrames,
        int attemptProcessedFrames,
        int recognizedFrames,
        int reusedFrames,
        TimeSpan elapsed)
    {
        var rate = attemptProcessedFrames / Math.Max(elapsed.TotalSeconds, 0.001);
        var remainingFrames = Math.Max(0, totalEstimatedFrames - absoluteProcessedFrames);
        var remaining = TimeSpan.FromSeconds(remainingFrames / Math.Max(rate, 0.001));
        return $"{rate:0.0} frame/s · còn ~{FormatRemaining(remaining)} · "
            + $"đã xử lý {absoluteProcessedFrames:N0}/{totalEstimatedFrames:N0} frame · "
            + $"OCR {recognizedFrames:N0} · dùng lại {reusedFrames:N0}.";
    }

    private static string FormatRemaining(TimeSpan remaining)
    {
        if (remaining.TotalHours >= 1)
        {
            return $"{(int)remaining.TotalHours} giờ {remaining.Minutes:D2} phút";
        }

        if (remaining.TotalMinutes >= 1)
        {
            return $"{Math.Max(1, (int)Math.Ceiling(remaining.TotalMinutes))} phút";
        }

        return $"{Math.Max(1, (int)Math.Ceiling(remaining.TotalSeconds))} giây";
    }

    internal static Mat BuildFrameSignature(Mat image)
    {
        using var hsv = new Mat();
        Cv2.CvtColor(image, hsv, ColorConversionCodes.BGR2HSV);
        using var value = new Mat();
        Cv2.ExtractChannel(hsv, value, 2);
        using var resized = new Mat();
        Cv2.Resize(
            value,
            resized,
            new OpenCvSharp.Size(320, 96),
            0,
            0,
            InterpolationFlags.Area);
        Cv2.GaussianBlur(resized, resized, new OpenCvSharp.Size(3, 3), 0);
        using var brightPixels = new Mat();
        Cv2.Threshold(resized, brightPixels, 170, 255, ThresholdTypes.Binary);
        using var localContrast = new Mat();
        using (var kernel = Cv2.GetStructuringElement(
            MorphShapes.Rect,
            new OpenCvSharp.Size(9, 5)))
        {
            Cv2.MorphologyEx(resized, localContrast, MorphTypes.TopHat, kernel);
        }
        using var contrastMask = new Mat();
        Cv2.Threshold(localContrast, contrastMask, 16, 255, ThresholdTypes.Binary);
        var signature = new Mat();
        // Subtitle fills are usually bright relative to their outline. Requiring
        // both brightness and local contrast rejects most moving scenery while
        // still covering coloured glyphs through the HSV value channel.
        Cv2.BitwiseAnd(brightPixels, contrastMask, signature);
        return signature;
    }

    internal static bool IsNearDuplicate(Mat previous, Mat current)
    {
        if (previous.Empty() || current.Empty() || previous.Size() != current.Size())
        {
            return false;
        }

        return CalculateSignatureDifferenceRatio(previous, current) <= 0.0045;
    }

    internal static double CalculateSignatureDifferenceRatio(Mat previous, Mat current)
    {
        if (previous.Empty() || current.Empty() || previous.Size() != current.Size())
        {
            return 1;
        }

        using var difference = new Mat();
        Cv2.Absdiff(previous, current, difference);
        return Cv2.CountNonZero(difference) / (double)(difference.Rows * difference.Cols);
    }

    private static List<SubtitleCue> MergeCues(
        IReadOnlyCollection<SubtitleCue> locked,
        IReadOnlyCollection<SubtitleCue> existing,
        IReadOnlyCollection<SubtitleCue> recognized,
        long checkpoint)
    {
        var savedBeforeCheckpoint = existing.Where(cue =>
            !cue.OriginalLocked && cue.EndMilliseconds <= checkpoint);
        return locked
            .Concat(savedBeforeCheckpoint)
            .Concat(recognized.Where(candidate => !locked.Any(item =>
                item.StartMilliseconds < candidate.EndMilliseconds
                && item.EndMilliseconds > candidate.StartMilliseconds)))
            .OrderBy(cue => cue.StartMilliseconds)
            .ThenBy(cue => cue.EndMilliseconds)
            .ToList();
    }

    private static async Task<string> CalculateHashAsync(
        string path,
        CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            1024 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken))
            .ToLowerInvariant();
    }
}

internal sealed record OcrRawVideoPlan(string Filter, int Width, int Height);
