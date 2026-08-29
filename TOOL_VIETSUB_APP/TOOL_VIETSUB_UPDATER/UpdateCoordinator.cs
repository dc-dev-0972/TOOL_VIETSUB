using System.Diagnostics;
using System.Text.Json;
using TOOL_VIETSUB_APP.Core;

namespace TOOL_VIETSUB_APP.TOOL_VIETSUB_UPDATER;

public sealed class UpdateCoordinator : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };
    private readonly UpdateApiClient _apiClient;
    private readonly UpdatePackageDownloader _downloader;
    private readonly SemaphoreSlim _operationLock = new(1, 1);
    private readonly string _updatesDirectory;
    private readonly string _pendingStatePath;
    private CancellationTokenSource? _downloadCancellation;
    private AppUpdateManifest? _manifest;
    private string? _installerPath;
    private bool _disposed;

    public UpdateCoordinator(AppPaths paths, UpdateApiClient? apiClient = null)
    {
        _apiClient = apiClient ?? new UpdateApiClient();
        _updatesDirectory = Path.Combine(paths.RootDirectory, "Updates");
        _pendingStatePath = Path.Combine(_updatesDirectory, "pending-update.json");
        Directory.CreateDirectory(_updatesDirectory);
        _downloader = new UpdatePackageDownloader(
            _apiClient.HttpClient,
            _apiClient.BaseUri,
            _updatesDirectory);
        State = new AppUpdateViewState(
            "idle",
            UpdateApiClient.CurrentVersion,
            null,
            false,
            false,
            0,
            0,
            0,
            null,
            null,
            "Chưa kiểm tra bản cập nhật.");
        ReconcilePendingUpdate();
    }

    public event EventHandler<AppUpdateViewState>? StateChanged;

    public AppUpdateViewState State { get; private set; }

    public async Task CheckAsync(bool userInitiated, CancellationToken cancellationToken)
    {
        await _operationLock.WaitAsync(cancellationToken);
        try
        {
            ThrowIfDisposed();
            SetState(State with
            {
                Status = "checking",
                ErrorCode = null,
                Message = "Đang kiểm tra bản cập nhật...",
            });

            var manifest = await _apiClient.GetLatestAsync(cancellationToken);
            if (manifest is null)
            {
                _manifest = null;
                _installerPath = null;
                SetCurrent("Bạn đang dùng phiên bản mới nhất.");
                return;
            }

            AppUpdateSecurity.ValidateManifest(manifest, _apiClient.BaseUri);
            var currentVersion = SemanticVersion.Parse(UpdateApiClient.CurrentVersion);
            var latestVersion = SemanticVersion.Parse(manifest.Version);
            if (latestVersion.CompareTo(currentVersion) <= 0)
            {
                _manifest = null;
                _installerPath = null;
                SetCurrent("Bạn đang dùng phiên bản mới nhất.");
                return;
            }

            _manifest = manifest;
            _installerPath = null;
            var mandatory = manifest.Mandatory
                || (manifest.MinimumVersion is not null
                    && currentVersion.CompareTo(SemanticVersion.Parse(manifest.MinimumVersion)) < 0);
            SetState(new AppUpdateViewState(
                "available",
                UpdateApiClient.CurrentVersion,
                manifest.Version,
                true,
                mandatory,
                0,
                0,
                manifest.InstallerSizeBytes,
                manifest.ReleaseNotes,
                null,
                mandatory
                    ? "Có bản cập nhật bắt buộc trước khi tiếp tục sử dụng."
                    : "Có bản cập nhật mới sẵn sàng tải xuống."));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (userInitiated)
            {
                SetError("UPDATE_CANCELLED", "Đã hủy kiểm tra bản cập nhật.");
            }
        }
        catch (Exception exception)
        {
            SetError("UPDATE_CHECK_FAILED", exception.Message);
        }
        finally
        {
            _operationLock.Release();
        }
    }

    public async Task DownloadAsync(CancellationToken cancellationToken)
    {
        await _operationLock.WaitAsync(cancellationToken);
        try
        {
            ThrowIfDisposed();
            var manifest = _manifest
                ?? throw new InvalidOperationException("Chưa có bản cập nhật để tải xuống.");
            _downloadCancellation?.Dispose();
            _downloadCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            SetState(State with
            {
                Status = "downloading",
                ProgressPercent = 0,
                BytesDownloaded = 0,
                TotalBytes = manifest.InstallerSizeBytes,
                ErrorCode = null,
                Message = "Đang tải bộ cài cập nhật...",
            });

            var progress = new Progress<(long BytesDownloaded, long TotalBytes)>(value =>
            {
                var percent = value.TotalBytes <= 0
                    ? 0
                    : (int)Math.Clamp(value.BytesDownloaded * 100 / value.TotalBytes, 0, 100);
                SetState(State with
                {
                    Status = "downloading",
                    ProgressPercent = percent,
                    BytesDownloaded = value.BytesDownloaded,
                    TotalBytes = value.TotalBytes,
                    Message = $"Đang tải bộ cài... {percent}%",
                });
            });
            _installerPath = await _downloader.DownloadAsync(
                manifest,
                progress,
                _downloadCancellation.Token);
            SetState(State with
            {
                Status = "ready",
                ProgressPercent = 100,
                BytesDownloaded = manifest.InstallerSizeBytes,
                Message = "Bộ cài đã được xác minh và sẵn sàng cài đặt.",
            });
        }
        catch (OperationCanceledException)
        {
            SetState(State with
            {
                Status = "available",
                ErrorCode = null,
                Message = "Đã tạm dừng tải. Lần sau ứng dụng sẽ tải tiếp.",
            });
        }
        catch (Exception exception)
        {
            SetError("UPDATE_DOWNLOAD_FAILED", exception.Message);
        }
        finally
        {
            _downloadCancellation?.Dispose();
            _downloadCancellation = null;
            _operationLock.Release();
        }
    }

    public void CancelDownload() => _downloadCancellation?.Cancel();

    public void ReportInstallPreparationFailure(string message) =>
        SetError("UPDATE_INSTALL_PREPARATION_FAILED", message);

    public async Task<bool> LaunchInstallerAsync(CancellationToken cancellationToken)
    {
        await _operationLock.WaitAsync(cancellationToken);
        try
        {
            ThrowIfDisposed();
            var manifest = _manifest
                ?? throw new InvalidOperationException("Thông tin bản cập nhật không còn khả dụng.");
            var installerPath = _installerPath;
            if (string.IsNullOrWhiteSpace(installerPath))
            {
                throw new InvalidOperationException("Bộ cài cập nhật chưa được tải xong.");
            }

            await AppUpdateSecurity.VerifyFileAsync(installerPath, manifest, cancellationToken);
            WritePendingState(new PendingUpdateRecord(
                manifest.Version,
                installerPath,
                DateTimeOffset.UtcNow));
            SetState(State with
            {
                Status = "installing",
                ErrorCode = null,
                Message = "Đang mở bộ cài. Ứng dụng sẽ đóng để hoàn tất cập nhật.",
            });

            var logPath = Path.Combine(_updatesDirectory, $"setup-{manifest.Version}.log");
            Process.Start(new ProcessStartInfo
            {
                FileName = installerPath,
                Arguments = $"/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /RESTARTAPPLICATIONS /LOG=\"{logPath}\"",
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(installerPath)!,
            });
            return true;
        }
        catch (Exception exception)
        {
            TryDelete(_pendingStatePath);
            SetError("UPDATE_INSTALL_FAILED", exception.Message);
            return false;
        }
        finally
        {
            _operationLock.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _downloadCancellation?.Cancel();
        _downloadCancellation?.Dispose();
        _apiClient.Dispose();
    }

    private void ReconcilePendingUpdate()
    {
        if (!File.Exists(_pendingStatePath)) return;
        try
        {
            var pending = JsonSerializer.Deserialize<PendingUpdateRecord>(
                File.ReadAllText(_pendingStatePath),
                JsonOptions);
            if (pending is null) return;
            var current = SemanticVersion.Parse(UpdateApiClient.CurrentVersion);
            if (current.CompareTo(SemanticVersion.Parse(pending.Version)) >= 0)
            {
                TryDelete(pending.InstallerPath);
                TryDelete(_pendingStatePath);
                State = State with
                {
                    Status = "current",
                    Message = $"Đã cập nhật thành công lên phiên bản {UpdateApiClient.CurrentVersion}.",
                };
            }
            else
            {
                State = State with
                {
                    Status = "error",
                    ErrorCode = "UPDATE_PREVIOUS_INSTALL_INCOMPLETE",
                    Message = "Lần cài đặt cập nhật trước chưa hoàn tất. Bạn có thể kiểm tra và thử lại.",
                };
            }
        }
        catch (Exception)
        {
            TryDelete(_pendingStatePath);
        }
    }

    private void WritePendingState(PendingUpdateRecord pending)
    {
        var tempPath = _pendingStatePath + ".tmp";
        File.WriteAllText(tempPath, JsonSerializer.Serialize(pending, JsonOptions));
        File.Move(tempPath, _pendingStatePath, overwrite: true);
    }

    private void SetCurrent(string message)
    {
        SetState(new AppUpdateViewState(
            "current",
            UpdateApiClient.CurrentVersion,
            null,
            false,
            false,
            100,
            0,
            0,
            null,
            null,
            message));
    }

    private void SetError(string errorCode, string message)
    {
        SetState(State with
        {
            Status = "error",
            ErrorCode = errorCode,
            Message = message,
        });
    }

    private void SetState(AppUpdateViewState state)
    {
        State = state;
        StateChanged?.Invoke(this, state);
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (IOException)
        {
            // Cleanup is best effort and will be retried on a later startup.
        }
        catch (UnauthorizedAccessException)
        {
            // Cleanup is best effort and will be retried on a later startup.
        }
    }
}
