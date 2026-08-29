using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using TOOL_VIETSUB_APP.Api;

namespace TOOL_VIETSUB_APP.TOOL_VIETSUB_UPDATER;

public sealed class UpdateApiClient : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _httpClient;
    private readonly bool _ownsClient;

    public UpdateApiClient(HttpClient? httpClient = null, Uri? baseUri = null)
    {
        var configuredUrl = Environment.GetEnvironmentVariable("TOOL_VIETSUB_API_BASE_URL");
        BaseUri = baseUri ?? new Uri(
            string.IsNullOrWhiteSpace(configuredUrl) ? "https://localhost:7198/" : configuredUrl,
            UriKind.Absolute);
        if (BaseUri.Scheme != Uri.UriSchemeHttps && !BaseUri.IsLoopback)
        {
            throw new InvalidOperationException("TOOL_VIETSUB API must use HTTPS outside localhost.");
        }

        if (httpClient is null)
        {
            var handler = new HttpClientHandler { AllowAutoRedirect = false };
            _httpClient = new HttpClient(handler, disposeHandler: true);
            _ownsClient = true;
        }
        else
        {
            _httpClient = httpClient;
        }

        _httpClient.BaseAddress = BaseUri;
        _httpClient.Timeout = Timeout.InfiniteTimeSpan;
        if (!_httpClient.DefaultRequestHeaders.UserAgent.Any())
        {
            _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd($"TOOL-VIETSUB-APP/{CurrentVersion}");
        }
    }

    public Uri BaseUri { get; }

    public HttpClient HttpClient => _httpClient;

    public static string CurrentVersion =>
        typeof(UpdateApiClient).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

    public async Task<AppUpdateManifest?> GetLatestAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            "api/v1/app-updates/latest?channel=stable&platform=win-x64");
        using var response = await _httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<AppUpdateManifest>>(
            JsonOptions,
            cancellationToken);
        if (!response.IsSuccessStatusCode || envelope is null || !envelope.Success || envelope.Data is null)
        {
            throw new HttpRequestException(
                envelope?.Error?.Message ?? $"Máy chủ cập nhật trả về HTTP {(int)response.StatusCode}.",
                inner: null,
                response.StatusCode);
        }

        return envelope.Data;
    }

    public void Dispose()
    {
        if (_ownsClient)
        {
            _httpClient.Dispose();
        }
    }
}
