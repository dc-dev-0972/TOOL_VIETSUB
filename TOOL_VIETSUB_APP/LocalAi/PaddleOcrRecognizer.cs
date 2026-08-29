using System.Text.RegularExpressions;
using OpenCvSharp;
using Sdcb.PaddleInference;
using Sdcb.PaddleOCR;
using Sdcb.PaddleOCR.Models.Local;

namespace TOOL_VIETSUB_APP.LocalAi;

public sealed record OcrTextLine(string Text, float Confidence);

public interface ILocalOcrRecognizer : IDisposable
{
    Task<IReadOnlyList<OcrTextLine>> RecognizeAsync(
        string imagePath,
        CancellationToken cancellationToken);
}

public interface ILocalOcrMatRecognizer : ILocalOcrRecognizer
{
    Task<IReadOnlyList<OcrTextLine>> RecognizeAsync(
        Mat image,
        CancellationToken cancellationToken);
}

public sealed record OcrRecognizerDiagnostics(
    long DirectRecognitionFrames,
    long FullDetectionFrames);

public interface ILocalOcrDiagnostics
{
    OcrRecognizerDiagnostics GetDiagnostics();
}

public sealed partial class PaddleLocalOcrRecognizer : ILocalOcrMatRecognizer, ILocalOcrDiagnostics
{
    private readonly PaddleOcrAll _engine;
    private bool _disposed;
    private long _directRecognitionFrames;
    private long _fullDetectionFrames;

    public PaddleLocalOcrRecognizer(string languageCode = "en")
    {
        var model = LocalLanguageCodes.NormalizeSource(languageCode) switch
        {
            "zh" => LocalFullModels.ChineseV5,
            "en" => LocalFullModels.EnglishV5,
            _ => throw new LocalModelException(
                "OCR_LANGUAGE_UNSUPPORTED",
                "PaddleOCR hiện hỗ trợ phụ đề tiếng Trung hoặc tiếng Anh."),
        };
        _engine = new PaddleOcrAll(
            model,
            PaddleDevice.OneDnn(
                cacheCapacity: 10,
                cpuMathThreadCount: Math.Clamp(Environment.ProcessorCount / 2, 2, 12),
                memoryOptimized: true,
                glogEnabled: false))
        {
            // Hard subtitles are horizontal in the supported V1 workflow. Rotation
            // detection adds a second model pass to every sampled frame.
            AllowRotateDetection = false,
            Enable180Classification = false,
        };
    }

    public Task<IReadOnlyList<OcrTextLine>> RecognizeAsync(
        string imagePath,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!File.Exists(imagePath))
        {
            throw new LocalModelException("OCR_IMAGE_MISSING", "Không tìm thấy khung hình OCR.");
        }

