using System.Runtime.CompilerServices;
using Whisper.net;

namespace TOOL_VIETSUB_APP.LocalAi;

public sealed record SpeechRecognitionSegment(
    long StartMilliseconds,
    long EndMilliseconds,
    string Text,
    string Language,
    float Confidence);

public interface ILocalSpeechRecognizer
{
    IAsyncEnumerable<SpeechRecognitionSegment> RecognizeAsync(
        string wavePath,
        string? languageCode,
        CancellationToken cancellationToken);
}

public sealed class WhisperLocalSpeechRecognizer : ILocalSpeechRecognizer, IDisposable
{
    public const string ModelId = "whisper-base-multilingual";
    public static readonly string ModelRelativePath = Path.Combine("whisper", "ggml-base.bin");

    private readonly LocalModelManager _models;
    private readonly int _threads;
    private readonly SemaphoreSlim _recognitionSlot = new(1, 1);
    private WhisperFactory? _factory;
    private string? _factoryModelPath;
    private bool _disposed;

    public WhisperLocalSpeechRecognizer(LocalModelManager models, int? threads = null)
    {
        _models = models;
        _threads = Math.Clamp(threads ?? Environment.ProcessorCount / 2, 2, 16);
    }

    public async IAsyncEnumerable<SpeechRecognitionSegment> RecognizeAsync(
        string wavePath,
        string? languageCode,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var wave = new FileInfo(wavePath);
        if (!wave.Exists || wave.Length <= 44)
        {
            throw new LocalModelException(
                "SPEECH_AUDIO_INVALID",
                "Audio nhận dạng không tồn tại hoặc không hợp lệ.");
        }

        ObjectDisposedException.ThrowIf(_disposed, this);
        await _recognitionSlot.WaitAsync(cancellationToken);
        try
        {
            var factory = GetOrCreateFactory();
            await using var enumerator = RecognizeCoreAsync(
                factory,
                wave.FullName,
                LocalLanguageCodes.NormalizeSource(languageCode),
                _threads,
                cancellationToken).GetAsyncEnumerator(cancellationToken);
            while (true)
            {
                SpeechRecognitionSegment current;
                try
                {
                    if (!await enumerator.MoveNextAsync())
                    {
                        break;
                    }

                    current = enumerator.Current;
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
                        "SPEECH_RECOGNITION_FAILED",
                        "Không thể nhận dạng audio bằng Whisper local.",
                        exception);
                }

                yield return current;
            }
        }
        finally
        {
            _recognitionSlot.Release();
        }
    }

    private WhisperFactory GetOrCreateFactory()
    {
        var modelPath = _models.RequireFile(ModelId, ModelRelativePath);
        if (_factory is not null
            && string.Equals(_factoryModelPath, modelPath, StringComparison.OrdinalIgnoreCase))
        {
            return _factory;
        }

        _factory?.Dispose();
        _factory = WhisperFactory.FromPath(modelPath, new WhisperFactoryOptions
        {
            // The installed native runtime is currently the CPU backend.
            UseGpu = false,
        });
        _factoryModelPath = modelPath;
        return _factory;
    }

    private static async IAsyncEnumerable<SpeechRecognitionSegment> RecognizeCoreAsync(
        WhisperFactory factory,
        string wavePath,
        string? languageCode,
        int threads,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var builder = factory.CreateBuilder()
            .WithThreads(threads)
            .WithProbabilities();
        if (languageCode is "en" or "zh")
        {
            builder.WithLanguage(languageCode);
        }
        else
        {
            builder.WithLanguageDetection();
        }

        await using var processor = builder.Build();
        await using var stream = new FileStream(
            wavePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            1024 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        await foreach (var segment in processor.ProcessAsync(stream, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var text = segment.Text.Trim();
            var start = Math.Max(0, (long)segment.Start.TotalMilliseconds);
            var end = Math.Max(start + 1, (long)segment.End.TotalMilliseconds);
            if (text.Length == 0)
            {
                continue;
            }

            yield return new SpeechRecognitionSegment(
                start,
                end,
                text,
                string.IsNullOrWhiteSpace(segment.Language) ? "und" : segment.Language.Trim().ToLowerInvariant(),
                Math.Clamp(segment.Probability, 0, 1));
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _factory?.Dispose();
        _recognitionSlot.Dispose();
        _disposed = true;
    }
}
