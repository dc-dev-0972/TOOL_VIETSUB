using System.Security.Cryptography;
using Microsoft.Extensions.Options;

namespace TOOL_VIETSUB.Showcase;

public sealed class ShowcaseMediaStorage
{
    private readonly long _maxVideoBytes;
    private readonly long _maxPosterBytes;
    private readonly string _videoDirectory;
    private readonly string _posterDirectory;

    public ShowcaseMediaStorage(
        IOptions<ShowcaseMediaOptions> options,
        IWebHostEnvironment environment)
    {
        var configuredRoot = options.Value.RootDirectory;
        var root = string.IsNullOrWhiteSpace(configuredRoot)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "TOOL_VIETSUB_SERVER",
                "ShowcaseMedia")
            : Path.IsPathRooted(configuredRoot)
                ? configuredRoot
                : Path.Combine(environment.ContentRootPath, configuredRoot);
        root = Path.GetFullPath(root);
        _videoDirectory = Path.Combine(root, "videos");
        _posterDirectory = Path.Combine(root, "posters");
        _maxVideoBytes = options.Value.MaxVideoBytes;
        _maxPosterBytes = options.Value.MaxPosterBytes;
        Directory.CreateDirectory(_videoDirectory);
        Directory.CreateDirectory(_posterDirectory);
    }

    public Task<StoredShowcaseMedia> SaveVideoAsync(
        Stream source,
        long declaredLength,
        CancellationToken cancellationToken) =>
        SaveAsync(source, declaredLength, _videoDirectory, _maxVideoBytes, isPoster: false, cancellationToken);

    public Task<StoredShowcaseMedia> SavePosterAsync(
        Stream source,
        long declaredLength,
        CancellationToken cancellationToken) =>
        SaveAsync(source, declaredLength, _posterDirectory, _maxPosterBytes, isPoster: true, cancellationToken);

    public string GetVideoPath(string storedFileName) => ResolveStoredPath(_videoDirectory, storedFileName);

    public string GetPosterPath(string storedFileName) => ResolveStoredPath(_posterDirectory, storedFileName);

    public void DeleteVideo(string? storedFileName) => Delete(GetVideoPathIfPresent(storedFileName));

    public void DeletePoster(string? storedFileName) => Delete(GetPosterPathIfPresent(storedFileName));

    private static async Task<StoredShowcaseMedia> SaveAsync(
        Stream source,
        long declaredLength,
        string directory,
        long maximumBytes,
        bool isPoster,
        CancellationToken cancellationToken)
    {
        if (declaredLength <= 0)
        {
            throw new ShowcaseMediaException("SHOWCASE_MEDIA_EMPTY", "File tải lên đang trống.");
        }
        if (declaredLength > maximumBytes)
        {
            throw new ShowcaseMediaException(
                "SHOWCASE_MEDIA_TOO_LARGE",
                isPoster ? "Ảnh đại diện vượt quá dung lượng cho phép." : "Video vượt quá dung lượng cho phép.");
        }

        var temporaryPath = Path.Combine(directory, $"upload-{Guid.NewGuid():N}.partial");
        var header = new byte[16];
        var headerLength = 0;
        long totalBytes = 0;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        try
        {
            await using (var output = new FileStream(
                temporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 128 * 1024,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                var buffer = new byte[128 * 1024];
                while (true)
                {
                    var read = await source.ReadAsync(buffer, cancellationToken);
                    if (read == 0) break;
                    totalBytes += read;
                    if (totalBytes > maximumBytes)
                    {
                        throw new ShowcaseMediaException(
                            "SHOWCASE_MEDIA_TOO_LARGE",
                            isPoster ? "Ảnh đại diện vượt quá dung lượng cho phép." : "Video vượt quá dung lượng cho phép.");
                    }

                    if (headerLength < header.Length)
                    {
                        var headerCopyLength = Math.Min(read, header.Length - headerLength);
                        buffer.AsSpan(0, headerCopyLength).CopyTo(header.AsSpan(headerLength));
                        headerLength += headerCopyLength;
                    }
                    hash.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                }
                await output.FlushAsync(cancellationToken);
            }

            if (totalBytes != declaredLength)
            {
                throw new ShowcaseMediaException(
                    "SHOWCASE_MEDIA_LENGTH_MISMATCH",
                    "Kích thước file tải lên không khớp với dữ liệu đã nhận.");
            }

            var mediaType = isPoster
                ? DetectPosterType(header.AsSpan(0, headerLength))
                : DetectVideoType(header.AsSpan(0, headerLength));
            if (mediaType is null)
            {
                throw new ShowcaseMediaException(
                    "SHOWCASE_MEDIA_TYPE_INVALID",
                    isPoster
                        ? "Ảnh đại diện phải là JPEG, PNG hoặc WebP hợp lệ."
                        : "Video phải là MP4 hoặc WebM hợp lệ.");
            }

            var storedFileName = $"{Guid.NewGuid():N}{mediaType.Extension}";
            var destinationPath = Path.Combine(directory, storedFileName);
            File.Move(temporaryPath, destinationPath, overwrite: false);
            return new StoredShowcaseMedia(
                storedFileName,
                mediaType.ContentType,
                totalBytes,
                Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant());
        }
        catch
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            throw;
        }
    }

    private static ShowcaseMediaType? DetectVideoType(ReadOnlySpan<byte> header)
    {
        if (header.Length >= 12
            && header[4] == (byte)'f'
            && header[5] == (byte)'t'
            && header[6] == (byte)'y'
            && header[7] == (byte)'p')
        {
            return new(".mp4", "video/mp4");
        }
        if (header.Length >= 4
            && header[0] == 0x1A
            && header[1] == 0x45
            && header[2] == 0xDF
            && header[3] == 0xA3)
        {
            return new(".webm", "video/webm");
        }
        return null;
    }

    private static ShowcaseMediaType? DetectPosterType(ReadOnlySpan<byte> header)
    {
        if (header.Length >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF)
        {
            return new(".jpg", "image/jpeg");
        }
        if (header.Length >= 8
            && header[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }))
        {
            return new(".png", "image/png");
        }
        if (header.Length >= 12
            && header[..4].SequenceEqual("RIFF"u8)
            && header.Slice(8, 4).SequenceEqual("WEBP"u8))
        {
            return new(".webp", "image/webp");
        }
        return null;
    }

    private static string ResolveStoredPath(string root, string storedFileName)
    {
        if (string.IsNullOrWhiteSpace(storedFileName)
            || !string.Equals(Path.GetFileName(storedFileName), storedFileName, StringComparison.Ordinal))
        {
            throw new InvalidDataException("Tên file showcase không hợp lệ.");
        }
        var candidate = Path.GetFullPath(Path.Combine(root, storedFileName));
        var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        if (!candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Đường dẫn file showcase không hợp lệ.");
        }
        return candidate;
    }

    private string? GetVideoPathIfPresent(string? storedFileName) =>
        string.IsNullOrWhiteSpace(storedFileName) ? null : GetVideoPath(storedFileName);

    private string? GetPosterPathIfPresent(string? storedFileName) =>
        string.IsNullOrWhiteSpace(storedFileName) ? null : GetPosterPath(storedFileName);

    private static void Delete(string? path)
    {
        try
        {
            if (path is not null && File.Exists(path)) File.Delete(path);
        }
        catch (IOException)
        {
            // A later cleanup pass can retry files that are temporarily in use.
        }
        catch (UnauthorizedAccessException)
        {
            // Keep the database operation successful and report cleanup through logs.
        }
    }

    private sealed record ShowcaseMediaType(string Extension, string ContentType);
}

public sealed record StoredShowcaseMedia(
    string StoredFileName,
    string ContentType,
    long SizeBytes,
    string Sha256);

public sealed class ShowcaseMediaException(string code, string message) : InvalidOperationException(message)
{
    public string Code { get; } = code;
}
