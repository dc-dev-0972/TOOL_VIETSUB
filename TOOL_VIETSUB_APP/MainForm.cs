using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using TOOL_VIETSUB_APP.Api;
using TOOL_VIETSUB_APP.Core;
using TOOL_VIETSUB_APP.Jobs;
using TOOL_VIETSUB_APP.LocalAi;
using TOOL_VIETSUB_APP.Media;
using TOOL_VIETSUB_APP.Playback;
using TOOL_VIETSUB_APP.Subtitles;
using TOOL_VIETSUB_APP.TOOL_VIETSUB_UPDATER;

namespace TOOL_VIETSUB_APP;

public sealed class MainForm : Form
{
    private const int WmNcHitTest = 0x0084;
    private const int WmNcLeftButtonDown = 0x00A1;
    private const int HtCaption = 0x0002;
    private const int HtLeft = 10;
    private const int HtRight = 11;
    private const int HtTop = 12;
    private const int HtTopLeft = 13;
    private const int HtTopRight = 14;
    private const int HtBottom = 15;
    private const int HtBottomLeft = 16;
    private const int HtBottomRight = 17;
    private const int ResizeGrip = 7;
    private const int WsMinimizeBox = 0x00020000;
    private const int MaximumRenderRecoveriesPerMinute = 3;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwcpDoNotRound = 1;
    private const int DwmwcpRound = 2;
    private const int BoundsAnimationTickMs = 15;
    private const int AuthBoundsAnimationDurationMs = 190;
    private static readonly Size StudioMinimumSize = new(1180, 720);
    private static readonly Size StudioDefaultSize = new(1480, 860);
    private static readonly Size AuthMinimumSize = new(310, 240);
    private static readonly Size AuthDefaultSize = new(348, 282);
    private static readonly Color DarkWindowBackColor = Color.FromArgb(14, 14, 17);
    private static readonly Color LightWindowBackColor = Color.FromArgb(244, 245, 247);
    private static readonly Color DarkAuthWindowBackColor = Color.FromArgb(16, 30, 39);
    private static readonly Color LightAuthWindowBackColor = Color.FromArgb(242, 249, 252);
    private const string AppHostName = "app.vietsub.local";
    private const string MediaHostName = "media.vietsub.local";
    private const string DetachedPanelHostPath = "/index.html";

