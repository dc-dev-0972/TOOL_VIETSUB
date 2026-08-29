using System.Net;
using System.Net.Http.Headers;

namespace TOOL_VIETSUB_APP.TOOL_VIETSUB_UPDATER;

public sealed class UpdatePackageDownloader(HttpClient httpClient, Uri apiBaseUri, string updatesDirectory)
{
    public async Task<string> DownloadAsync(
        AppUpdateManifest manifest,
        IProgress<(long BytesDownloaded, long TotalBytes)>? progress,
        CancellationToken cancellationToken)
    {
        var packageUri = AppUpdateSecurity.ResolvePackageUri(apiBaseUri, manifest.InstallerUrl);
        var versionDirectory = Path.GetFullPath(Path.Combine(updatesDirectory, manifest.Version));
        Directory.CreateDirectory(versionDirectory);
        var destinationPath = Path.GetFullPath(Path.Combine(versionDirectory, manifest.InstallerFileName));
        EnsureWithin(versionDirectory, destinationPath);

        if (File.Exists(destinationPath))
        {
            try
            {
                await AppUpdateSecurity.VerifyFileAsync(destinationPath, manifest, cancellationToken);
                progress?.Report((manifest.InstallerSizeBytes, manifest.InstallerSizeBytes));
                return destinationPath;
            }
            catch (InvalidDataException)
            {
                File.Delete(destinationPath);
            }
        }

        var partialPath = destinationPath + ".partial";
        if (File.Exists(partialPath) && new FileInfo(partialPath).Length > manifest.InstallerSizeBytes)
        {
            File.Delete(partialPath);
        }

        await DownloadPartialAsync(packageUri, partialPath, manifest, progress, cancellationToken);
        try
        {
            await AppUpdateSecurity.VerifyFileAsync(partialPath, manifest, cancellationToken);
        }
        catch
        {
            File.Delete(partialPath);
            throw;
        }

        File.Move(partialPath, destinationPath, overwrite: false);
        return destinationPath;
    }

    private async Task DownloadPartialAsync(
        Uri packageUri,
        string partialPath,
        AppUpdateManifest manifest,
        IProgress<(long BytesDownloaded, long TotalBytes)>? progress,
        CancellationToken cancellationToken)
    {
        var existingLength = File.Exists(partialPath) ? new FileInfo(partialPath).Length : 0L;
        using var request = new HttpRequestMessage(HttpMethod.Get, packageUri);
        if (existingLength > 0)
        {
            request.Headers.Range = new RangeHeaderValue(existingLength, null);
        }

        using var response = await httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable && existingLength > 0)
        {
            File.Delete(partialPath);
            await DownloadPartialAsync(packageUri, partialPath, manifest, progress, cancellationToken);
            return;
        }

        response.EnsureSuccessStatusCode();
        var append = existingLength > 0 && response.StatusCode == HttpStatusCode.PartialContent;
        if (append && response.Content.Headers.ContentRange?.From != existingLength)
        {
            throw new InvalidDataException("Máy chủ trả về vị trí tiếp tục tải không hợp lệ.");
        }

        var bytesDownloaded = append ? existingLength : 0L;
        var responseLength = response.Content.Headers.ContentLength;
        if (responseLength is > 0
            && bytesDownloaded + responseLength.Value > manifest.InstallerSizeBytes)
        {
            throw new InvalidDataException("Máy chủ trả về bộ cài lớn hơn manifest.");
        }

        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
        await using var output = new FileStream(
            partialPath,
            append ? FileMode.Append : FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 128 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        var buffer = new byte[128 * 1024];
        while (true)
        {
            var read = await input.ReadAsync(buffer, cancellationToken);
            if (read == 0) break;
            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            bytesDownloaded += read;
            if (bytesDownloaded > manifest.InstallerSizeBytes)
            {
                throw new InvalidDataException("Dữ liệu bộ cài vượt quá kích thước cho phép.");
            }

            progress?.Report((bytesDownloaded, manifest.InstallerSizeBytes));
        }

        await output.FlushAsync(cancellationToken);
        if (bytesDownloaded != manifest.InstallerSizeBytes)
        {
            throw new IOException("Kết nối tải bộ cài kết thúc trước khi nhận đủ dữ liệu.");
        }
    }

    private static void EnsureWithin(string root, string candidate)
    {
        var prefix = root.EndsWith(Path.DirectorySeparatorChar)
            ? root
            : root + Path.DirectorySeparatorChar;
        if (!candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Đường dẫn lưu bộ cài không hợp lệ.");
        }
    }
}
