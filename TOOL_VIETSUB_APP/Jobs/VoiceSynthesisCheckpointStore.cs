using System.Text;
using System.Text.Json;
using TOOL_VIETSUB_APP.Core;

namespace TOOL_VIETSUB_APP.Jobs;

/// <summary>
/// Durable append-only journal for long voice jobs. It keeps per-item artifacts and
/// provider request URLs safe without rewriting the growing project manifest.
/// </summary>
internal sealed class VoiceSynthesisCheckpointStore : IAsyncDisposable
{
    private const string ArtifactKind = "ARTIFACT";
    private const string ProviderKind = "PROVIDER";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly string _path;
    private readonly SemaphoreSlim _appendGate = new(1, 1);

    public VoiceSynthesisCheckpointStore(
        AppPaths paths,
        Guid projectId,
        Guid subtitleTrackId,
        int subtitleTrackRevision)
    {
        _path = paths.GetProjectPath(
            projectId,
            "temp",
            $"voice-checkpoint-{subtitleTrackId:N}-r{Math.Max(1, subtitleTrackRevision)}.jsonl");
    }

    public async Task<VoiceSynthesisCheckpointState> LoadAsync(CancellationToken cancellationToken)
    {
        var artifacts = new Dictionary<Guid, VoiceSynthesisCheckpointEntry>();
        var providers = new Dictionary<Guid, VoiceSynthesisCheckpointEntry>();
        if (!File.Exists(_path))
        {
            return new VoiceSynthesisCheckpointState(artifacts, providers);
        }

        await using var stream = new FileStream(
            _path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            64 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            VoiceSynthesisCheckpointEntry? entry;
            try
            {
                entry = JsonSerializer.Deserialize<VoiceSynthesisCheckpointEntry>(line, JsonOptions);
            }
            catch (JsonException)
            {
                // A process can stop between writing bytes and flushing the final line.
                // Earlier complete journal records remain valid and recoverable.
                continue;
            }

            if (entry is null || entry.SynthesisRequestId == Guid.Empty)
            {
                continue;
            }

            if (string.Equals(entry.Kind, ArtifactKind, StringComparison.Ordinal))
            {
                artifacts[entry.SynthesisRequestId] = entry;
                providers.Remove(entry.SynthesisRequestId);
            }
            else if (string.Equals(entry.Kind, ProviderKind, StringComparison.Ordinal))
            {
                providers[entry.SynthesisRequestId] = entry;
            }
        }

        return new VoiceSynthesisCheckpointState(artifacts, providers);
    }

    public Task AppendArtifactAsync(
        Guid synthesisRequestId,
        string fingerprint,
        LocalMediaReference artifact,
        CancellationToken cancellationToken) =>
        AppendAsync(new VoiceSynthesisCheckpointEntry(
            ArtifactKind,
            synthesisRequestId,
            fingerprint,
            Artifact: artifact,
            RecordedAtUtc: DateTime.UtcNow), cancellationToken);

    public Task AppendProviderAsync(
        Guid synthesisRequestId,
        string fingerprint,
        string? providerRequestId,
        string? resultUrl,
        CancellationToken cancellationToken) =>
        AppendAsync(new VoiceSynthesisCheckpointEntry(
            ProviderKind,
            synthesisRequestId,
            fingerprint,
            ProviderRequestId: providerRequestId,
            ResultUrl: resultUrl,
            RecordedAtUtc: DateTime.UtcNow), cancellationToken);

    public async Task DeleteAsync()
    {
        await _appendGate.WaitAsync(CancellationToken.None);
        try
        {
            if (File.Exists(_path))
            {
                File.Delete(_path);
            }
        }
        finally
        {
            _appendGate.Release();
        }
    }

    private async Task AppendAsync(
        VoiceSynthesisCheckpointEntry entry,
        CancellationToken cancellationToken)
    {
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(entry, JsonOptions) + Environment.NewLine);
        await _appendGate.WaitAsync(cancellationToken);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            await using var stream = new FileStream(
                _path,
                FileMode.Append,
                FileAccess.Write,
                FileShare.Read,
                16 * 1024,
                FileOptions.Asynchronous | FileOptions.WriteThrough);
            await stream.WriteAsync(bytes, cancellationToken);
            await stream.FlushAsync(cancellationToken);
            stream.Flush(flushToDisk: true);
        }
        finally
        {
            _appendGate.Release();
        }
    }

    public ValueTask DisposeAsync()
    {
        _appendGate.Dispose();
        return ValueTask.CompletedTask;
    }
}

internal sealed record VoiceSynthesisCheckpointEntry(
    string Kind,
    Guid SynthesisRequestId,
    string Fingerprint,
    LocalMediaReference? Artifact = null,
    string? ProviderRequestId = null,
    string? ResultUrl = null,
    DateTime? RecordedAtUtc = null);

internal sealed class VoiceSynthesisCheckpointState(
    IReadOnlyDictionary<Guid, VoiceSynthesisCheckpointEntry> artifacts,
    IReadOnlyDictionary<Guid, VoiceSynthesisCheckpointEntry> providers)
{
    public LocalMediaReference? FindArtifact(Guid synthesisRequestId, string fingerprint) =>
        artifacts.TryGetValue(synthesisRequestId, out var entry)
            && string.Equals(entry.Fingerprint, fingerprint, StringComparison.Ordinal)
            ? entry.Artifact
            : null;

    public VoiceProviderCheckpointState? FindProvider(Guid synthesisRequestId, string fingerprint) =>
        providers.TryGetValue(synthesisRequestId, out var entry)
            && string.Equals(entry.Fingerprint, fingerprint, StringComparison.Ordinal)
            && !string.IsNullOrWhiteSpace(entry.ResultUrl)
                ? new VoiceProviderCheckpointState(entry.ProviderRequestId, entry.ResultUrl)
                : null;
}

internal sealed record VoiceProviderCheckpointState(string? RequestId, string ResultUrl);