    private static readonly object WebViewLogSync = new();
    private readonly object _webViewRecoverySync = new();
    private readonly WebViewRenderingConfiguration _webViewRenderingConfiguration =
        WebViewRenderingPolicy.Resolve(Environment.GetEnvironmentVariable(
            WebViewRenderingPolicy.EnvironmentVariableName));
    private WebView2 _webView;
    private CoreWebView2Environment? _webViewEnvironment;
    private readonly AuthSessionManager _authSessionManager = new();
    private readonly DesktopWorkspaceCoordinator _workspaceCoordinator;
    private readonly UpdateCoordinator _updateCoordinator;
    private readonly FfmpegRuntimeProvisioner _ffmpegProvisioner;
    private readonly TimelineThumbnailService _timelineThumbnails;
    private readonly ProjectCoverThumbnailService _coverThumbnails;
    private readonly CancellationTokenSource _lifetimeCancellation = new();
    private readonly System.Windows.Forms.Timer _sessionTimer;
    private readonly System.Windows.Forms.Timer _boundsAnimationTimer;
    private readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);
    private readonly UiModalOperationDispatcher _modalDispatcher;
    private readonly Dictionary<string, DetachedPanelForm> _detachedPanels =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Rectangle> _panelDockTargets =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly DetachedPanelBoundsStore _detachedPanelBoundsStore = new();
    private readonly SemaphoreSlim _purchaseStatusGate = new(1, 1);
    private Rectangle _mainWindowRestoreBounds;
    private Rectangle _studioRestoreBounds;
    private Rectangle _boundsAnimationStart;
    private Rectangle _boundsAnimationTarget;
    private long _boundsAnimationStartedTick;
    private int _boundsAnimationDurationMs = AuthBoundsAnimationDurationMs;
    private Size _lastAuthLogicalSize = AuthDefaultSize;
    private bool _isMainWindowMaximized;
    private bool _isAuthWindowMode = true;
    private bool _isLightTheme;
    private bool _authInitialized;
    private bool _shutdownStarted;
    private bool _shutdownCompleted;
    private int _aiStorageChangeActive;
    private int _webViewRecoveryQueued;
    private int _renderRecoveryCount;
    private DateTimeOffset _renderRecoveryWindowStarted;
    private CancellationTokenSource? _ffmpegInstallCancellation;
    private Task? _ffmpegInstallTask;
    private PendingVideoImport? _pendingVideoImport;

    public MainForm()
    {
        _workspaceCoordinator = new DesktopWorkspaceCoordinator(_authSessionManager);
        _updateCoordinator = new UpdateCoordinator(new AppPaths());
        _updateCoordinator.StateChanged += (_, state) => PostFromAnyThread(new
        {
            type = "app:update:state",
            state,
        });
        _ffmpegProvisioner = new FfmpegRuntimeProvisioner(new AppPaths());
        _timelineThumbnails = new TimelineThumbnailService(
            new AppPaths(),
            () => _ffmpegProvisioner.GetStatus().FfmpegPath);
        _timelineThumbnails.ThumbnailReady += (_, thumbnail) => PostFromAnyThread(new
        {
            type = "timeline:thumbnail:ready",
            sourceSha256 = thumbnail.SourceSha256,
            index = thumbnail.Index,
            url = thumbnail.Url,
        });
        _timelineThumbnails.ThumbnailFailed += (_, thumbnail) => PostFromAnyThread(new
        {
            type = "timeline:thumbnail:failed",
            sourceSha256 = thumbnail.SourceSha256,
            index = thumbnail.Index,
        });
        _coverThumbnails = new ProjectCoverThumbnailService(
            new AppPaths(),
            () => _ffmpegProvisioner.GetStatus().FfmpegPath);
        _coverThumbnails.CoverReady += (_, cover) => PostFromAnyThread(new
        {
            type = "home:thumbnail:ready",
            projectId = cover.ProjectId,
            sourceSha256 = cover.SourceSha256,
            url = cover.Url,
        });
        _workspaceCoordinator.ImportProgressChanged += (_, progress) => PostMessage(new
        {
            type = "video:import:progress",
            progress,
        });
        _workspaceCoordinator.JobChanged += (_, job) =>
        {
            if (job.JobType == "EXPORT_VIDEO_LOCAL")
            {
                var paused = job.Status is LocalJobStatus.Pending or LocalJobStatus.Running;
                _timelineThumbnails.SetResourcePaused(paused);
                _coverThumbnails.SetResourcePaused(paused);
            }
            var currentProjectId = _workspaceCoordinator.CurrentProject?.ProjectId;
            var jobProjectId = job.ProjectId == Guid.Empty ? currentProjectId : job.ProjectId;
            PostFromAnyThread(new
            {
                type = "job:changed",
                job,
                projectId = jobProjectId,
            }, includeProjectState: jobProjectId == currentProjectId
                && job.Status is (LocalJobStatus.Completed or LocalJobStatus.Failed));
        };
        _workspaceCoordinator.ModelDownloadProgressChanged += (_, progress) => PostFromAnyThread(new
        {
            type = "model:download:progress",
            progress,
        });
        _workspaceCoordinator.RuntimeProgressChanged += (_, progress) => PostFromAnyThread(new
        {
            type = "runtime:install:progress",
            progress,
        });
        Text = "TOOL VIETSUB";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = AuthMinimumSize;
        Size = AuthDefaultSize;
        BackColor = DarkWindowBackColor;
        FormBorderStyle = FormBorderStyle.None;
        KeyPreview = true;

        _webView = CreateWebViewControl();

        Controls.Add(_webView);
        _modalDispatcher = new UiModalOperationDispatcher(
            callback => BeginInvoke(new Action(() => _ = callback())),
            () => IsHandleCreated && !IsDisposed && !Disposing && !_shutdownStarted);
        _sessionTimer = new System.Windows.Forms.Timer { Interval = 60_000 };
        _sessionTimer.Tick += OnSessionTimerTick;
        _boundsAnimationTimer = new System.Windows.Forms.Timer { Interval = BoundsAnimationTickMs };
        _boundsAnimationTimer.Tick += OnBoundsAnimationTick;
        BackColor = ResolveWindowBackColor();
        Shown += OnShown;
        FormClosing += OnFormClosing;
        FormClosed += OnFormClosed;
    }

    private Color ResolveWindowBackColor()
    {
        if (_isAuthWindowMode)
        {
            return _isLightTheme ? LightAuthWindowBackColor : DarkAuthWindowBackColor;
        }

        return _isLightTheme ? LightWindowBackColor : DarkWindowBackColor;
    }

    private void SyncWindowBackColor()
    {
        var backColor = ResolveWindowBackColor();
        BackColor = backColor;
        _webView.BackColor = backColor;
        _webView.DefaultBackgroundColor = backColor;
    }

    private WebView2 CreateWebViewControl()
    {
        var backColor = ResolveWindowBackColor();
        return new WebView2
        {
            Dock = DockStyle.Fill,
            BackColor = backColor,
            DefaultBackgroundColor = backColor,
        };
    }

    private void ApplyWindowTheme(JsonElement payload)
    {
        var theme = payload.TryGetProperty("theme", out var themeElement)
            ? themeElement.GetString()
            : null;
        _isLightTheme = string.Equals(theme, "light", StringComparison.OrdinalIgnoreCase);

        SyncWindowBackColor();

        foreach (var panelForm in _detachedPanels.Values)
        {
            if (!panelForm.IsDisposed && !panelForm.Disposing)
            {
                panelForm.ApplyTheme(_isLightTheme);
            }
        }
    }

    private async void OnShown(object? sender, EventArgs e)
    {
        Shown -= OnShown;

        try
        {
            await InitializeWebViewAsync();
        }
        catch (Exception exception)
        {
            ShowStartupError(exception);
        }
    }

    private async Task InitializeWebViewAsync()
    {
        var webRoot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        var indexPath = Path.Combine(webRoot, "index.html");

        if (!File.Exists(indexPath))
        {
            throw new FileNotFoundException(
                "Không tìm thấy giao diện WebView2. Hãy build lại TOOL_VIETSUB_APP.",
                indexPath);
        }

        var userDataFolder = Path.Combine(AppPaths.ResolveDefaultRootDirectory(), "WebView2");

        Directory.CreateDirectory(userDataFolder);

        var environmentOptions = new CoreWebView2EnvironmentOptions(
            additionalBrowserArguments: _webViewRenderingConfiguration.AdditionalBrowserArguments);
        var environment = await CoreWebView2Environment.CreateAsync(
            browserExecutableFolder: null,
            userDataFolder: userDataFolder,
            options: environmentOptions);
        _webViewEnvironment = environment;
        environment.BrowserProcessExited += OnWebViewBrowserProcessExited;
        AppendWebViewDiagnostic("environment-created", new
        {
            compositionMode = _webViewRenderingConfiguration.Mode,
            browserArguments = _webViewRenderingConfiguration.AdditionalBrowserArguments,
        });

        await _webView.EnsureCoreWebView2Async(environment);

        var core = _webView.CoreWebView2;
        core.SetVirtualHostNameToFolderMapping(
            AppHostName,
            webRoot,
            CoreWebView2HostResourceAccessKind.DenyCors);
        core.AddWebResourceRequestedFilter(
            $"https://{MediaHostName}/video*",
            CoreWebView2WebResourceContext.All);
        core.AddWebResourceRequestedFilter(
            $"https://{MediaHostName}/voice*",
            CoreWebView2WebResourceContext.All);
        core.AddWebResourceRequestedFilter(
            $"https://{MediaHostName}/background-music*",
            CoreWebView2WebResourceContext.All);
        core.AddWebResourceRequestedFilter(
            $"https://{MediaHostName}/thumbnail/*",
            CoreWebView2WebResourceContext.Image);
        core.AddWebResourceRequestedFilter(
            $"https://{MediaHostName}/project-thumbnail/*",
            CoreWebView2WebResourceContext.Image);
        core.WebResourceRequested += OnMediaResourceRequested;

        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
#if DEBUG
        core.Settings.AreDevToolsEnabled = true;
        core.Settings.AreBrowserAcceleratorKeysEnabled = true;
#else
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
#endif
        core.WebMessageReceived += OnWebMessageReceived;
        core.ProcessFailed += OnWebViewProcessFailed;
        core.NavigationStarting += (_, args) =>
        {
            if (!Uri.TryCreate(args.Uri, UriKind.Absolute, out var uri)
                || !string.Equals(uri.Host, AppHostName, StringComparison.OrdinalIgnoreCase))
            {
                args.Cancel = true;
            }
        };
        core.NewWindowRequested += OnNewWindowRequested;
        core.NavigationCompleted += (_, _) => SendWindowState();

        var uiVersion = File.GetLastWriteTimeUtc(indexPath).Ticks;
        _webView.Source = new Uri($"https://{AppHostName}/index.html?v={uiVersion}");
    }

    private void OnWebViewProcessFailed(
        object? sender,
        CoreWebView2ProcessFailedEventArgs eventArgs)
    {
        AppendWebViewDiagnostic("process-failed", new
        {
            kind = eventArgs.ProcessFailedKind.ToString(),
            reason = eventArgs.Reason.ToString(),
            eventArgs.ExitCode,
            eventArgs.ProcessDescription,
            eventArgs.FailureSourceModulePath,
        });

        if (eventArgs.ProcessFailedKind != CoreWebView2ProcessFailedKind.RenderProcessExited
            || IsDisposed
            || Disposing)
        {
            return;
        }

        if (!TryReserveRenderRecovery())
        {
            AppendWebViewDiagnostic("render-recovery-suppressed", new
            {
                maximumAttempts = MaximumRenderRecoveriesPerMinute,
            });
            PostFromAnyThread(new
            {
                type = "workspace:error",
                code = "WEBVIEW_RENDERER_UNSTABLE",
                message = "Giao diện WebView2 lỗi lặp lại. Hãy đóng và mở lại ứng dụng.",
            });
            return;
        }

        try
        {
            BeginInvoke(new Action(() =>
            {
                if (!IsDisposed && !Disposing && _webView.CoreWebView2 is not null)
                {
                    _webView.Reload();
                }
            }));
        }
        catch (Exception exception) when (exception is InvalidOperationException or ObjectDisposedException)
        {
#if DEBUG
            System.Diagnostics.Debug.WriteLine(exception);
#endif
        }
    }

    private bool TryReserveRenderRecovery()
    {
        lock (_webViewRecoverySync)
        {
            var now = DateTimeOffset.UtcNow;
            if (_renderRecoveryWindowStarted == default
                || now - _renderRecoveryWindowStarted >= TimeSpan.FromMinutes(1))
            {
                _renderRecoveryWindowStarted = now;
                _renderRecoveryCount = 0;
            }

            if (_renderRecoveryCount >= MaximumRenderRecoveriesPerMinute)
            {
                return false;
            }

            _renderRecoveryCount++;
            return true;
        }
    }

    private void OnWebViewBrowserProcessExited(
        object? sender,
        CoreWebView2BrowserProcessExitedEventArgs eventArgs)
    {
        AppendWebViewDiagnostic("browser-process-exited", new
        {
            exitKind = eventArgs.BrowserProcessExitKind.ToString(),
            eventArgs.BrowserProcessId,
        });

        if (eventArgs.BrowserProcessExitKind != CoreWebView2BrowserProcessExitKind.Failed
            || _shutdownStarted
            || IsDisposed
            || Disposing)
        {
            return;
        }

        QueueWebViewRecovery();
    }

    private void QueueWebViewRecovery()
    {
        if (Interlocked.CompareExchange(ref _webViewRecoveryQueued, 1, 0) != 0)
        {
            return;
        }

        try
        {
            BeginInvoke(new Action(() => _ = RecoverWebViewAsync()));
        }
        catch (Exception exception) when (exception is InvalidOperationException
            or ObjectDisposedException)
        {
            Interlocked.Exchange(ref _webViewRecoveryQueued, 0);
            AppendWebViewDiagnostic("browser-recovery-queue-failed", new
            {
                exception = exception.ToString(),
            });
        }
    }

    private async Task RecoverWebViewAsync()
    {
        try
        {
            if (_shutdownStarted || IsDisposed || Disposing)
            {
                return;
            }

            var previousWebView = _webView;
            var previousEnvironment = _webViewEnvironment;
            if (previousEnvironment is not null)
            {
                previousEnvironment.BrowserProcessExited -= OnWebViewBrowserProcessExited;
            }

            Controls.Remove(previousWebView);
            previousWebView.Dispose();
            _webViewEnvironment = null;
            _webView = CreateWebViewControl();
            Controls.Add(_webView);
            _webView.BringToFront();

            await InitializeWebViewAsync();
            AppendWebViewDiagnostic("browser-recovery-completed", new { });
        }
        catch (Exception exception)
        {
            AppendWebViewDiagnostic("browser-recovery-failed", new
            {
                exception = exception.ToString(),
            });
            if (!IsDisposed && !Disposing)
            {
                ShowStartupError(exception);
            }
        }
        finally
        {
            Interlocked.Exchange(ref _webViewRecoveryQueued, 0);
        }
    }

    private void AppendWebViewDiagnostic(string eventName, object details)
    {
        try
        {
            var logDirectory = Path.Combine(AppPaths.ResolveDefaultRootDirectory(), "Logs");
            Directory.CreateDirectory(logDirectory);
            var record = JsonSerializer.Serialize(new
            {
                timestamp = DateTimeOffset.Now,
                eventName,
                runtimeVersion = _webViewEnvironment?.BrowserVersionString,
                sdkVersion = typeof(CoreWebView2Environment).Assembly.GetName().Version?.ToString(),
                failureReportFolder = _webViewEnvironment?.FailureReportFolderPath,
                details,
            }, _jsonOptions);
            lock (WebViewLogSync)
            {
                File.AppendAllText(
                    Path.Combine(logDirectory, "webview-process.jsonl"),
                    record + Environment.NewLine);
            }
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or InvalidOperationException
            or COMException)
        {
#if DEBUG
            System.Diagnostics.Debug.WriteLine(exception);
#endif
        }
    }

    private void AppendFrontendDiagnostic(JsonElement message)
    {
        try
        {
            var logDirectory = Path.Combine(AppPaths.ResolveDefaultRootDirectory(), "Logs");
            Directory.CreateDirectory(logDirectory);
            var record = JsonSerializer.Serialize(new
            {
                timestamp = DateTimeOffset.Now,
                projectId = _workspaceCoordinator.CurrentProject?.ProjectId,
                source = ReadFrontendDiagnosticText(message, "source", 80),
                name = ReadFrontendDiagnosticText(message, "name", 120),
                errorMessage = ReadFrontendDiagnosticText(message, "message", 1_000),
                stack = ReadFrontendDiagnosticText(message, "stack", 8_000),
                componentStack = ReadFrontendDiagnosticText(message, "componentStack", 8_000),
            }, _jsonOptions);
            lock (WebViewLogSync)
            {
                File.AppendAllText(
                    Path.Combine(logDirectory, "frontend-errors.jsonl"),
                    record + Environment.NewLine);
            }
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or InvalidOperationException)
        {
#if DEBUG
            System.Diagnostics.Debug.WriteLine(exception);
#endif
        }
    }

    private static string ReadFrontendDiagnosticText(
        JsonElement message,
        string propertyName,
        int maximumLength)
    {
        if (!message.TryGetProperty(propertyName, out var value)
            || value.ValueKind != JsonValueKind.String)
        {
            return string.Empty;
        }

        var text = value.GetString() ?? string.Empty;
        return text.Length <= maximumLength ? text : text[..maximumLength];
    }

    private void OnMediaResourceRequested(
        object? sender,
        CoreWebView2WebResourceRequestedEventArgs eventArgs)
    {
        if (!Uri.TryCreate(eventArgs.Request.Uri, UriKind.Absolute, out var uri)
            || !string.Equals(uri.Host, MediaHostName, StringComparison.OrdinalIgnoreCase)
            || (uri.AbsolutePath is not ("/video" or "/voice" or "/background-music")
                && !uri.AbsolutePath.StartsWith("/thumbnail/", StringComparison.Ordinal)
                && !uri.AbsolutePath.StartsWith("/project-thumbnail/", StringComparison.Ordinal)))
        {
            return;
        }

        try
        {
            if (uri.AbsolutePath.StartsWith("/thumbnail/", StringComparison.Ordinal))
            {
                ServeTimelineThumbnail(eventArgs, uri.AbsolutePath);
                return;
            }

            if (uri.AbsolutePath.StartsWith("/project-thumbnail/", StringComparison.Ordinal))
            {
                ServeProjectCoverThumbnail(eventArgs, uri.AbsolutePath);
                return;
            }

            var sourcePath = uri.AbsolutePath switch
            {
                "/voice" => _workspaceCoordinator.GetCurrentVoiceTimelinePath(),
                "/background-music" => _workspaceCoordinator.GetCurrentBackgroundMusicPath(),
                _ => _workspaceCoordinator.GetCurrentSourcePath(),
            };
            var file = new FileInfo(sourcePath);
            string? rangeHeader = null;
            try
            {
                rangeHeader = eventArgs.Request.Headers.GetHeader("Range");
            }
            catch (Exception exception) when (exception is ArgumentException or COMException)
            {
                // A missing Range header means the browser requests the full file.
            }

            if (!LocalMediaRange.TryParse(rangeHeader, file.Length, out var range))
            {
                eventArgs.Response = _webView.CoreWebView2.Environment.CreateWebResourceResponse(
                    Stream.Null,
                    416,
                    "Range Not Satisfiable",
                    $"Content-Range: bytes */{file.Length}\r\nAccept-Ranges: bytes");
                return;
            }

            var isPartial = !string.IsNullOrWhiteSpace(rangeHeader);
            Stream content = Stream.Null;
            if (!string.Equals(eventArgs.Request.Method, "HEAD", StringComparison.OrdinalIgnoreCase))
            {
                var fileStream = new FileStream(
                    sourcePath,
                    FileMode.Open,
                    FileAccess.Read,
                    uri.AbsolutePath == "/voice"
                        ? FileShare.Read | FileShare.Delete
                        : FileShare.Read,
                    1024 * 1024,
                    FileOptions.Asynchronous | FileOptions.RandomAccess);
                content = new BoundedReadStream(fileStream, range.Start, range.Length);
            }

            var responseHeaders = new List<string>
            {
                $"Content-Type: {GetMediaContentType(file.Extension)}",
                $"Content-Length: {range.Length}",
                "Accept-Ranges: bytes",
                $"Access-Control-Allow-Origin: https://{AppHostName}",
                "Cache-Control: no-store"
            };
            if (isPartial)
            {
                responseHeaders.Add($"Content-Range: bytes {range.Start}-{range.End}/{file.Length}");
            }

            var headers = string.Join("\r\n", responseHeaders);
            eventArgs.Response = _webView.CoreWebView2.Environment.CreateWebResourceResponse(
                content,
                isPartial ? 206 : 200,
                isPartial ? "Partial Content" : "OK",
                headers);
        }
        catch (Exception exception) when (exception is FileNotFoundException
            or InvalidOperationException
            or IOException
            or UnauthorizedAccessException)
        {
            eventArgs.Response = _webView.CoreWebView2.Environment.CreateWebResourceResponse(
                Stream.Null,
                404,
                "Not Found",
                "Cache-Control: no-store");
        }
    }

    private static string GetMediaContentType(string extension) => extension.ToLowerInvariant() switch
    {
        ".mp4" => "video/mp4",
        ".webm" => "video/webm",
        ".mov" => "video/quicktime",
        ".mkv" => "video/x-matroska",
        ".mp3" => "audio/mpeg",
        ".wav" => "audio/wav",
        ".m4a" => "audio/mp4",
        ".aac" => "audio/aac",
        _ => "application/octet-stream",
    };

    private async void OnWebMessageReceived(
        object? sender,
        CoreWebView2WebMessageReceivedEventArgs eventArgs)
    {
        try
        {
            if (!Uri.TryCreate(eventArgs.Source, UriKind.Absolute, out var sourceUri)
                || !string.Equals(sourceUri.Host, AppHostName, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            using var document = JsonDocument.Parse(eventArgs.WebMessageAsJson);
            if (!document.RootElement.TryGetProperty("type", out var typeElement))
            {
                return;
            }

            switch (typeElement.GetString())
            {
                case "window:minimize":
                    StopBoundsAnimation();
                    WindowState = FormWindowState.Minimized;
                    break;
                case "window:maximize":
                    ToggleMaximize();
                    break;
                case "window:close":
                    Close();
                    break;
                case "window:drag":
                    BeginWindowDrag();
                    break;
                case "window:theme":
                    ApplyWindowTheme(document.RootElement);
                    break;
                case "window:layout":
                    ApplyWindowLayout(document.RootElement);
                    break;
                case "panel:dock-target":
                    UpdatePanelDockTarget(document.RootElement);
                    break;
                case "panel:dock":
                    DockDetachedPanel(ReadPanelId(document.RootElement));
                    break;
                case "panel:dock-all":
                    DockAllDetachedPanels();
                    break;
                case "panel:focus":
                    FocusDetachedPanel(ReadPanelId(document.RootElement));
                    break;
                case "panel:open-failed":
                    PostMessage(new
                    {
                        type = "workspace:error",
                        code = "DETACHED_PANEL_OPEN_FAILED",
                        message = "Không thể mở cửa sổ riêng. Hãy thử lại.",
                    });
                    break;
                case "ui:error":
                    AppendFrontendDiagnostic(document.RootElement);
                    break;
                case "video:open":
                    {
                        var message = document.RootElement.Clone();
                        QueueModalOperation(() => OpenVideoAsync(message));
                        break;
                    }
                case "video:import:cancel":
                    _workspaceCoordinator.CancelImport();
                    break;
                case "ffmpeg:status":
                    PostFfmpegStatus();
                    break;
                case "ffmpeg:install":
                    if (_ffmpegInstallTask is null || _ffmpegInstallTask.IsCompleted)
                    {
                        _ffmpegInstallTask = InstallFfmpegAsync(document.RootElement);
                    }
                    await _ffmpegInstallTask;
                    break;
                case "ffmpeg:install:cancel":
                    CancelFfmpegInstall();
                    break;
                case "ffmpeg:folder:select":
                    QueueModalOperation(SelectFfmpegFolderAsync);
                    break;
                case "ffmpeg:folder:open":
                    OpenFfmpegFolder();
                    break;
                case "video:export":
                    QueueModalOperation(ExportVideoAsync);
                    break;
                case "project:list":
                    await SendProjectListAsync();
                    break;
                case "home:thumbnails:request":
                    await RequestHomeCoverThumbnailsAsync();
                    break;
                case "project:recover":
                    await SendProjectRecoveryAsync();
                    break;
                case "project:create":
                    await CreateProjectAsync(document.RootElement);
                    break;
                case "project:create-with-video":
                    {
                        var message = document.RootElement.Clone();
                        QueueModalOperation(() => CreateProjectWithVideoAsync(message));
                        break;
                    }
                case "project:open":
                    await OpenProjectAsync(document.RootElement);
                    break;
                case "project:rename":
                    await RenameProjectAsync(document.RootElement);
                    break;
                case "project:delete":
                    await DeleteProjectAsync(document.RootElement);
                    break;
                case "project:folder:open":
                    await OpenProjectFolderAsync(document.RootElement);
                    break;
                case "project:settings:update":
                    await UpdateProjectSettingsAsync(document.RootElement);
                    break;
                case "project:translation-settings:update":
                    await UpdateTranslationSettingsAsync(document.RootElement);
                    break;
                case "project:audio-settings:update":
                    await UpdateAudioSettingsAsync(document.RootElement);
                    break;
                case "project:background-music:settings:update":
                    await UpdateBackgroundMusicSettingsAsync(document.RootElement);
                    break;
                case "background-music:select":
                    QueueModalOperation(SelectBackgroundMusicAsync);
                    break;
                case "background-music:remove":
                    await RemoveBackgroundMusicAsync();
                    break;
                case "project:voice-settings:update":
                    await UpdateVoiceSettingsAsync(document.RootElement);
                    break;
                case "project:voice-cloud-settings:update":
                    await UpdateFptVoiceCredentialAsync(document.RootElement);
                    break;
                case "voice:model:install":
                    await InstallVoiceAsync(document.RootElement);
                    break;
                case "voice:cloud:preview":
                    await PreviewFptVoiceAsync(document.RootElement);
                    break;
                case "ai-storage:select":
                    QueueAiStorageSelection();
                    break;
                case "ai-storage:change":
                    await ChangeAiStorageAsync(document.RootElement);
                    break;
                case "ai-storage:discard-pending":
                    await DiscardPendingAiStorageMigrationAsync();
                    break;
                case "project:subtitle-removal:update":
                    await UpdateOriginalSubtitleRemovalAsync(document.RootElement);
                    break;
                case "project:ocr-region:update":
                    await UpdateOcrRegionAsync(document.RootElement);
                    break;
                case "ocr:preview":
                    await PreviewOcrAsync(document.RootElement);
                    break;
                case "project:video-transform:update":
                    await UpdateVideoTransformAsync(document.RootElement);
                    break;
                case "project:subtitle-style:update":
                    await UpdateSubtitleStyleAsync(document.RootElement);
                    break;
                case "project:vietnamese-subtitles:update":
                    await UpdateVietnameseSubtitlesEnabledAsync(document.RootElement);
                    break;
                case "job:audio:prepare":
                    await PrepareAudioAsync();
                    break;
                case "job:transcribe":
                    await TranscribeAsync();
                    break;
                case "job:ocr":
                    await RunOcrAsync(document.RootElement);
                    break;
                case "job:translate":
                    await TranslateAsync(document.RootElement);
                    break;
                case "job:voice:synthesize":
                    await SynthesizeVoiceAsync(document.RootElement);
                    break;
                case "job:pause":
                    await ChangeJobStateAsync(document.RootElement, "pause");
                    break;
                case "job:resume":
                    await ChangeJobStateAsync(document.RootElement, "resume");
                    break;
                case "job:retry":
                    await ChangeJobStateAsync(document.RootElement, "retry");
                    break;
                case "job:cancel":
                    await ChangeJobStateAsync(document.RootElement, "cancel");
                    break;
                case "subtitle-track:activate":
                    await ActivateSubtitleTrackAsync(document.RootElement);
                    break;
                case "subtitle:import:srt":
                    QueueModalOperation(ImportSrtAsync);
                    break;
                case "subtitle:update":
                    await UpdateSubtitleAsync(document.RootElement);
                    break;
                case "subtitle:voice:update":
                    await UpdateSubtitleVoiceAsync(document.RootElement);
                    break;
                case "timeline:split":
                    await EditTimelineAsync(document.RootElement, "split");
                    break;
                case "timeline:align":
                    await EditTimelineAsync(document.RootElement, "align");
                    break;
                case "timeline:duplicate":
                    await EditTimelineAsync(document.RootElement, "duplicate");
                    break;
                case "timeline:delete":
                    await EditTimelineAsync(document.RootElement, "delete");
                    break;
                case "timeline:voice-boundary:update":
                    await UpdateVoicePhraseBoundaryAsync(document.RootElement);
                    break;
                case "timeline:thumbnails:request":
                    RequestTimelineThumbnails(document.RootElement);
                    break;
                case "subtitle:export:srt":
                    QueueModalOperation(ExportSrtAsync);
                    break;
                case "app:update:check":
                    await _updateCoordinator.CheckAsync(
                        userInitiated: true,
                        _lifetimeCancellation.Token);
                    break;
                case "app:update:download":
                    await _updateCoordinator.DownloadAsync(_lifetimeCancellation.Token);
                    break;
                case "app:update:cancel":
                    _updateCoordinator.CancelDownload();
                    break;
                case "app:update:install":
                    await InstallUpdateAsync();
                    break;
                case "app:ready":
                    SendWindowState();
                    PostUpdateState();
                    await InitializeAuthAsync();
                    PostFfmpegStatus();
                    _ = _updateCoordinator.CheckAsync(
                        userInitiated: false,
                        _lifetimeCancellation.Token);
                    break;
                case "auth:login":
                    await LoginAsync(document.RootElement);
                    break;
                case "auth:register:start":
                    await StartRegistrationAsync(document.RootElement);
                    break;
                case "auth:register:verify":
                    await VerifyRegistrationAsync(document.RootElement);
                    break;
                case "auth:register:resend":
                    await ResendRegistrationAsync(document.RootElement);
                    break;
                case "auth:logout":
                    PostAuthBusy();
                    await _workspaceCoordinator.CloseCurrentAsync(_lifetimeCancellation.Token);
                    PostAuthState(await _authSessionManager.LogoutAsync(_lifetimeCancellation.Token));
                    break;
                case "auth:refresh":
                    PostAuthBusy();
                    PostAuthState(await _authSessionManager.RefreshAccountAsync(_lifetimeCancellation.Token));
                    break;
                case "purchase:plans:load":
                    await SendPurchasePlansAsync();
                    break;
                case "purchase:checkout:create":
                    await CreatePurchaseCheckoutAsync(document.RootElement);
                    break;
                case "purchase:checkout:status":
                    await RefreshPurchaseCheckoutAsync(document.RootElement);
                    break;
            }
        }
        catch (JsonException)
        {
            // Ignore malformed UI messages. The native host must stay responsive.
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
        {
            // Normal application shutdown.
        }
        catch (Exception exception)
        {
            _ = exception;
            PostAuthState(new DesktopAuthState(
                "error",
                null,
                null,
                null,
                "APP_BRIDGE_ERROR",
                "Ứng dụng không thể xử lý yêu cầu từ giao diện."));
#if DEBUG
            System.Diagnostics.Debug.WriteLine(exception);
#endif
        }
    }

    private async Task InitializeAuthAsync()
    {
        if (_authInitialized)
        {
            var currentState = _authSessionManager.CurrentState;
            PostAuthState(currentState);
            if (currentState.IsAuthenticated)
            {
                await SendProjectListAsync();
                if (_workspaceCoordinator.CurrentProject is not null)
                {
                    PostMessage(new
                    {
                        type = "project:state",
                        project = _workspaceCoordinator.GetCurrentState(),
                    });
                }
            }
            return;
        }

        _authInitialized = true;
        PostAuthBusy();
        var state = await _authSessionManager.InitializeAsync(_lifetimeCancellation.Token);
        PostAuthState(state);
        if (state.IsAuthenticated)
        {
            await SendProjectListAsync();
        }
        _sessionTimer.Start();
    }

    private async Task LoginAsync(JsonElement message)
    {
        if (!message.TryGetProperty("email", out var emailElement)
            || emailElement.ValueKind != JsonValueKind.String
            || !message.TryGetProperty("password", out var passwordElement)
            || passwordElement.ValueKind != JsonValueKind.String)
        {
            return;
        }

        var email = emailElement.GetString() ?? string.Empty;
        var password = passwordElement.GetString() ?? string.Empty;
        PostAuthBusy();
        var state = await _authSessionManager.LoginAsync(
            email,
            password,
            _lifetimeCancellation.Token);
        PostAuthState(state);
        if (state.IsAuthenticated)
        {
            await SendProjectListAsync();
        }
    }

    private async Task StartRegistrationAsync(JsonElement message)
    {
        if (!TryGetRequiredString(message, "displayName", out var displayName)
            || !TryGetRequiredString(message, "email", out var email)
            || !TryGetRequiredString(message, "password", out var password, trim: false))
        {
            PostRegistrationError("REGISTRATION_REQUEST_INVALID", "Thông tin đăng ký không hợp lệ.");
            return;
        }

        PostRegistrationBusy("start");
        var result = await _authSessionManager.StartRegistrationAsync(
            displayName,
            email,
            password,
            _lifetimeCancellation.Token);
        PostRegistrationResult(result);
    }

    private async Task VerifyRegistrationAsync(JsonElement message)
    {
        if (!TryGetRequiredString(message, "challengeId", out var challengeText)
            || !Guid.TryParse(challengeText, out var challengeId)
            || !TryGetRequiredString(message, "otp", out var otp)
            || otp.Length != 6
            || otp.Any(character => !char.IsAsciiDigit(character)))
        {
            PostRegistrationError("REGISTRATION_REQUEST_INVALID", "Mã OTP phải gồm đúng 6 chữ số.");
            return;
        }

        PostRegistrationBusy("verify");
        var result = await _authSessionManager.VerifyRegistrationAsync(
            challengeId,
            otp,
            _lifetimeCancellation.Token);
        if (result.Succeeded && result.AuthState is not null)
        {
            PostAuthState(result.AuthState);
            await SendProjectListAsync();
            return;
        }

        PostRegistrationResult(result);
    }

    private async Task ResendRegistrationAsync(JsonElement message)
    {
        if (!TryGetRequiredString(message, "challengeId", out var challengeText)
            || !Guid.TryParse(challengeText, out var challengeId))
        {
            PostRegistrationError("REGISTRATION_REQUEST_INVALID", "Yêu cầu gửi lại OTP không hợp lệ.");
            return;
        }

        PostRegistrationBusy("resend");
        var result = await _authSessionManager.ResendRegistrationAsync(
            challengeId,
            _lifetimeCancellation.Token);
        PostRegistrationResult(result);
    }

    private static bool TryGetRequiredString(
        JsonElement message,
        string propertyName,
        out string value,
        bool trim = true)
    {
        value = string.Empty;
        if (!message.TryGetProperty(propertyName, out var element)
            || element.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = element.GetString() ?? string.Empty;
        if (trim)
        {
            value = value.Trim();
        }

        return value.Length > 0;
    }

    private async void OnSessionTimerTick(object? sender, EventArgs eventArgs)
    {
        try
        {
            var previousState = _authSessionManager.CurrentState;
            var nextState = await _authSessionManager.RefreshIfNeededAsync(_lifetimeCancellation.Token);
            if (!ReferenceEquals(previousState, nextState))
            {
                PostAuthState(nextState);
            }
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
        {
            // Normal application shutdown.
        }
    }

    private void PostAuthBusy()
    {
        PostMessage(new
        {
            type = "auth:state",
            state = new DesktopAuthState("loading", null, null, null),
        });
    }

    private void PostAuthState(DesktopAuthState state)
    {
        PostMessage(new { type = "auth:state", state });
    }

    private void PostRegistrationBusy(string operation)
    {
        PostMessage(new { type = "auth:register:busy", operation });
    }

    private void PostRegistrationResult(DesktopRegistrationResult result)
    {
        if (result.Succeeded && result.Challenge is not null)
        {
            PostMessage(new
            {
                type = "auth:register:challenge",
                challenge = result.Challenge,
            });
            return;
        }

        PostRegistrationError(
            result.ErrorCode ?? "REGISTRATION_FAILED",
            result.ErrorMessage ?? "Chưa thể xử lý đăng ký. Vui lòng thử lại.");
    }

    private void PostRegistrationError(string code, string message)
    {
        PostMessage(new { type = "auth:register:error", code, message });
    }

    private async Task SendPurchasePlansAsync()
    {
        try
        {
            var plans = await _authSessionManager.ExecuteAuthenticatedAsync(
                (client, cancellationToken) => client.GetPlansAsync(cancellationToken),
                _lifetimeCancellation.Token);
            PostMessage(new { type = "purchase:plans", plans });
        }
        catch (ApiClientException exception)
        {
            HandlePurchaseApiError(exception, "plans");
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            PostPurchaseError("SERVER_UNAVAILABLE", "Không thể tải danh sách gói lúc này.", "plans");
        }
    }

    private async Task CreatePurchaseCheckoutAsync(JsonElement message)
    {
        if (!TryGetRequiredString(message, "planCode", out var planCode)
            || !TryGetRequiredString(message, "idempotencyKey", out var idempotencyKey)
            || !message.TryGetProperty("expectedPriceAmount", out var priceElement)
            || !priceElement.TryGetDecimal(out var expectedPriceAmount)
            || expectedPriceAmount <= 0)
        {
            PostPurchaseError("PURCHASE_REQUEST_INVALID", "Thông tin mua gói không hợp lệ.", "checkout");
            return;
        }

        PostMessage(new { type = "purchase:checkout:busy" });
        try
        {
            var checkout = await _authSessionManager.ExecuteAuthenticatedAsync(
                (client, cancellationToken) => client.CreatePurchaseCheckoutAsync(
                    new CreatePurchaseCheckoutApiRequest(planCode, idempotencyKey, expectedPriceAmount),
                    cancellationToken),
                _lifetimeCancellation.Token);
            PostMessage(new { type = "purchase:checkout", checkout });
        }
        catch (ApiClientException exception)
        {
            HandlePurchaseApiError(exception, "checkout");
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            PostPurchaseError("SERVER_UNAVAILABLE", "Không thể tạo mã thanh toán lúc này.", "checkout");
        }
    }

    private async Task RefreshPurchaseCheckoutAsync(JsonElement message)
    {
        if (!TryGetRequiredString(message, "orderNumber", out var orderNumber))
        {
            PostPurchaseError("PURCHASE_REQUEST_INVALID", "Mã đơn thanh toán không hợp lệ.", "status");
            return;
        }
        if (!await _purchaseStatusGate.WaitAsync(0, _lifetimeCancellation.Token))
        {
            return;
        }

        try
        {
            var checkout = await _authSessionManager.ExecuteAuthenticatedAsync(
                (client, cancellationToken) => client.GetPurchaseCheckoutStatusAsync(orderNumber, cancellationToken),
                _lifetimeCancellation.Token);
            PostMessage(new { type = "purchase:status", checkout });
        }
        catch (ApiClientException exception)
        {
            HandlePurchaseApiError(exception, "status");
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            PostPurchaseError("SERVER_UNAVAILABLE", "Không thể kiểm tra trạng thái thanh toán.", "status");
        }
        finally
        {
            _purchaseStatusGate.Release();
        }
    }

    private void HandlePurchaseApiError(ApiClientException exception, string operation)
    {
        if (exception.IsAuthenticationFailure)
        {
            PostAuthState(_authSessionManager.CurrentState);
        }
        PostPurchaseError(exception.Code, exception.Message, operation);
    }

    private void PostPurchaseError(string code, string message, string operation)
    {
        PostMessage(new { type = "purchase:error", code, message, operation });
    }

    private void ToggleMaximize()
    {
        if (_isMainWindowMaximized)
        {
            RestoreMainWindow();
        }
        else
        {
            MaximizeMainWindow();
        }

        SendWindowState();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var createParams = base.CreateParams;
            // Enable native DWM smooth minimize/restore transitions and taskbar click minimize on borderless form.
            createParams.Style |= WsMinimizeBox;
            return createParams;
        }
    }

    private void MaximizeMainWindow()
    {
        StopBoundsAnimation();

        if (WindowState == FormWindowState.Minimized)
        {
            WindowState = FormWindowState.Normal;
        }

        _mainWindowRestoreBounds = Bounds;
        _isMainWindowMaximized = true;

        // A borderless WinForms window can receive an invalid native placement
        // when WindowState.Maximized is mixed with WebView2 child windows. Apply
        // the monitor working area directly and keep the native state Normal so
        // Windows cannot accidentally send the app to the taskbar.
        var workingArea = Screen.FromRectangle(Bounds).WorkingArea;
        SetBounds(
            workingArea.Left,
            workingArea.Top,
            workingArea.Width,
            workingArea.Height,
            BoundsSpecified.All);
        ApplyNativeWindowCorners();
    }

    private void RestoreMainWindow()
    {
        StopBoundsAnimation();
        _isMainWindowMaximized = false;

        if (_isAuthWindowMode)
        {
            var restoreBounds = ResolveCompactAuthBounds(
                _lastAuthLogicalSize.Width,
                _lastAuthLogicalSize.Height,
                _mainWindowRestoreBounds.Width > 0 && _mainWindowRestoreBounds.Height > 0
                    ? _mainWindowRestoreBounds
                    : (Rectangle?)null);
            SetBounds(
                restoreBounds.X,
                restoreBounds.Y,
                restoreBounds.Width,
                restoreBounds.Height,
                BoundsSpecified.All);
            ApplyNativeWindowCorners();
            return;
        }

        if (_mainWindowRestoreBounds.Width > 0 && _mainWindowRestoreBounds.Height > 0)
        {
            Bounds = _mainWindowRestoreBounds;
        }

        ApplyNativeWindowCorners();
    }

    private void ApplyWindowLayout(JsonElement payload)
    {
        var mode = payload.TryGetProperty("mode", out var modeElement)
            && modeElement.ValueKind == JsonValueKind.String
            ? modeElement.GetString()
            : null;

        if (string.Equals(mode, "studio", StringComparison.OrdinalIgnoreCase))
        {
            EnterStudioWindowMode();
            return;
        }

        if (string.Equals(mode, "auth", StringComparison.OrdinalIgnoreCase))
        {
            var logicalWidth = TryReadFiniteDouble(payload, "width", out var parsedWidth)
                ? parsedWidth
                : AuthDefaultSize.Width;
            var logicalHeight = TryReadFiniteDouble(payload, "height", out var parsedHeight)
                ? parsedHeight
                : AuthDefaultSize.Height;
            var animate = TryGetBoolean(payload, "animate", out var parsedAnimate) && parsedAnimate;
            EnterAuthWindowMode(logicalWidth, logicalHeight, animate);
        }
    }

    private Rectangle ResolveCompactAuthBounds(
        double logicalWidth,
        double logicalHeight,
        Rectangle? anchorBounds = null)
    {
        var dpiScale = Math.Max(1.0, DeviceDpi / 96.0);
        var referenceBounds = anchorBounds ?? Bounds;
        var workingArea = Screen.FromRectangle(referenceBounds).WorkingArea;
        var minimumWidth = (int)Math.Round(AuthMinimumSize.Width * dpiScale);
        var minimumHeight = (int)Math.Round(AuthMinimumSize.Height * dpiScale);
        var maximumWidth = Math.Min((int)Math.Round(480 * dpiScale), workingArea.Width);
        var maximumHeight = Math.Min((int)Math.Round(580 * dpiScale), workingArea.Height);
        var targetWidth = Math.Clamp((int)Math.Round(logicalWidth * dpiScale), minimumWidth, Math.Max(minimumWidth, maximumWidth));
        var targetHeight = Math.Clamp((int)Math.Round(logicalHeight * dpiScale), minimumHeight, Math.Max(minimumHeight, maximumHeight));

        if (anchorBounds is null)
        {
            var centeredX = workingArea.Left + Math.Max(0, (workingArea.Width - targetWidth) / 2);
            var centeredY = workingArea.Top + Math.Max(0, (workingArea.Height - targetHeight) / 2);
            return new Rectangle(centeredX, centeredY, targetWidth, targetHeight);
        }

        var centerX = referenceBounds.Left + (referenceBounds.Width / 2);
        var nextX = Math.Clamp(centerX - (targetWidth / 2), workingArea.Left, workingArea.Right - targetWidth);
        var nextY = Math.Clamp(referenceBounds.Top, workingArea.Top, workingArea.Bottom - targetHeight);
        return new Rectangle(nextX, nextY, targetWidth, targetHeight);
    }

    private void EnterAuthWindowMode(double logicalWidth, double logicalHeight, bool animate)
    {
        _lastAuthLogicalSize = new Size(
            Math.Max(AuthMinimumSize.Width, (int)Math.Round(logicalWidth)),
            Math.Max(AuthMinimumSize.Height, (int)Math.Round(logicalHeight)));

        var dpiScale = Math.Max(1.0, DeviceDpi / 96.0);
        var minimumWidth = (int)Math.Round(AuthMinimumSize.Width * dpiScale);
        var minimumHeight = (int)Math.Round(AuthMinimumSize.Height * dpiScale);

        if (!_isAuthWindowMode)
        {
            StopBoundsAnimation();
            if (!_isMainWindowMaximized && Bounds.Width >= StudioMinimumSize.Width && Bounds.Height >= StudioMinimumSize.Height)
            {
                _studioRestoreBounds = Bounds;
            }
            else if (_mainWindowRestoreBounds.Width >= StudioMinimumSize.Width && _mainWindowRestoreBounds.Height >= StudioMinimumSize.Height)
            {
                _studioRestoreBounds = _mainWindowRestoreBounds;
            }

            _isMainWindowMaximized = false;
            _isAuthWindowMode = true;
            MinimumSize = new Size(minimumWidth, minimumHeight);
            SyncWindowBackColor();

            var centeredBounds = ResolveCompactAuthBounds(logicalWidth, logicalHeight, anchorBounds: null);
            SetBounds(centeredBounds.X, centeredBounds.Y, centeredBounds.Width, centeredBounds.Height, BoundsSpecified.All);
            ApplyNativeWindowCorners();
            SendWindowState();
            return;
        }

        if (_isMainWindowMaximized || WindowState == FormWindowState.Minimized)
        {
            return;
        }

        var targetBounds = ResolveCompactAuthBounds(logicalWidth, logicalHeight, anchorBounds: Bounds);
        if (Math.Abs(Width - targetBounds.Width) < 2 && Math.Abs(Height - targetBounds.Height) < 2)
        {
            return;
        }

        MinimumSize = new Size(minimumWidth, minimumHeight);
        SyncWindowBackColor();

        var deltaWidth = Math.Abs(targetBounds.Width - Width);
        var deltaHeight = Math.Abs(targetBounds.Height - Height);
        if (animate && IsHandleCreated && Visible && deltaWidth <= 180 && deltaHeight <= 260)
        {
            AnimateBoundsTo(targetBounds, AuthBoundsAnimationDurationMs);
        }
        else
        {
            StopBoundsAnimation();
            SetBounds(targetBounds.X, targetBounds.Y, targetBounds.Width, targetBounds.Height, BoundsSpecified.All);
        }

        ApplyNativeWindowCorners();
    }

    private void AnimateBoundsTo(Rectangle targetBounds, int durationMs)
    {
        _boundsAnimationStart = Bounds;
        _boundsAnimationTarget = targetBounds;
        _boundsAnimationDurationMs = Math.Max(60, durationMs);
        _boundsAnimationStartedTick = Environment.TickCount64;
        if (!_boundsAnimationTimer.Enabled)
        {
            _boundsAnimationTimer.Start();
        }
    }

    private void StopBoundsAnimation()
    {
        if (_boundsAnimationTimer.Enabled)
        {
            _boundsAnimationTimer.Stop();
        }
    }

    private void OnBoundsAnimationTick(object? sender, EventArgs e)
    {
        if (IsDisposed || Disposing || !IsHandleCreated || _isMainWindowMaximized || WindowState == FormWindowState.Minimized)
        {
            StopBoundsAnimation();
            return;
        }

        var elapsed = Environment.TickCount64 - _boundsAnimationStartedTick;
        var progress = Math.Clamp(elapsed / (double)_boundsAnimationDurationMs, 0.0, 1.0);
        // Smooth cubic ease-out matching the CSS Liquid Glass motion curve.
        var eased = 1.0 - Math.Pow(1.0 - progress, 3.0);

        var nextX = (int)Math.Round(_boundsAnimationStart.X + ((_boundsAnimationTarget.X - _boundsAnimationStart.X) * eased));
        var nextY = (int)Math.Round(_boundsAnimationStart.Y + ((_boundsAnimationTarget.Y - _boundsAnimationStart.Y) * eased));
        var nextWidth = (int)Math.Round(_boundsAnimationStart.Width + ((_boundsAnimationTarget.Width - _boundsAnimationStart.Width) * eased));
        var nextHeight = (int)Math.Round(_boundsAnimationStart.Height + ((_boundsAnimationTarget.Height - _boundsAnimationStart.Height) * eased));

        if (progress >= 1.0)
        {
            StopBoundsAnimation();
            SetBounds(
                _boundsAnimationTarget.X,
                _boundsAnimationTarget.Y,
                _boundsAnimationTarget.Width,
                _boundsAnimationTarget.Height,
                BoundsSpecified.All);
            ApplyNativeWindowCorners();
            return;
        }

        SetBounds(nextX, nextY, nextWidth, nextHeight, BoundsSpecified.All);
    }

    private void EnterStudioWindowMode()
    {
        if (!_isAuthWindowMode)
        {
            return;
        }

        StopBoundsAnimation();
        _isAuthWindowMode = false;
        MinimumSize = StudioMinimumSize;
        SyncWindowBackColor();

        if (_isMainWindowMaximized)
        {
            ApplyNativeWindowCorners();
            SendWindowState();
            return;
        }

        var workingArea = Screen.FromRectangle(Bounds).WorkingArea;
        Rectangle targetBounds;
        if (_studioRestoreBounds.Width >= StudioMinimumSize.Width
            && _studioRestoreBounds.Height >= StudioMinimumSize.Height)
        {
            targetBounds = ClampDetachedPanelBounds(_studioRestoreBounds, StudioMinimumSize);
        }
        else
        {
            var width = Math.Clamp(StudioDefaultSize.Width, StudioMinimumSize.Width, workingArea.Width);
            var height = Math.Clamp(StudioDefaultSize.Height, StudioMinimumSize.Height, workingArea.Height);
            var x = workingArea.Left + Math.Max(0, (workingArea.Width - width) / 2);
            var y = workingArea.Top + Math.Max(0, (workingArea.Height - height) / 2);
            targetBounds = new Rectangle(x, y, width, height);
        }

        SetBounds(
            targetBounds.X,
            targetBounds.Y,
            targetBounds.Width,
            targetBounds.Height,
            BoundsSpecified.All);
        ApplyNativeWindowCorners();
        SendWindowState();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyNativeWindowCorners();
    }

    private void ApplyNativeWindowCorners()
    {
        if (!IsHandleCreated)
        {
            return;
        }

        try
        {
            var preference = _isMainWindowMaximized ? DwmwcpDoNotRound : DwmwcpRound;
            _ = DwmSetWindowAttribute(
                Handle,
                DwmwaWindowCornerPreference,
                ref preference,
                sizeof(int));
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            // Older Windows versions without DWMWA_WINDOW_CORNER_PREFERENCE keep default corners.
        }
    }

    private void BeginWindowDrag()
    {
        StopBoundsAnimation();

        if (_isMainWindowMaximized)
        {
            ToggleMaximize();
        }

        ReleaseCapture();
        SendMessage(Handle, WmNcLeftButtonDown, HtCaption, 0);
    }

    private async Task CreateProjectAsync(JsonElement message)
    {
        if (!TryGetRequiredString(message, "name", out var name))
        {
            PostWorkspaceError("PROJECT_NAME_INVALID", "Hãy nhập tên dự án.");
            return;
        }

        try
        {
            PostMessage(new { type = "project:busy", operation = "create" });
            var state = await _workspaceCoordinator.CreateAsync(name, _lifetimeCancellation.Token);
            PostMessage(new { type = "project:state", project = state });
            await SendProjectListAsync();
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
    }

    private async Task CreateProjectWithVideoAsync(JsonElement message)
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Chọn video để tạo dự án mới",
            Filter = "Video được hỗ trợ|*.mp4;*.mkv;*.mov;*.webm|Tất cả tệp|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };

        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            PostMessage(new { type = "project:idle" });
            return;
        }

        var customName = message.TryGetProperty("name", out var nameElement)
            && nameElement.ValueKind == JsonValueKind.String
            ? nameElement.GetString()?.Trim()
            : null;
        var fallbackName = Path.GetFileNameWithoutExtension(dialog.FileName).Trim();
        var projectName = !string.IsNullOrWhiteSpace(customName)
            ? customName
            : !string.IsNullOrWhiteSpace(fallbackName)
                ? fallbackName
                : $"Dự án {DateTime.Now:dd/MM HH:mm}";
        if (projectName.Length > 120)
        {
            projectName = projectName[..120].Trim();
        }

        var mode = message.TryGetProperty("mode", out var modeElement)
            && string.Equals(modeElement.GetString(), "link", StringComparison.OrdinalIgnoreCase)
            ? MediaImportMode.Link
            : MediaImportMode.Copy;

        try
        {
            PostMessage(new { type = "project:busy", operation = "create" });
            var state = await _workspaceCoordinator.CreateAsync(projectName, _lifetimeCancellation.Token);
            PostMessage(new { type = "project:state", project = state });
            await SendProjectListAsync();
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
            return;
        }

        if (!_ffmpegProvisioner.GetStatus().Ready)
        {
            _pendingVideoImport = new PendingVideoImport(dialog.FileName, mode);
            PostMessage(new
            {
                type = "ffmpeg:install:required",
                status = _ffmpegProvisioner.GetStatus(),
                fileName = Path.GetFileName(dialog.FileName),
            });
            return;
        }

        await ImportVideoFileAsync(dialog.FileName, mode);
    }

    private async Task OpenProjectAsync(JsonElement message)
    {
        if (!TryGetRequiredString(message, "projectId", out var projectText)
            || !Guid.TryParse(projectText, out var projectId))
        {
            PostWorkspaceError("PROJECT_ID_INVALID", "Mã dự án không hợp lệ.");
            return;
        }

        try
        {
            PostMessage(new { type = "project:busy", operation = "open" });
            var state = await _workspaceCoordinator.OpenAsync(projectId, _lifetimeCancellation.Token);
            PostMessage(new { type = "project:state", project = state });
            await SendProjectListAsync();
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
    }

    private async Task RenameProjectAsync(JsonElement message)
    {
        if (!TryGetRequiredString(message, "name", out var name))
        {
            PostWorkspaceError("PROJECT_NAME_INVALID", "Hãy nhập tên dự án.");
            return;
        }

        Guid? targetProjectId = null;
        if (message.TryGetProperty("projectId", out var idElement)
            && idElement.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(idElement.GetString()))
        {
            if (!Guid.TryParse(idElement.GetString(), out var parsedId))
            {
                PostWorkspaceError("PROJECT_ID_INVALID", "Mã dự án không hợp lệ.");
                return;
            }
            targetProjectId = parsedId;
        }

        try
        {
            PostMessage(new { type = "project:busy", operation = "rename" });
            DesktopProjectState? state = targetProjectId is Guid projectId
                ? await _workspaceCoordinator.RenameAsync(projectId, name, _lifetimeCancellation.Token)
                : await _workspaceCoordinator.RenameAsync(name, _lifetimeCancellation.Token);
            if (state is not null)
            {
                PostMessage(new { type = "project:state", project = state });
            }
            else
            {
                PostMessage(new { type = "project:renamed", projectId = targetProjectId, name = name.Trim() });
            }
            await SendProjectListAsync();
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
    }

    private async Task DeleteProjectAsync(JsonElement message)
    {
        if (!TryGetRequiredString(message, "projectId", out var projectText)
            || !Guid.TryParse(projectText, out var projectId))
        {
            PostWorkspaceError("PROJECT_ID_INVALID", "Mã dự án không hợp lệ.");
            return;
        }

        try
        {
            PostMessage(new { type = "project:busy", operation = "delete" });
            var wasCurrent = await _workspaceCoordinator.DeleteAsync(projectId, _lifetimeCancellation.Token);
            if (wasCurrent)
            {
                DockAllDetachedPanels();
            }

            PostMessage(new { type = "project:deleted", projectId, wasCurrent });
            await SendProjectListAsync();
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
    }

    private async Task OpenProjectFolderAsync(JsonElement message)
    {
        if (!TryGetRequiredString(message, "projectId", out var projectText)
            || !Guid.TryParse(projectText, out var projectId))
        {
            PostWorkspaceError("PROJECT_ID_INVALID", "Mã dự án không hợp lệ.");
            return;
        }

        var preferExport = message.TryGetProperty("target", out var targetElement)
            && targetElement.ValueKind == JsonValueKind.String
            && string.Equals(targetElement.GetString(), "export", StringComparison.OrdinalIgnoreCase);

        try
        {
            var (directoryPath, fileToSelectPath) = await _workspaceCoordinator.GetOpenFolderTargetAsync(
                projectId,
                preferExport,
                _lifetimeCancellation.Token);
            var startInfo = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                UseShellExecute = true,
            };
            if (!string.IsNullOrWhiteSpace(fileToSelectPath) && File.Exists(fileToSelectPath))
            {
                startInfo.ArgumentList.Add($"/select,{fileToSelectPath}");
            }
            else
            {
                startInfo.ArgumentList.Add(directoryPath);
            }

            System.Diagnostics.Process.Start(startInfo);
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
    }

    private async Task UpdateProjectSettingsAsync(JsonElement message)
    {
        if (!TryGetRequiredString(message, "sourceLanguageCode", out var sourceLanguageCode)
            || !TryGetRequiredString(message, "ocrLanguageCode", out var ocrLanguageCode))
        {
            PostWorkspaceError("PROJECT_SETTINGS_INVALID", "Thiết lập ngôn ngữ không hợp lệ.");
            return;
        }

        try
        {
            var ocrProcessingProfile = message.TryGetProperty("ocrProcessingProfile", out var profileElement)
                && profileElement.ValueKind == JsonValueKind.String
                ? profileElement.GetString()
                : null;
            var state = await _workspaceCoordinator.UpdateLanguageSettingsAsync(
                sourceLanguageCode,
                ocrLanguageCode,
                ocrProcessingProfile,
                _lifetimeCancellation.Token);
            PostMessage(new { type = "project:state", project = state });
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
    }

    private async Task UpdateTranslationSettingsAsync(JsonElement message)
    {
        if (!TryGetRequiredString(message, "provider", out var provider)
            || !TryGetRequiredString(message, "modelId", out var modelId)
            || !TryGetRequiredString(message, "qualityMode", out var qualityMode)
            || !message.TryGetProperty("reviewEnabled", out var reviewElement)
            || reviewElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
            || !message.TryGetProperty("fallbackToLocal", out var fallbackElement)
            || fallbackElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
            || !message.TryGetProperty("projectContext", out var contextElement)
            || contextElement.ValueKind != JsonValueKind.String
            || !message.TryGetProperty("characterInstructions", out var characterElement)
            || characterElement.ValueKind != JsonValueKind.String
            || !message.TryGetProperty("styleInstructions", out var styleElement)
            || styleElement.ValueKind != JsonValueKind.String
            || !message.TryGetProperty("glossaryText", out var glossaryElement)
            || glossaryElement.ValueKind != JsonValueKind.String)
        {
            PostWorkspaceError("TRANSLATION_SETTINGS_INVALID", "Thiết lập dịch không hợp lệ.");
            return;
        }

        try
        {
            var state = await _workspaceCoordinator.UpdateTranslationSettingsAsync(
                provider,
                modelId,
                qualityMode,
                reviewElement.GetBoolean(),
                fallbackElement.GetBoolean(),
                contextElement.GetString() ?? string.Empty,
                characterElement.GetString() ?? string.Empty,
                styleElement.GetString() ?? string.Empty,
                glossaryElement.GetString() ?? string.Empty,
                _lifetimeCancellation.Token);
            PostMessage(new { type = "project:state", project = state });
            PostMessage(new { type = "translation:settings:saved" });
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
    }

    private async Task UpdateAudioSettingsAsync(JsonElement message)
    {
        if (!message.TryGetProperty("originalAudioEnabled", out var originalEnabledElement)
            || originalEnabledElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
            || !TryGetFiniteDouble(message, "originalAudioVolumePercent", out var originalVolume)
            || !message.TryGetProperty("vietnameseVoiceEnabled", out var voiceEnabledElement)
            || voiceEnabledElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
            || !TryGetFiniteDouble(message, "vietnameseVoiceVolumePercent", out var voiceVolume))
        {
            PostWorkspaceError("PROJECT_AUDIO_SETTINGS_INVALID", "Thiết lập âm thanh không hợp lệ.");
            return;
        }

        try
        {
            var state = await _workspaceCoordinator.UpdateAudioSettingsAsync(
                originalEnabledElement.GetBoolean(),
                originalVolume,
                voiceEnabledElement.GetBoolean(),
                voiceVolume,
                _lifetimeCancellation.Token);
            PostMessage(new { type = "project:state", project = state });
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
    }

    private async Task UpdateVoiceSettingsAsync(JsonElement message)
    {
        if (!TryGetRequiredString(message, "defaultVoiceId", out var defaultVoiceId)
            || !message.TryGetProperty("speakerVoiceIds", out var mappingsElement)
            || mappingsElement.ValueKind != JsonValueKind.Object)
        {
            PostWorkspaceError("PROJECT_VOICE_SETTINGS_INVALID", "Thiết lập giọng đọc không hợp lệ.");
            return;
        }

        var mappings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in mappingsElement.EnumerateObject())
        {
            if (property.Value.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(property.Value.GetString()))
            {
                PostWorkspaceError("PROJECT_VOICE_SETTINGS_INVALID", "Giọng đọc theo nhân vật không hợp lệ.");
                return;
            }

            mappings[property.Name] = property.Value.GetString()!;
        }

        var speed = message.TryGetProperty("speed", out var speedElement)
            && speedElement.TryGetInt32(out var parsedSpeed)
                ? parsedSpeed
                : 0;

        try
        {
            var state = await _workspaceCoordinator.UpdateVoiceSettingsAsync(
                defaultVoiceId,
                mappings,
                speed,
                _lifetimeCancellation.Token);
            PostMessage(new { type = "project:state", project = state });
            PostMessage(new { type = "voice:settings:saved" });
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
    }

    private async Task UpdateFptVoiceCredentialAsync(JsonElement message)
    {
        var apiKey = message.TryGetProperty("apiKey", out var apiKeyElement)
            && apiKeyElement.ValueKind == JsonValueKind.String
                ? apiKeyElement.GetString()
                : null;
        var clearApiKey = message.TryGetProperty("clearApiKey", out var clearElement)
            && clearElement.ValueKind is JsonValueKind.True or JsonValueKind.False
            && clearElement.GetBoolean();
        try
        {
            var state = await _workspaceCoordinator.UpdateFptVoiceCredentialAsync(
                apiKey,
                clearApiKey,
                _lifetimeCancellation.Token);
            PostMessage(new { type = "project:state", project = state });
            PostMessage(new { type = "voice:cloud:settings:saved" });
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
    }

    private async Task PreviewFptVoiceAsync(JsonElement message)
    {
        if (!TryGetRequiredString(message, "voiceId", out var voiceId))
        {
            PostWorkspaceError("VOICE_ID_INVALID", "Giọng FPT.AI cần nghe thử không hợp lệ.");
            return;
        }

        var speed = message.TryGetProperty("speed", out var speedElement)
            && speedElement.TryGetInt32(out var parsedSpeed)
                ? parsedSpeed
                : 0;
        var apiKey = message.TryGetProperty("apiKey", out var apiKeyElement)
            && apiKeyElement.ValueKind == JsonValueKind.String
                ? apiKeyElement.GetString()
                : null;
        try
        {
            var bytes = await _workspaceCoordinator.PreviewFptVoiceAsync(
                voiceId,
                speed,
                apiKey,
                _lifetimeCancellation.Token);
            PostMessage(new
            {
                type = "project:state",
                project = _workspaceCoordinator.GetCurrentState(),
            });
            PostMessage(new
            {
                type = "voice:cloud:previewed",
                voiceId,
                audioDataUrl = "data:audio/wav;base64," + Convert.ToBase64String(bytes),
            });
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
    }

    private async Task InstallVoiceAsync(JsonElement message)
    {
        if (!TryGetRequiredString(message, "voiceId", out var voiceId))
        {
            PostWorkspaceError("VOICE_ID_INVALID", "Giọng đọc cần cài không hợp lệ.");
            return;
        }

        try
        {
            var state = await _workspaceCoordinator.InstallVoiceAsync(
                voiceId,
                _lifetimeCancellation.Token);
            PostMessage(new { type = "project:state", project = state });
            PostMessage(new { type = "voice:model:installed", voiceId });
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
    }

    private void QueueAiStorageSelection()
    {
        if (_workspaceCoordinator.CurrentProject is null)
        {
            PostWorkspaceError("PROJECT_REQUIRED", "Hãy mở dự án trước khi đổi thư mục AI local.");
            return;
        }

        if (Volatile.Read(ref _aiStorageChangeActive) != 0)
        {
            PostWorkspaceError("AI_STORAGE_BUSY", "Một thao tác chọn hoặc chuyển thư mục AI đang được xử lý.");
            return;
        }

        QueueModalOperation(
            () =>
            {
                ShowAiStorageSelectionDialog();
                return Task.CompletedTask;
            },
            "AI_STORAGE_BUSY",
            "Một thao tác chọn hoặc chuyển thư mục AI đang được xử lý.");
    }

    private void ShowAiStorageSelectionDialog()
    {
        try
        {
            if (IsDisposed || Disposing || _workspaceCoordinator.CurrentProject is null)
            {
                return;
            }

            var current = _workspaceCoordinator.AiStorageStatus;
            using var dialog = new FolderBrowserDialog
            {
                Description = "Chọn thư mục riêng để lưu runtime, model và cache AI local",
                UseDescriptionForTitle = true,
                ShowNewFolderButton = true,
                SelectedPath = Directory.Exists(current.RootPath)
                    ? current.RootPath
                    : current.RecommendedPath,
            };
            if (dialog.ShowDialog(this) != DialogResult.OK)
            {
                PostMessage(new { type = "ai-storage:selection-cancelled" });
                return;
            }

            PostMessage(new
            {
                type = "ai-storage:selected",
                destinationPath = Path.GetFullPath(dialog.SelectedPath),
                currentPath = current.RootPath,
            });
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
    }

    private void QueueModalOperation(
        Func<Task> operation,
        string busyCode = "DESKTOP_DIALOG_BUSY",
        string busyMessage = "Một hộp thoại khác đang được mở. Hãy hoàn tất thao tác đó trước.")
    {
        UiModalScheduleResult result;
        try
        {
            result = _modalDispatcher.TrySchedule(operation, HandleModalOperationException);
        }
        catch (Exception exception) when (exception is InvalidOperationException
            or ObjectDisposedException)
        {
            HandleModalOperationException(exception);
            return;
        }

        if (result == UiModalScheduleResult.Busy)
        {
            PostWorkspaceError(busyCode, busyMessage);
        }
    }

    private async Task UpdateBackgroundMusicSettingsAsync(JsonElement message)
    {
        if (!TryGetBoolean(message, "enabled", out var enabled)
            || !TryGetFiniteDouble(message, "volumePercent", out var volumePercent)
            || !TryGetBoolean(message, "loopEnabled", out var loopEnabled)
            || !TryGetFiniteDouble(message, "startSeconds", out var startSeconds)
            || !TryGetFiniteDouble(message, "trimStartSeconds", out var trimStartSeconds)
            || !TryGetFiniteDouble(message, "fadeInSeconds", out var fadeInSeconds)
            || !TryGetFiniteDouble(message, "fadeOutSeconds", out var fadeOutSeconds)
            || !TryGetBoolean(message, "duckingEnabled", out var duckingEnabled))
        {
            PostWorkspaceError("BACKGROUND_MUSIC_SETTINGS_INVALID", "Thiết lập nhạc nền không hợp lệ.");
            return;
        }

        try
        {
            var state = await _workspaceCoordinator.UpdateBackgroundMusicSettingsAsync(
                enabled,
                volumePercent,
                loopEnabled,
                startSeconds,
                trimStartSeconds,
                fadeInSeconds,
                fadeOutSeconds,
                duckingEnabled,
                _lifetimeCancellation.Token);
            PostMessage(new { type = "project:state", project = state });
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
    }

    private async Task SelectBackgroundMusicAsync()
    {
        if (_workspaceCoordinator.CurrentProject is null)
        {
            PostWorkspaceError("PROJECT_REQUIRED", "Hãy tạo hoặc mở một dự án trước khi chọn nhạc nền.");
            return;
        }

        using var dialog = new OpenFileDialog
        {
            Title = "Chọn nhạc nền",
            Filter = "Âm thanh được hỗ trợ|*.mp3;*.wav;*.m4a;*.aac|Tất cả tệp|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            PostMessage(new { type = "background-music:cancelled" });
            return;
        }

        try
        {
            PostMessage(new { type = "background-music:busy", busy = true });
            var state = await _workspaceCoordinator.ImportBackgroundMusicAsync(
                dialog.FileName,
                _lifetimeCancellation.Token);
            PostMessage(new { type = "project:state", project = state });
            PostMessage(new { type = "background-music:completed", fileName = state.BackgroundMusic?.FileName });
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
        finally
        {
            PostMessage(new { type = "background-music:busy", busy = false });
        }
    }

    private async Task RemoveBackgroundMusicAsync()
    {
        try
        {
            PostMessage(new { type = "background-music:busy", busy = true });
            var state = await _workspaceCoordinator.RemoveBackgroundMusicAsync(
                _lifetimeCancellation.Token);
            PostMessage(new { type = "project:state", project = state });
            PostMessage(new { type = "background-music:removed" });
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
        finally
        {
            PostMessage(new { type = "background-music:busy", busy = false });
        }
    }

    private void HandleModalOperationException(Exception exception)
    {
        if (exception is OperationCanceledException
            && _lifetimeCancellation.IsCancellationRequested)
        {
            return;
        }

        HandleWorkspaceException(exception);
    }

    private async Task ChangeAiStorageAsync(JsonElement message)
    {
        if (!TryGetRequiredString(message, "destinationPath", out var destinationPath)
            || !message.TryGetProperty("migrateExisting", out var migrateElement)
            || migrateElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            PostWorkspaceError("AI_STORAGE_INVALID", "Yêu cầu chuyển thư mục AI không hợp lệ.");
            return;
        }

        if (Interlocked.CompareExchange(ref _aiStorageChangeActive, 1, 0) != 0)
        {
            PostWorkspaceError("AI_STORAGE_BUSY", "Một thao tác chuyển thư mục AI đang chạy.");
            return;
        }

        var current = _workspaceCoordinator.AiStorageStatus;
        try
        {
            PostMessage(new
            {
                type = "ai-storage:busy",
                destinationPath,
                migrateExisting = migrateElement.GetBoolean(),
            });
            var state = await _workspaceCoordinator.ChangeAiStorageAsync(
                destinationPath,
                migrateElement.GetBoolean(),
                _lifetimeCancellation.Token);
            PostMessage(new { type = "project:state", project = state });
            PostMessage(new
            {
                type = "ai-storage:saved",
                previousPath = current.RootPath,
                destinationPath = state.AiStorage.RootPath,
            });
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
        finally
        {
            Interlocked.Exchange(ref _aiStorageChangeActive, 0);
        }
    }

    private async Task DiscardPendingAiStorageMigrationAsync()
    {
        if (Interlocked.CompareExchange(ref _aiStorageChangeActive, 1, 0) != 0)
        {
            PostWorkspaceError("AI_STORAGE_BUSY", "Một thao tác chuyển thư mục AI đang chạy.");
            return;
        }

        try
        {
            PostMessage(new { type = "ai-storage:busy", operation = "discard" });
            var state = await _workspaceCoordinator.DiscardPendingAiStorageMigrationAsync(
                _lifetimeCancellation.Token);
            PostMessage(new { type = "project:state", project = state });
            PostMessage(new { type = "ai-storage:discarded" });
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
        finally
        {
            Interlocked.Exchange(ref _aiStorageChangeActive, 0);
        }
    }

    private async Task UpdateOriginalSubtitleRemovalAsync(JsonElement message)
    {
        if (!message.TryGetProperty("enabled", out var enabledElement)
            || enabledElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
            || !TryGetRequiredString(message, "mode", out var mode)
            || !TryGetFiniteDouble(message, "x", out var x)
            || !TryGetFiniteDouble(message, "y", out var y)
            || !TryGetFiniteDouble(message, "width", out var width)
            || !TryGetFiniteDouble(message, "height", out var height))
        {
            PostWorkspaceError("PROJECT_SETTINGS_INVALID", "Thiết lập vùng xóa phụ đề gốc không hợp lệ.");
            return;
        }

        try
        {
            var regions = new List<SubtitleRemovalRegionSettings>();
            if (message.TryGetProperty("regions", out var regionsElement))
            {
                if (regionsElement.ValueKind != JsonValueKind.Array
                    || regionsElement.GetArrayLength() > DesktopWorkspaceCoordinator.MaxSubtitleRemovalRegions
                    || (enabledElement.GetBoolean() && regionsElement.GetArrayLength() == 0))
                {
                    PostWorkspaceError("PROJECT_SETTINGS_INVALID", "Danh sách vùng che không hợp lệ.");
                    return;
                }

                foreach (var regionElement in regionsElement.EnumerateArray())
                {
                    if (regionElement.ValueKind != JsonValueKind.Object
                        || !TryGetFiniteDouble(regionElement, "x", out var regionX)
                        || !TryGetFiniteDouble(regionElement, "y", out var regionY)
                        || !TryGetFiniteDouble(regionElement, "width", out var regionWidth)
                        || !TryGetFiniteDouble(regionElement, "height", out var regionHeight))
                    {
                        PostWorkspaceError("PROJECT_SETTINGS_INVALID", "Tọa độ vùng che không hợp lệ.");
                        return;
                    }

                    var regionId = regionElement.TryGetProperty("id", out var idElement)
                        && idElement.ValueKind == JsonValueKind.String
                        ? idElement.GetString() ?? string.Empty
                        : string.Empty;
                    regions.Add(new SubtitleRemovalRegionSettings
                    {
                        Id = regionId,
                        X = regionX,
                        Y = regionY,
                        Width = regionWidth,
                        Height = regionHeight,
                    });
                }
            }
            else
            {
                regions.Add(new SubtitleRemovalRegionSettings
                {
                    Id = "legacy",
                    X = x,
                    Y = y,
                    Width = width,
                    Height = height,
                });
            }

            var state = await _workspaceCoordinator.UpdateOriginalSubtitleRemovalAsync(
                enabledElement.GetBoolean(),
                mode,
                x,
                y,
                width,
                height,
                regions,
                _lifetimeCancellation.Token);
            PostMessage(new { type = "project:state", project = state });
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
    }

    private async Task UpdateVideoTransformAsync(JsonElement message)
    {
        if (!message.TryGetProperty("flipHorizontal", out var horizontalElement)
            || horizontalElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
            || !message.TryGetProperty("flipVertical", out var verticalElement)
            || verticalElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            PostWorkspaceError("PROJECT_VIDEO_TRANSFORM_INVALID", "Thiết lập lật video không hợp lệ.");
            return;
        }

        try
        {
            var state = await _workspaceCoordinator.UpdateVideoTransformAsync(
                horizontalElement.GetBoolean(),
                verticalElement.GetBoolean(),
                _lifetimeCancellation.Token);
            PostMessage(new { type = "project:state", project = state });
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
    }

    private async Task UpdateSubtitleStyleAsync(JsonElement message)
    {
        SubtitleStyleSettings? style;
        try
        {
            style = JsonSerializer.Deserialize<SubtitleStyleSettings>(message.GetRawText(), _jsonOptions);
        }
        catch (JsonException)
        {
            style = null;
        }

        if (!SubtitleStyleRules.TryValidate(style, out var error))
        {
            PostWorkspaceError("PROJECT_SUBTITLE_STYLE_INVALID", error);
            return;
        }

        try
        {
            var state = await _workspaceCoordinator.UpdateSubtitleStyleAsync(
                style!,
                _lifetimeCancellation.Token);
            PostMessage(new { type = "project:state", project = state });
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
    }

    private async Task UpdateVietnameseSubtitlesEnabledAsync(JsonElement message)
    {
        if (!message.TryGetProperty("enabled", out var enabledElement)
            || enabledElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            PostWorkspaceError("PROJECT_SUBTITLE_VISIBILITY_INVALID", "Thiết lập hiển thị phụ đề Việt không hợp lệ.");
            return;
        }

        try
        {
            var state = await _workspaceCoordinator.UpdateVietnameseSubtitlesEnabledAsync(
                enabledElement.GetBoolean(),
                _lifetimeCancellation.Token);
            PostMessage(new { type = "project:state", project = state });
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
    }

    private static bool TryGetFiniteDouble(JsonElement message, string propertyName, out double value)
    {
        value = 0;
        return message.TryGetProperty(propertyName, out var element)
            && element.ValueKind == JsonValueKind.Number
            && element.TryGetDouble(out value)
            && double.IsFinite(value);
    }

    private async Task SendProjectListAsync()
    {
        if (!_authSessionManager.CurrentState.IsAuthenticated)
        {
            return;
        }

        try
        {
            var projects = await _workspaceCoordinator.ListAsync(_lifetimeCancellation.Token);
            PostMessage(new { type = "project:list", projects });
            await RequestHomeCoverThumbnailsAsync();
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
    }

    private async Task RequestHomeCoverThumbnailsAsync()
    {
        if (!_authSessionManager.CurrentState.IsAuthenticated)
        {
            return;
        }

        try
        {
            var coverRequests = await _workspaceCoordinator.ListCoverRequestsAsync(_lifetimeCancellation.Token);
            if (coverRequests.Count > 0)
            {
                _coverThumbnails.Request(coverRequests);
            }
        }
        catch (OperationCanceledException)
        {
            // App shutting down.
        }
        catch (Exception exception)
        {
#if !DEBUG
            _ = exception;
#else
            System.Diagnostics.Debug.WriteLine(exception);
#endif
        }
    }

    private async Task SendProjectRecoveryAsync()
    {
        await SendProjectListAsync();
        if (_authSessionManager.CurrentState.IsAuthenticated
            && _workspaceCoordinator.CurrentProject is not null)
        {
            PostMessage(new
            {
                type = "project:state",
                project = _workspaceCoordinator.GetCurrentState(),
            });
            return;
        }

        PostMessage(new { type = "project:idle" });
    }

    private async Task PrepareAudioAsync()
    {
        try
        {
            PostMessage(new { type = "job:busy", operation = "prepare-audio" });
            var state = await _workspaceCoordinator.PrepareAudioAsync(_lifetimeCancellation.Token);
            PostMessage(new { type = "project:state", project = state });
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
    }

    private async Task TranscribeAsync()
    {
        try
        {
            PostMessage(new { type = "job:busy", operation = "transcribe" });
            var state = await _workspaceCoordinator.TranscribeAsync(_lifetimeCancellation.Token);
            PostMessage(new { type = "project:state", project = state });
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
    }

    private async Task RunOcrAsync(JsonElement message)
    {
        OcrRegionSettings? selectedRegion = null;
        if (message.TryGetProperty("ocrRegion", out var regionElement))
        {
            if (regionElement.ValueKind != JsonValueKind.Object
                || !TryGetFiniteDouble(regionElement, "x", out var x)
                || !TryGetFiniteDouble(regionElement, "y", out var y)
                || !TryGetFiniteDouble(regionElement, "width", out var width)
                || !TryGetFiniteDouble(regionElement, "height", out var height))
            {
                PostWorkspaceError("OCR_REGION_INVALID", "Vùng quét OCR không hợp lệ.");
                return;
            }

            selectedRegion = new OcrRegionSettings
            {
                X = x,
                Y = y,
                Width = width,
                Height = height,
            };
        }

        try
        {
            PostMessage(new { type = "job:busy", operation = "ocr" });
            var state = await _workspaceCoordinator.RunOcrAsync(
                selectedRegion,
                _lifetimeCancellation.Token);
            PostMessage(new { type = "project:state", project = state });
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
    }

    private async Task TranslateAsync(JsonElement message)
    {
        var translationRunMode = message.TryGetProperty("translationMode", out var modeElement)
            && modeElement.ValueKind == JsonValueKind.String
                ? modeElement.GetString()
                : null;
        await RunWorkspaceJobAsync(
            "translate",
            token => _workspaceCoordinator.TranslateAsync(token, translationRunMode));
    }

    private async Task SynthesizeVoiceAsync(JsonElement message)
    {
        var voiceId = message.TryGetProperty("voiceId", out var voiceIdElement)
            && voiceIdElement.ValueKind == JsonValueKind.String
                ? voiceIdElement.GetString()
                : null;
        var speed = message.TryGetProperty("speed", out var speedElement)
            && speedElement.TryGetInt32(out var parsedSpeed)
                ? parsedSpeed
                : (int?)null;
        var apiKey = message.TryGetProperty("apiKey", out var apiKeyElement)
            && apiKeyElement.ValueKind == JsonValueKind.String
                ? apiKeyElement.GetString()
                : null;
        var forcePhraseRegeneration = message.TryGetProperty("forcePhraseRegeneration", out var forceElement)
            && forceElement.ValueKind is JsonValueKind.True or JsonValueKind.False
            && forceElement.GetBoolean();
        await RunWorkspaceJobAsync(
            "synthesize-voice",
            token => _workspaceCoordinator.SynthesizeVoiceAsync(
                voiceId,
                speed,
                apiKey,
                forcePhraseRegeneration,
                token));
    }

    private async Task RunWorkspaceJobAsync(
        string operation,
        Func<CancellationToken, Task<DesktopProjectState>> start)
    {
        try
        {
            PostMessage(new { type = "job:busy", operation });
            var state = await start(_lifetimeCancellation.Token);
            PostMessage(new { type = "project:state", project = state });
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
    }

    private async Task ChangeJobStateAsync(JsonElement message, string operation)
    {
        if (!TryGetRequiredString(message, "jobId", out var jobText)
            || !Guid.TryParse(jobText, out var jobId))
        {
            PostWorkspaceError("JOB_ID_INVALID", "Mã công việc không hợp lệ.");
            return;
        }

        try
        {
            PostMessage(new { type = "job:busy", operation, jobId });
            var translationRunMode = message.TryGetProperty("translationMode", out var modeElement)
                && modeElement.ValueKind == JsonValueKind.String
                    ? modeElement.GetString()
                    : null;
            var state = operation switch
            {
                "pause" => await _workspaceCoordinator.PauseJobAsync(jobId, _lifetimeCancellation.Token),
                "resume" => await _workspaceCoordinator.ResumeJobAsync(jobId, _lifetimeCancellation.Token),
                "retry" => await _workspaceCoordinator.RetryJobAsync(
                    jobId,
                    _lifetimeCancellation.Token,
                    translationRunMode),
                "cancel" => await _workspaceCoordinator.CancelJobAsync(jobId, _lifetimeCancellation.Token),
                _ => throw new InvalidOperationException("Thao tác job không được hỗ trợ."),
            };
            PostMessage(new { type = "project:state", project = state });
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
    }

    private async Task ImportSrtAsync()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Nhập phụ đề SRT UTF-8",
            Filter = "Phụ đề SubRip|*.srt",
            CheckFileExists = true,
            Multiselect = false,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            PostMessage(new { type = "subtitle:cancelled", operation = "import" });
            return;
        }

        try
        {
            PostMessage(new { type = "subtitle:busy", operation = "import" });
            var state = await _workspaceCoordinator.ImportSrtAsync(
                dialog.FileName,
                _lifetimeCancellation.Token);
            PostMessage(new { type = "project:state", project = state });
            PostMessage(new { type = "subtitle:saved", operation = "import" });
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
    }

    private async Task UpdateSubtitleAsync(JsonElement message)
    {
        if (!TryGetRequiredString(message, "cueId", out var cueText)
            || !Guid.TryParse(cueText, out var cueId)
            || !TryGetRequiredString(message, "original", out var original, trim: false)
            || !message.TryGetProperty("translated", out var translatedElement)
            || translatedElement.ValueKind != JsonValueKind.String)
        {
            PostWorkspaceError("SUBTITLE_REQUEST_INVALID", "Nội dung phụ đề không hợp lệ.");
            return;
        }

        try
        {
            PostMessage(new { type = "subtitle:busy", operation = "update" });
            var state = await _workspaceCoordinator.UpdateSubtitleAsync(
                cueId,
                original,
                translatedElement.GetString() ?? string.Empty,
                _lifetimeCancellation.Token);
            PostMessage(new { type = "project:state", project = state });
            PostMessage(new { type = "subtitle:saved", operation = "update" });
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
    }

    private async Task UpdateSubtitleVoiceAsync(JsonElement message)
    {
        if (!TryGetRequiredString(message, "cueId", out var cueText)
            || !Guid.TryParse(cueText, out var cueId)
            || !TryGetRequiredString(message, "speaker", out var speaker))
        {
            PostWorkspaceError("SUBTITLE_VOICE_REQUEST_INVALID", "Thiết lập giọng đọc của phân đoạn không hợp lệ.");
            return;
        }

        string? voiceId = null;
        if (message.TryGetProperty("voiceId", out var voiceElement)
            && voiceElement.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
        {
            if (voiceElement.ValueKind != JsonValueKind.String)
            {
                PostWorkspaceError("SUBTITLE_VOICE_REQUEST_INVALID", "Mã giọng đọc không hợp lệ.");
                return;
            }

            voiceId = voiceElement.GetString();
        }

        try
        {
            var state = await _workspaceCoordinator.UpdateSubtitleVoiceAsync(
                cueId,
                speaker,
                voiceId,
                _lifetimeCancellation.Token);
            PostMessage(new { type = "project:state", project = state });
            PostMessage(new { type = "subtitle:saved", operation = "voice" });
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
    }

    private async Task EditTimelineAsync(JsonElement message, string operation)
    {
        if (!TryGetRequiredString(message, "cueId", out var cueText)
            || !Guid.TryParse(cueText, out var cueId))
        {
            PostWorkspaceError("SUBTITLE_REQUEST_INVALID", "Mã phân đoạn phụ đề không hợp lệ.");
            return;
        }

        var requiresPosition = operation is "split" or "align";
        var positionSeconds = 0d;
        if (requiresPosition
            && (!message.TryGetProperty("positionSeconds", out var positionElement)
                || positionElement.ValueKind != JsonValueKind.Number
                || !positionElement.TryGetDouble(out positionSeconds)
                || !double.IsFinite(positionSeconds)))
        {
            PostWorkspaceError("SUBTITLE_REQUEST_INVALID", "Vị trí playhead không hợp lệ.");
            return;
        }

        try
        {
            PostMessage(new { type = "subtitle:busy", operation });
            var state = operation switch
            {
                "split" => await _workspaceCoordinator.SplitSubtitleCueAsync(
                    cueId, positionSeconds, _lifetimeCancellation.Token),
                "align" => await _workspaceCoordinator.AlignSubtitleCueAsync(
                    cueId, positionSeconds, _lifetimeCancellation.Token),
                "duplicate" => await _workspaceCoordinator.DuplicateSubtitleCueAsync(
                    cueId, _lifetimeCancellation.Token),
                "delete" => await _workspaceCoordinator.DeleteSubtitleCueAsync(
                    cueId, _lifetimeCancellation.Token),
                _ => throw new InvalidOperationException("Thao tác timeline không được hỗ trợ."),
            };
            PostMessage(new { type = "project:state", project = state });
            PostMessage(new { type = "subtitle:saved", operation = "timeline" });
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
    }

    private async Task UpdateOcrRegionAsync(JsonElement message)
    {
        if (!TryGetFiniteDouble(message, "x", out var x)
            || !TryGetFiniteDouble(message, "y", out var y)
            || !TryGetFiniteDouble(message, "width", out var width)
            || !TryGetFiniteDouble(message, "height", out var height))
        {
            PostWorkspaceError("OCR_REGION_INVALID", "Tọa độ vùng quét OCR không hợp lệ.");
            return;
        }

        try
        {
            var state = await _workspaceCoordinator.UpdateOcrRegionAsync(
                new OcrRegionSettings
                {
                    X = x,
                    Y = y,
                    Width = width,
                    Height = height,
                },
                _lifetimeCancellation.Token);
            PostMessage(new { type = "project:state", project = state });
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
    }

    private async Task PreviewOcrAsync(JsonElement message)
    {
        var requestId = message.TryGetProperty("requestId", out var requestIdElement)
            && requestIdElement.ValueKind == JsonValueKind.String
            ? requestIdElement.GetString() ?? string.Empty
            : string.Empty;
        if (requestId.Length is < 1 or > 100
            || !TryGetFiniteDouble(message, "timeSeconds", out var timeSeconds)
            || !TryGetFiniteDouble(message, "x", out var x)
            || !TryGetFiniteDouble(message, "y", out var y)
            || !TryGetFiniteDouble(message, "width", out var width)
            || !TryGetFiniteDouble(message, "height", out var height))
        {
            PostMessage(new
            {
                type = "ocr:preview:failed",
                requestId,
                message = "Yêu cầu quét thử OCR không hợp lệ.",
            });
            return;
        }

        try
        {
            var result = await _workspaceCoordinator.PreviewOcrAsync(
                timeSeconds,
                new OcrRegionSettings
                {
                    X = x,
                    Y = y,
                    Width = width,
                    Height = height,
                },
                _lifetimeCancellation.Token);
            PostMessage(new { type = "ocr:preview:result", requestId, result });
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            PostMessage(new
            {
                type = "ocr:preview:failed",
                requestId,
                message = exception.Message,
            });
        }
    }

    private async Task ActivateSubtitleTrackAsync(JsonElement message)
    {
        if (!TryGetRequiredString(message, "trackId", out var trackText)
            || !Guid.TryParse(trackText, out var trackId))
        {
            PostWorkspaceError("SUBTITLE_TRACK_ID_INVALID", "Nguồn phụ đề không hợp lệ.");
            return;
        }

        try
        {
            PostMessage(new { type = "subtitle:busy", operation = "activate-track" });
            var state = await _workspaceCoordinator.ActivateSubtitleTrackAsync(
                trackId,
                _lifetimeCancellation.Token);
            PostMessage(new { type = "project:state", project = state });
            PostMessage(new { type = "subtitle:saved", operation = "activate-track" });
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
    }

    private void ServeTimelineThumbnail(
        CoreWebView2WebResourceRequestedEventArgs eventArgs,
        string absolutePath)
    {
        ServeCachedJpeg(eventArgs, _timelineThumbnails.TryResolveCachedPath(absolutePath));
    }

    private void ServeProjectCoverThumbnail(
        CoreWebView2WebResourceRequestedEventArgs eventArgs,
        string absolutePath)
    {
        ServeCachedJpeg(eventArgs, _coverThumbnails.TryResolveCachedPath(absolutePath));
    }

    private void ServeCachedJpeg(
        CoreWebView2WebResourceRequestedEventArgs eventArgs,
        string? cachedPath)
    {
        if (cachedPath is null)
        {
            eventArgs.Response = _webView.CoreWebView2.Environment.CreateWebResourceResponse(
                Stream.Null,
                404,
                "Not Found",
                "Cache-Control: no-store");
            return;
        }

        var file = new FileInfo(cachedPath);
        Stream content = Stream.Null;
        if (!string.Equals(eventArgs.Request.Method, "HEAD", StringComparison.OrdinalIgnoreCase))
        {
            content = new FileStream(
                cachedPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read | FileShare.Delete,
                64 * 1024,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
        }
        eventArgs.Response = _webView.CoreWebView2.Environment.CreateWebResourceResponse(
            content,
            200,
            "OK",
            string.Join("\r\n",
            [
                "Content-Type: image/jpeg",
                $"Content-Length: {file.Length}",
                $"Access-Control-Allow-Origin: https://{AppHostName}",
                "Cache-Control: private, max-age=31536000, immutable",
            ]));
    }

    private async Task UpdateVoicePhraseBoundaryAsync(JsonElement message)
    {
        if (!TryGetRequiredString(message, "previousCueId", out var previousCueText)
            || !Guid.TryParse(previousCueText, out var previousCueId)
            || !TryGetRequiredString(message, "nextCueId", out var nextCueText)
            || !Guid.TryParse(nextCueText, out var nextCueId)
            || !TryGetRequiredString(message, "mode", out var mode))
        {
            PostWorkspaceError("VOICE_BOUNDARY_REQUEST_INVALID", "Ranh giới cụm thoại không hợp lệ.");
            return;
        }

        try
        {
            PostMessage(new { type = "subtitle:busy", operation = "voice-boundary" });
            var state = await _workspaceCoordinator.UpdateVoicePhraseBoundaryAsync(
                previousCueId,
                nextCueId,
                mode,
                _lifetimeCancellation.Token);
            PostMessage(new { type = "project:state", project = state });
            PostMessage(new { type = "subtitle:saved", operation = "voice-boundary" });
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
    }

    private async Task ExportSrtAsync()
    {
        using var dialog = new SaveFileDialog
        {
            Title = "Xuất phụ đề SRT",
            Filter = "Phụ đề SubRip|*.srt",
            DefaultExt = "srt",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = "phu-de-tieng-viet.srt",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            PostMessage(new { type = "subtitle:cancelled", operation = "export" });
            return;
        }

        try
        {
            PostMessage(new { type = "subtitle:busy", operation = "export" });
            await _workspaceCoordinator.ExportSrtAsync(dialog.FileName, _lifetimeCancellation.Token);
            PostMessage(new { type = "subtitle:saved", operation = "export" });
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
    }

    private async Task ExportVideoAsync()
    {
        if (_workspaceCoordinator.CurrentProject?.SourceVideo is null)
        {
            PostWorkspaceError("MEDIA_SOURCE_MISSING", "Hãy nhập video trước khi xuất.");
            return;
        }

        using var dialog = new SaveFileDialog
        {
            Title = "Xuất video tiếng Việt",
            Filter = "Video MP4|*.mp4",
            DefaultExt = "mp4",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = $"tool-vietsub-{DateTime.Now:yyyyMMdd-HHmm}.mp4",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        await RunWorkspaceJobAsync(
            "export-video",
            token => _workspaceCoordinator.ExportVideoAsync(dialog.FileName, token));
    }

    private void RequestTimelineThumbnails(JsonElement message)
    {
        var project = _workspaceCoordinator.CurrentProject;
        var source = project?.SourceVideo;
        if (project is null
            || source is null
            || !message.TryGetProperty("sourceSha256", out var shaElement)
            || !string.Equals(
                shaElement.GetString(),
                source.Sha256,
                StringComparison.OrdinalIgnoreCase)
            || !message.TryGetProperty("indices", out var indicesElement)
            || indicesElement.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        var indices = indicesElement
            .EnumerateArray()
            .Take(64)
            .Where(item => item.TryGetInt32(out _))
            .Select(item => item.GetInt32())
            .Where(index => index is >= 0 and < TimelineThumbnailService.ThumbnailCount)
            .Distinct()
            .ToArray();
        if (indices.Length == 0) return;

        try
        {
            _timelineThumbnails.Request(
                project.ProjectId,
                _workspaceCoordinator.GetCurrentSourcePath(),
                source.Sha256,
                source.Metadata.DurationSeconds,
                indices);
        }
        catch (Exception exception) when (exception is ArgumentException
            or FileNotFoundException
            or InvalidOperationException)
        {
#if DEBUG
            System.Diagnostics.Debug.WriteLine(exception);
#endif
        }
    }

    private async Task OpenVideoAsync(JsonElement message)
    {
        if (_workspaceCoordinator.CurrentProject is null)
        {
            PostWorkspaceError("PROJECT_REQUIRED", "Hãy tạo hoặc mở một dự án trước khi nhập video.");
            return;
        }

        using var dialog = new OpenFileDialog
        {
            Title = "Chọn video cần dịch và lồng tiếng",
            Filter = "Video được hỗ trợ|*.mp4;*.mkv;*.mov;*.webm|Tất cả tệp|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };

        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        var mode = message.TryGetProperty("mode", out var modeElement)
            && string.Equals(modeElement.GetString(), "link", StringComparison.OrdinalIgnoreCase)
            ? MediaImportMode.Link
            : MediaImportMode.Copy;
        if (!_ffmpegProvisioner.GetStatus().Ready)
        {
            _pendingVideoImport = new PendingVideoImport(dialog.FileName, mode);
            PostMessage(new
            {
                type = "ffmpeg:install:required",
                status = _ffmpegProvisioner.GetStatus(),
                fileName = Path.GetFileName(dialog.FileName),
            });
            return;
        }

        await ImportVideoFileAsync(dialog.FileName, mode);
    }

    private async Task ImportVideoFileAsync(string fileName, MediaImportMode mode)
    {
        try
        {
            PostMessage(new
            {
                type = "video:import:started",
                fileName = Path.GetFileName(fileName),
                mode = mode.ToString().ToUpperInvariant(),
            });
            var state = await _workspaceCoordinator.ImportVideoAsync(
                fileName,
                mode,
                _lifetimeCancellation.Token);
            PostMessage(new { type = "project:state", project = state });
            PostMessage(new { type = "video:import:completed", video = state.Video });
            await SendProjectListAsync();
        }
        catch (OperationCanceledException)
        {
            PostWorkspaceError("MEDIA_IMPORT_CANCELLED", "Đã hủy nhập video.");
        }
        catch (Exception exception)
        {
            HandleWorkspaceException(exception);
        }
    }

    private async Task InstallFfmpegAsync(JsonElement message)
    {
        if (_ffmpegInstallCancellation is not null)
        {
            PostMessage(new
            {
                type = "ffmpeg:install:failed",
                code = "FFMPEG_INSTALL_BUSY",
                message = "Một lượt cài FFmpeg đang chạy.",
            });
            return;
        }

        var force = message.TryGetProperty("force", out var forceElement)
            && forceElement.ValueKind is JsonValueKind.True or JsonValueKind.False
            && forceElement.GetBoolean();
        using var installCancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCancellation.Token);
        _ffmpegInstallCancellation = installCancellation;
        var progress = new Progress<FfmpegInstallProgress>(value =>
        {
            // Progress callbacks may run after the installer has returned on the UI thread.
            if (_ffmpegInstallCancellation != installCancellation) return;

            PostMessage(new
            {
                type = "ffmpeg:install:progress",
                progress = value,
            });
        });
        FfmpegRuntimeStatus? installed = null;
        object notification;
        try
        {
            installed = await _ffmpegProvisioner.EnsureReadyAsync(
                progress,
                force,
                installCancellation.Token);
            notification = new { type = "ffmpeg:install:completed", status = installed };
        }
        catch (OperationCanceledException) when (installCancellation.IsCancellationRequested)
        {
            if (_lifetimeCancellation.IsCancellationRequested) return;

            notification = new { type = "ffmpeg:install:cancelled", status = _ffmpegProvisioner.GetStatus() };
        }
        catch (Exception exception)
        {
            var installError = exception as FfmpegRuntimeException;
            if (installError is null)
            {
                AppendWebViewDiagnostic("ffmpeg-install-failed", new { exception = exception.ToString() });
            }

            notification = new
            {
                type = "ffmpeg:install:failed",
                code = installError?.Code ?? "FFMPEG_INSTALL_FAILED",
                message = installError?.Message ?? "Không thể hoàn tất cài FFmpeg. Hãy thử cài lại.",
                status = installError is null ? null : _ffmpegProvisioner.GetStatus(),
            };
        }
        finally
        {
            _ffmpegInstallCancellation = null;
        }

        PostMessage(notification);
        if (installed is null) return;

        var pending = _pendingVideoImport;
        _pendingVideoImport = null;
        if (pending is not null)
        {
            await ImportVideoFileAsync(pending.FileName, pending.Mode);
        }
    }

    private void CancelFfmpegInstall()
    {
        _pendingVideoImport = null;
        if (_ffmpegInstallCancellation is not null)
        {
            _ffmpegInstallCancellation.Cancel();
            return;
        }

        PostMessage(new { type = "ffmpeg:install:cancelled", status = _ffmpegProvisioner.GetStatus() });
    }

    private async Task SelectFfmpegFolderAsync()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Chọn thư mục chứa ffmpeg.exe và ffprobe.exe",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false,
            InitialDirectory = _ffmpegProvisioner.ManagedDirectory,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            var status = _ffmpegProvisioner.UseExternalDirectory(dialog.SelectedPath);
            PostMessage(new { type = "ffmpeg:status", status });
            var pending = _pendingVideoImport;
            _pendingVideoImport = null;
            if (pending is not null)
            {
                await ImportVideoFileAsync(pending.FileName, pending.Mode);
            }
        }
        catch (FfmpegRuntimeException exception)
        {
            PostMessage(new
            {
                type = "ffmpeg:install:failed",
                code = exception.Code,
                message = exception.Message,
                status = _ffmpegProvisioner.GetStatus(),
            });
        }
    }

    private void OpenFfmpegFolder()
    {
        var status = _ffmpegProvisioner.GetStatus();
        var directory = status.FfmpegPath is null
            ? status.InstallDirectory
            : Path.GetDirectoryName(status.FfmpegPath) ?? status.InstallDirectory;
        Directory.CreateDirectory(directory);
        var startInfo = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "explorer.exe",
            UseShellExecute = true,
        };
        startInfo.ArgumentList.Add(directory);
        System.Diagnostics.Process.Start(startInfo);
    }

    private void PostFfmpegStatus() => PostMessage(new
    {
        type = "ffmpeg:status",
        status = _ffmpegProvisioner.GetStatus(),
    });

    private void HandleWorkspaceException(Exception exception)
    {
        if (exception is ApiClientException apiException)
        {
            if (apiException.IsAuthenticationFailure)
            {
                PostAuthState(_authSessionManager.CurrentState);
            }

            PostWorkspaceError(apiException.Code, apiException.Message);
            return;
        }

        if (exception is MediaInspectionException mediaException)
        {
            PostWorkspaceError(mediaException.Code, mediaException.Message);
            return;
        }

        if (exception is FfmpegRuntimeException ffmpegException)
        {
            PostWorkspaceError(ffmpegException.Code, ffmpegException.Message);
            return;
        }

        if (exception is SrtException srtException)
        {
            PostWorkspaceError(srtException.Code, srtException.Message);
            return;
        }

        if (exception is LocalModelException modelException)
        {
            PostWorkspaceError(modelException.Code, modelException.Message);
            return;
        }

        var code = exception switch
        {
            UnauthorizedAccessException => "PROJECT_ACCESS_DENIED",
            FileNotFoundException => "PROJECT_NOT_FOUND",
            InvalidDataException => "PROJECT_DATA_INVALID",
            InvalidOperationException => "WORKSPACE_INVALID_OPERATION",
            _ => "WORKSPACE_ERROR",
        };
        PostWorkspaceError(code, exception.Message);
#if DEBUG
        System.Diagnostics.Debug.WriteLine(exception);
#endif
    }

    private void PostWorkspaceError(string code, string message)
    {
        PostMessage(new { type = "workspace:error", code, message });
    }

    private void SendWindowState()
    {
        PostMessage(new
        {
            type = "window:state",
            maximized = _isMainWindowMaximized,
        });
    }

    private async void OnNewWindowRequested(
        object? sender,
        CoreWebView2NewWindowRequestedEventArgs eventArgs)
    {
        var deferral = eventArgs.GetDeferral();
        DetachedPanelForm? panelForm = null;

        try
        {
            eventArgs.Handled = true;
            if (_webViewEnvironment is null
                || !TryReadDetachedPanelId(eventArgs.Uri, out var panelId))
            {
                return;
            }

            if (_detachedPanels.TryGetValue(panelId, out var existing))
            {
                if (!existing.IsDisposed)
                {
                    existing.Show();
                    existing.Activate();
                }
                return;
            }

            var definition = GetDetachedPanelDefinition(panelId);
            var initialBounds = ResolveDetachedPanelBounds(
                panelId,
                definition.DefaultSize,
                definition.MinimumSize);
            panelForm = new DetachedPanelForm(
                panelId,
                definition.Title,
                definition.DefaultSize,
                definition.MinimumSize,
                initialBounds,
                () => GetPanelDockTarget(panelId),
                SendPanelDockPreview,
                DockDetachedPanel,
                _isLightTheme);

            await panelForm.WebView.EnsureCoreWebView2Async(_webViewEnvironment);
            ConfigureDetachedPanelWebView(panelForm.WebView.CoreWebView2);

            _detachedPanels[panelId] = panelForm;
            panelForm.FormClosed += OnDetachedPanelClosed;
            eventArgs.NewWindow = panelForm.WebView.CoreWebView2;
            // Do not make a detached panel an owned window of the main form.
            // Owned forms must stay above their owner, which could cause the
            // main form to appear lost after a maximize/restore operation.
            panelForm.Show();
        }
        catch (Exception exception)
        {
            panelForm?.Dispose();
            AppendWebViewDiagnostic("detached-panel-open-failed", new
            {
                uri = eventArgs.Uri,
                exception = exception.ToString(),
            });
            PostWorkspaceError(
                "DETACHED_PANEL_OPEN_FAILED",
                "Không thể mở cửa sổ riêng. Hãy thử lại.");
        }
        finally
        {
            deferral.Complete();
        }
    }

    private void ConfigureDetachedPanelWebView(CoreWebView2 core)
    {
        var webRoot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        core.SetVirtualHostNameToFolderMapping(
            AppHostName,
            webRoot,
            CoreWebView2HostResourceAccessKind.DenyCors);
        core.AddWebResourceRequestedFilter(
            $"https://{MediaHostName}/video*",
            CoreWebView2WebResourceContext.All);
        core.AddWebResourceRequestedFilter(
            $"https://{MediaHostName}/voice*",
            CoreWebView2WebResourceContext.All);
        core.AddWebResourceRequestedFilter(
            $"https://{MediaHostName}/background-music*",
            CoreWebView2WebResourceContext.All);
        core.AddWebResourceRequestedFilter(
            $"https://{MediaHostName}/thumbnail/*",
            CoreWebView2WebResourceContext.Image);
        core.AddWebResourceRequestedFilter(
            $"https://{MediaHostName}/project-thumbnail/*",
            CoreWebView2WebResourceContext.Image);
        core.WebResourceRequested += OnMediaResourceRequested;
        core.WebMessageReceived += OnWebMessageReceived;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
#if DEBUG
        core.Settings.AreDevToolsEnabled = true;
        core.Settings.AreBrowserAcceleratorKeysEnabled = true;
#else
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
#endif
        core.NavigationStarting += (_, args) =>
        {
            if (!Uri.TryCreate(args.Uri, UriKind.Absolute, out var uri)
                || !string.Equals(uri.Host, AppHostName, StringComparison.OrdinalIgnoreCase))
            {
                args.Cancel = true;
            }
        };
        core.NewWindowRequested += (_, args) => args.Handled = true;
    }

    private void UpdatePanelDockTarget(JsonElement message)
    {
        var panelId = ReadPanelId(message);
        if (panelId is null
            || !TryReadFiniteDouble(message, "x", out var x)
            || !TryReadFiniteDouble(message, "y", out var y)
            || !TryReadFiniteDouble(message, "width", out var width)
            || !TryReadFiniteDouble(message, "height", out var height)
            || !TryReadFiniteDouble(message, "viewportWidth", out var viewportWidth)
            || !TryReadFiniteDouble(message, "viewportHeight", out var viewportHeight)
            || viewportWidth <= 0
            || viewportHeight <= 0
            || width <= 0
            || height <= 0)
        {
            return;
        }

        var scaleX = _webView.ClientSize.Width / viewportWidth;
        var scaleY = _webView.ClientSize.Height / viewportHeight;
        _panelDockTargets[panelId] = new Rectangle(
            (int)Math.Round(x * scaleX),
            (int)Math.Round(y * scaleY),
            Math.Max(1, (int)Math.Round(width * scaleX)),
            Math.Max(1, (int)Math.Round(height * scaleY)));
    }

    private Rectangle? GetPanelDockTarget(string panelId)
    {
        if (WindowState == FormWindowState.Minimized
            || !_panelDockTargets.TryGetValue(panelId, out var clientTarget))
        {
            return null;
        }

        return new Rectangle(_webView.PointToScreen(clientTarget.Location), clientTarget.Size);
    }

    private void SendPanelDockPreview(string panelId, bool active)
    {
        PostMessage(new
        {
            type = "panel:dock-preview",
            panelId,
            active,
        });
    }

    private void DockDetachedPanel(string? panelId)
    {
        if (panelId is null
            || !_detachedPanels.TryGetValue(panelId, out var panelForm)
            || panelForm.IsDisposed
            || panelForm.Disposing)
        {
            return;
        }

        panelForm.Close();
    }

    private void DockAllDetachedPanels()
    {
        foreach (var panelForm in _detachedPanels.Values.ToArray())
        {
            if (!panelForm.IsDisposed && !panelForm.Disposing)
            {
                panelForm.Close();
            }
        }
    }

    private void FocusDetachedPanel(string? panelId)
    {
        if (panelId is null
            || !_detachedPanels.TryGetValue(panelId, out var panelForm)
            || panelForm.IsDisposed
            || panelForm.Disposing)
        {
            return;
        }

        if (panelForm.WindowState == FormWindowState.Minimized)
        {
            panelForm.WindowState = FormWindowState.Normal;
        }
        panelForm.Show();
        panelForm.Activate();
    }

    private void OnDetachedPanelClosed(object? sender, FormClosedEventArgs eventArgs)
    {
        if (sender is not DetachedPanelForm panelForm)
        {
            return;
        }

        panelForm.FormClosed -= OnDetachedPanelClosed;
        var bounds = panelForm.WindowState == FormWindowState.Normal
            ? panelForm.Bounds
            : panelForm.RestoreBounds;
        _detachedPanelBoundsStore.Save(panelForm.PanelId, bounds);
        _detachedPanels.Remove(panelForm.PanelId);
        SendPanelDockPreview(panelForm.PanelId, false);

        if (!_shutdownStarted)
        {
            PostMessage(new
            {
                type = "panel:docked",
                panelId = panelForm.PanelId,
            });
        }
    }

    private Rectangle ResolveDetachedPanelBounds(
        string panelId,
        Size defaultSize,
        Size minimumSize)
    {
        if (_detachedPanelBoundsStore.TryGet(panelId, out var storedBounds))
        {
            return ClampDetachedPanelBounds(storedBounds, minimumSize);
        }

        var target = GetPanelDockTarget(panelId);
        var desiredSize = target is null
            ? defaultSize
            : new Size(
                Math.Max(defaultSize.Width, target.Value.Width),
                Math.Max(defaultSize.Height, target.Value.Height));
        var origin = target?.Location ?? new Point(Left + 56, Top + 56);
        origin.Offset(28, 28);

        var screen = Screen.FromPoint(origin).WorkingArea;
        desiredSize.Width = Math.Min(desiredSize.Width, screen.Width);
        desiredSize.Height = Math.Min(desiredSize.Height, screen.Height);
        origin.X = Math.Clamp(origin.X, screen.Left, screen.Right - desiredSize.Width);
        origin.Y = Math.Clamp(origin.Y, screen.Top, screen.Bottom - desiredSize.Height);
        return new Rectangle(origin, desiredSize);
    }

    private static Rectangle ClampDetachedPanelBounds(Rectangle bounds, Size minimumSize)
    {
        var visibleScreen = Screen.AllScreens.FirstOrDefault(screen =>
            Rectangle.Intersect(screen.WorkingArea, bounds) is { Width: >= 80, Height: >= 60 });
        var screen = visibleScreen?.WorkingArea ?? Screen.PrimaryScreen?.WorkingArea
            ?? new Rectangle(0, 0, 1280, 720);
        var width = Math.Clamp(bounds.Width, minimumSize.Width, screen.Width);
        var height = Math.Clamp(bounds.Height, minimumSize.Height, screen.Height);
        var x = Math.Clamp(bounds.X, screen.Left, screen.Right - width);
        var y = Math.Clamp(bounds.Y, screen.Top, screen.Bottom - height);
        return new Rectangle(x, y, width, height);
    }

    private static bool TryReadDetachedPanelId(string uriText, out string panelId)
    {
        panelId = string.Empty;
        if (!Uri.TryCreate(uriText, UriKind.Absolute, out var uri)
            || !string.Equals(uri.Host, AppHostName, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(uri.AbsolutePath, DetachedPanelHostPath, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            if (parts.Length == 2
                && string.Equals(parts[0], "detachedPanel", StringComparison.OrdinalIgnoreCase))
            {
                var candidate = Uri.UnescapeDataString(parts[1]);
                if (IsKnownPanelId(candidate))
                {
                    panelId = candidate;
                    return true;
                }
            }
        }

        return false;
    }

    private static string? ReadPanelId(JsonElement message)
    {
        if (!message.TryGetProperty("panelId", out var value)
            || value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var panelId = value.GetString();
        return panelId is not null && IsKnownPanelId(panelId) ? panelId : null;
    }

    private static bool TryReadFiniteDouble(JsonElement message, string propertyName, out double value)
    {
        value = 0;
        return message.TryGetProperty(propertyName, out var property)
            && property.TryGetDouble(out value)
            && double.IsFinite(value);
    }

    private static bool TryGetBoolean(JsonElement message, string propertyName, out bool value)
    {
        value = false;
        if (!message.TryGetProperty(propertyName, out var element)
            || element.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            return false;
        }

        value = element.GetBoolean();
        return true;
    }

    private static bool IsKnownPanelId(string panelId) => panelId is
        "settings" or "preview" or "subtitles" or "timeline";

    private static (string Title, Size DefaultSize, Size MinimumSize) GetDetachedPanelDefinition(
        string panelId) => panelId switch
        {
            "settings" => ("Thiết lập", new Size(520, 720), new Size(380, 480)),
            "preview" => ("Xem trước video", new Size(900, 680), new Size(520, 400)),
            "subtitles" => ("Phụ đề và thuộc tính", new Size(560, 720), new Size(420, 480)),
            "timeline" => ("Timeline", new Size(1180, 460), new Size(720, 320)),
            _ => throw new ArgumentOutOfRangeException(nameof(panelId)),
        };

    private void PostUpdateState()
    {
        PostMessage(new
        {
            type = "app:update:state",
            state = _updateCoordinator.State,
        });
    }

    private async Task InstallUpdateAsync()
    {
        if (!string.Equals(_updateCoordinator.State.Status, "ready", StringComparison.Ordinal))
        {
            PostUpdateState();
            return;
        }

        try
        {
            await _workspaceCoordinator.CloseCurrentAsync(_lifetimeCancellation.Token);
            if (await _updateCoordinator.LaunchInstallerAsync(_lifetimeCancellation.Token))
            {
                Close();
            }
        }
        catch (OperationCanceledException) when (_lifetimeCancellation.IsCancellationRequested)
        {
            // Normal application shutdown.
        }
        catch (Exception exception)
        {
            _updateCoordinator.ReportInstallPreparationFailure(exception.Message);
        }
    }

    private void PostMessage(object payload)
    {
        if (IsDisposed || Disposing || !IsHandleCreated)
        {
            return;
        }

        if (InvokeRequired)
        {
            try
            {
                BeginInvoke(() => PostMessage(payload));
            }
            catch (Exception exception) when (exception is InvalidOperationException
                or ObjectDisposedException)
            {
                AppendWebViewDiagnostic("web-message-dispatch-failed", new
                {
                    exception = exception.ToString(),
                });
            }
            return;
        }

        var json = JsonSerializer.Serialize(payload, _jsonOptions);
        TryPostWebMessage(_webView, json, "main");
        foreach (var panelForm in _detachedPanels.Values.ToArray())
        {
            if (!panelForm.IsDisposed && !panelForm.Disposing)
            {
                TryPostWebMessage(panelForm.WebView, json, panelForm.PanelId);
            }
        }
    }

    private void TryPostWebMessage(WebView2 webView, string json, string target)
    {
        try
        {
            webView.CoreWebView2?.PostWebMessageAsJson(json);
        }
        catch (Exception exception) when (exception is InvalidOperationException
            or ObjectDisposedException
            or COMException)
        {
            AppendWebViewDiagnostic("web-message-post-failed", new
            {
                target,
                exception = exception.ToString(),
            });
#if DEBUG
            System.Diagnostics.Debug.WriteLine(exception);
#endif
        }
    }

    private void PostFromAnyThread(object payload, bool includeProjectState = false)
    {
        if (IsDisposed || Disposing || !IsHandleCreated)
        {
            return;
        }

        void Post()
        {
            if (IsDisposed || Disposing)
            {
                return;
            }

            PostMessage(payload);
            if (includeProjectState && _workspaceCoordinator.CurrentProject is not null)
            {
                PostMessage(new
                {
                    type = "project:state",
                    project = _workspaceCoordinator.GetCurrentState(),
                });
            }
        }

        if (InvokeRequired)
        {
            BeginInvoke(Post);
        }
        else
        {
            Post();
        }
    }

    private async void OnFormClosing(object? sender, FormClosingEventArgs eventArgs)
    {
        if (_shutdownCompleted)
        {
            return;
        }

        eventArgs.Cancel = true;
        if (_shutdownStarted)
        {
            return;
        }

        _shutdownStarted = true;
        foreach (var panelForm in _detachedPanels.Values.ToArray())
        {
            panelForm.Close();
        }
        _sessionTimer.Stop();
        StopBoundsAnimation();
        _lifetimeCancellation.Cancel();
        _ffmpegInstallCancellation?.Cancel();
        try
        {
            await _coverThumbnails.DisposeAsync();
            await _timelineThumbnails.DisposeAsync();
            await _workspaceCoordinator.DisposeAsync();
            if (_ffmpegInstallTask is not null)
            {
                await _ffmpegInstallTask;
            }
        }
        catch (Exception exception)
        {
#if !DEBUG
            _ = exception;
#endif
#if DEBUG
            System.Diagnostics.Debug.WriteLine(exception);
#endif
        }

        _shutdownCompleted = true;
        BeginInvoke(Close);
    }

    private void OnFormClosed(object? sender, FormClosedEventArgs eventArgs)
    {
        if (_webViewEnvironment is not null)
        {
            _webViewEnvironment.BrowserProcessExited -= OnWebViewBrowserProcessExited;
        }
        _sessionTimer.Stop();
        StopBoundsAnimation();
        _sessionTimer.Dispose();
        _boundsAnimationTimer.Dispose();
        _lifetimeCancellation.Cancel();
        _lifetimeCancellation.Dispose();
        _updateCoordinator.Dispose();
        _authSessionManager.Dispose();
        _purchaseStatusGate.Dispose();
        _ffmpegProvisioner.Dispose();
    }

    private void ShowStartupError(Exception exception)
    {
        Controls.Clear();
        Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            BackColor = DarkWindowBackColor,
            ForeColor = Color.FromArgb(226, 232, 240),
            Font = new Font("Segoe UI", 11F),
            Padding = new Padding(32),
            TextAlign = ContentAlignment.MiddleCenter,
            Text = $"Không thể khởi tạo giao diện.\n\n{exception.Message}",
        });
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == WmNcHitTest
            && WindowState == FormWindowState.Normal
            && !_isMainWindowMaximized
            && !_isAuthWindowMode)
        {
            base.WndProc(ref message);

            var screenPoint = new Point(
                unchecked((short)(long)message.LParam),
                unchecked((short)((long)message.LParam >> 16)));
            var clientPoint = PointToClient(screenPoint);

            var left = clientPoint.X <= ResizeGrip;
            var right = clientPoint.X >= ClientSize.Width - ResizeGrip;
            var top = clientPoint.Y <= ResizeGrip;
            var bottom = clientPoint.Y >= ClientSize.Height - ResizeGrip;

            message.Result = (left, right, top, bottom) switch
            {
                (true, _, true, _) => (IntPtr)HtTopLeft,
                (_, true, true, _) => (IntPtr)HtTopRight,
                (true, _, _, true) => (IntPtr)HtBottomLeft,
                (_, true, _, true) => (IntPtr)HtBottomRight,
                (true, _, _, _) => (IntPtr)HtLeft,
                (_, true, _, _) => (IntPtr)HtRight,
                (_, _, true, _) => (IntPtr)HtTop,
                (_, _, _, true) => (IntPtr)HtBottom,
                _ => message.Result,
            };

            return;
        }

        base.WndProc(ref message);
    }

    private sealed record PendingVideoImport(string FileName, MediaImportMode Mode);

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(
        IntPtr windowHandle,
        int message,
        int wParam,
        int lParam);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(
        IntPtr windowHandle,
        int attribute,
        ref int attributeValue,
        int attributeSize);
}