        return Task.Run<IReadOnlyList<OcrTextLine>>(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var image = Cv2.ImRead(imagePath, ImreadModes.Color);
                if (image.Empty())
                {
                    throw new LocalModelException("OCR_IMAGE_INVALID", "Khung hình OCR không hợp lệ.");
                }

                return RecognizeCore(image, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (LocalModelException)
            {
                throw;
            }
            catch (Exception exception)
            {
                throw new LocalModelException(
                    "OCR_RECOGNITION_FAILED",
                    "Không thể nhận dạng phụ đề cứng bằng PaddleOCR local.",
                    exception);
            }
        }, cancellationToken);
    }

    public Task<IReadOnlyList<OcrTextLine>> RecognizeAsync(
        Mat image,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (image.Empty())
        {
            throw new LocalModelException("OCR_IMAGE_INVALID", "Khung hình OCR không hợp lệ.");
        }

        return Task.Run<IReadOnlyList<OcrTextLine>>(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return RecognizeCore(image, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (LocalModelException)
            {
                throw;
            }
            catch (Exception exception)
            {
                throw new LocalModelException(
                    "OCR_RECOGNITION_FAILED",
                    "Không thể nhận dạng phụ đề cứng bằng PaddleOCR local.",
                    exception);
            }
        }, cancellationToken);
    }

    private IReadOnlyList<OcrTextLine> RecognizeCore(
        Mat image,
        CancellationToken cancellationToken)
    {
        if (TryRecognizeSubtitleLines(image, cancellationToken, out var fastLines))
        {
            Interlocked.Increment(ref _directRecognitionFrames);
            return fastLines;
        }

        Interlocked.Increment(ref _fullDetectionFrames);
        var result = _engine.Run(image);
        cancellationToken.ThrowIfCancellationRequested();
        return result.Regions
            .Where(region => region.Score >= 0.45f)
            .Select(region => new OcrTextLine(
                WhitespaceRegex().Replace(region.Text, " ").Trim(),
                region.Score))
            .Where(line => line.Text.Length > 0)
            .ToArray();
    }

    public OcrRecognizerDiagnostics GetDiagnostics() => new(
        Interlocked.Read(ref _directRecognitionFrames),
        Interlocked.Read(ref _fullDetectionFrames));

    private bool TryRecognizeSubtitleLines(
        Mat image,
        CancellationToken cancellationToken,
        out IReadOnlyList<OcrTextLine> lines)
    {
        lines = [];
        if (!OcrSubtitleLineSegmenter.TrySegment(
                image,
                out var crops,
                out var hasTextCandidates))
        {
            return !hasTextCandidates;
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var results = _engine.Recognizer.Run(crops.ToArray(), batchSize: 2);
            cancellationToken.ThrowIfCancellationRequested();
            var recognized = results
                .Select(result => new OcrTextLine(
                    WhitespaceRegex().Replace(result.Text, " ").Trim(),
                    result.Score))
                .Where(line => line.Text.Length > 0)
                .ToArray();
            if (recognized.Length != crops.Count
                || recognized.Any(line => line.Confidence < 0.72f))
            {
                return false;
            }

            lines = recognized;
            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Segmentation is an optimization. Full detection remains the
            // correctness path when a crop or recognition shape is unsupported.
            return false;
        }
        finally
        {
            foreach (var crop in crops)
            {
                crop.Dispose();
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _engine.Dispose();
        _disposed = true;
    }

    [GeneratedRegex(@"\s+", RegexOptions.Compiled)]
    private static partial Regex WhitespaceRegex();
}

public sealed class PaddleOcrRecognizerPool : IDisposable
{
    private readonly Dictionary<string, PooledRecognizer> _recognizers =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly object _sync = new();
    private bool _disposed;

    public ILocalOcrRecognizer Rent(string languageCode)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var normalized = LocalLanguageCodes.NormalizeSource(languageCode) ?? "en";
        lock (_sync)
        {
            if (!_recognizers.TryGetValue(normalized, out var recognizer))
            {
                recognizer = new PooledRecognizer(new PaddleLocalOcrRecognizer(normalized));
                _recognizers.Add(normalized, recognizer);
            }

            return new Lease(recognizer);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        lock (_sync)
        {
            foreach (var recognizer in _recognizers.Values)
            {
                recognizer.Dispose();
            }
            _recognizers.Clear();
            _disposed = true;
        }
    }

    private sealed class PooledRecognizer(PaddleLocalOcrRecognizer recognizer) : IDisposable
    {
        private readonly SemaphoreSlim _gate = new(1, 1);

        public async Task<IReadOnlyList<OcrTextLine>> RecognizeAsync(
            string imagePath,
            CancellationToken cancellationToken)
        {
            await _gate.WaitAsync(cancellationToken);
            try
            {
                return await recognizer.RecognizeAsync(imagePath, cancellationToken);
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task<IReadOnlyList<OcrTextLine>> RecognizeAsync(
            Mat image,
            CancellationToken cancellationToken)
        {
            await _gate.WaitAsync(cancellationToken);
            try
            {
                return await recognizer.RecognizeAsync(image, cancellationToken);
            }
            finally
            {
                _gate.Release();
            }
        }

        public void Dispose()
        {
            recognizer.Dispose();
            _gate.Dispose();
        }

        public OcrRecognizerDiagnostics GetDiagnostics() => recognizer.GetDiagnostics();
    }

    private sealed class Lease : ILocalOcrMatRecognizer, ILocalOcrDiagnostics
    {
        private readonly PooledRecognizer _recognizer;
        private readonly OcrRecognizerDiagnostics _baseline;

        public Lease(PooledRecognizer recognizer)
        {
            _recognizer = recognizer;
            _baseline = recognizer.GetDiagnostics();
        }

        public Task<IReadOnlyList<OcrTextLine>> RecognizeAsync(
            string imagePath,
            CancellationToken cancellationToken) =>
            _recognizer.RecognizeAsync(imagePath, cancellationToken);

        public Task<IReadOnlyList<OcrTextLine>> RecognizeAsync(
            Mat image,
            CancellationToken cancellationToken) =>
            _recognizer.RecognizeAsync(image, cancellationToken);

        public OcrRecognizerDiagnostics GetDiagnostics()
        {
            var current = _recognizer.GetDiagnostics();
            return new OcrRecognizerDiagnostics(
                current.DirectRecognitionFrames - _baseline.DirectRecognitionFrames,
                current.FullDetectionFrames - _baseline.FullDetectionFrames);
        }

        public void Dispose()
        {
            // The pool owns the engine so model weights stay warm between jobs.
        }
    }
}
