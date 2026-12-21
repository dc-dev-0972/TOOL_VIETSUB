using System.Net;
using BilibiliDownloader.Application.DTOs;
using BilibiliDownloader.Application.Interfaces;
using BilibiliDownloader.Application.Services;
using BilibiliDownloader.Infrastructure.Bilibili;
using BilibiliDownloader.Infrastructure.Configuration;
using BilibiliDownloader.Infrastructure.Database;
using BilibiliDownloader.Infrastructure.Download;
using BilibiliDownloader.Infrastructure.FFmpeg;
using BilibiliDownloader.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BilibiliDownloader.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddBilibiliDownloaderInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<BilibiliOptions>(configuration.GetSection(BilibiliOptions.SectionName));
        services.Configure<DownloadOptions>(configuration.GetSection(DownloadOptions.SectionName));
        services.Configure<FFmpegOptions>(configuration.GetSection(FFmpegOptions.SectionName));
        services.Configure<ChannelScanOptions>(configuration.GetSection(ChannelScanOptions.SectionName));
        services.AddSingleton(serviceProvider =>
        {
            var options = serviceProvider
                .GetRequiredService<Microsoft.Extensions.Options.IOptions<ChannelScanOptions>>()
                .Value;
            return new ChannelScanPolicy(
                Math.Clamp(options.PageSize, 1, 50),
                Math.Clamp(options.RequestDelayMilliseconds, 0, 30_000),
                Math.Clamp(options.DetailRequestDelayMilliseconds, 0, 30_000),
                Math.Clamp(options.MaximumPages, 1, 100_000),
                Math.Clamp(options.MaximumItems, 1, 1_000_000),
                Math.Clamp(options.DownloadPlanWindowSize, 1, 100),
                Math.Clamp(options.MaximumRetries, 0, 5),
                Math.Clamp(options.RetryBaseDelayMilliseconds, 100, 30_000),
                Math.Clamp(options.RateLimitRetryBaseDelayMilliseconds, 1_000, 60_000));
        });

        services.AddSingleton<IFileService, FileStorageService>();
        services.AddDbContextFactory<AppDbContext>((serviceProvider, options) =>
        {
            var files = serviceProvider.GetRequiredService<IFileService>();
            var databasePath = Path.Combine(files.DataDirectory, "bilibili-downloader.db");
            options.UseSqlite($"Data Source={databasePath};Cache=Shared;Foreign Keys=True;Default Timeout=5");
        });

        services.AddSingleton<IDatabaseInitializer, DatabaseInitializer>();
        services.AddSingleton<ISettingsService, SettingsService>();
        services.AddSingleton<IHistoryService, HistoryService>();
        services.AddSingleton<IChannelCatalogService, ChannelCatalogService>();
        services.AddSingleton<IBilibiliRateLimitCoordinator, BilibiliRateLimitCoordinator>();
        services.AddSingleton<BilibiliPublicSessionState>();
        services.AddSingleton<IBilibiliUrlParser, BilibiliUrlParser>();
        services.AddSingleton<IBilibiliChannelUrlParser, BilibiliChannelUrlParser>();
        services.AddSingleton<IRemoteUriValidator, SafeRemoteUriValidator>();
        services.AddTransient<IBilibiliResolver, BilibiliResolver>();
        services.AddTransient<IBilibiliService, BilibiliService>();
        services.AddTransient<IBilibiliChannelResolver, BilibiliChannelResolver>();
        services.AddTransient<IChannelScanService, ChannelScanService>();
        services.AddSingleton<IQualitySelectionService, QualitySelectionService>();
        services.AddSingleton<IFFmpegProcessRunner, FFmpegProcessRunner>();
        services.AddSingleton<IFFmpegEnvironment, FFmpegEnvironment>();
        services.AddSingleton<IFFmpegDiscoveryService, FFmpegDiscoveryService>();
        services.AddSingleton<IFFmpegPackageVerifier, FFmpegPackageVerifier>();
        services.AddSingleton<ISecureArchiveExtractor, SecureZipExtractor>();
        services.AddSingleton<IFFmpegProvisioningService, FFmpegProvisioningService>();
        services.AddSingleton<IFFmpegService, FFmpegService>();
        services.AddSingleton<IDownloadService, DownloadService>();

        services.AddHttpClient("BilibiliApi", (serviceProvider, client) =>
        {
            var options = serviceProvider
                .GetRequiredService<IOptions<BilibiliOptions>>()
                .Value;
            client.BaseAddress = new Uri(options.ApiBaseUrl, UriKind.Absolute);
            client.Timeout = TimeSpan.FromSeconds(options.RequestTimeoutSeconds);
            ConfigureHeaders(client);
        }).ConfigurePrimaryHttpMessageHandler(CreateHandler);
        services.AddSingleton(serviceProvider => new BilibiliClient(
            serviceProvider.GetRequiredService<IHttpClientFactory>().CreateClient("BilibiliApi"),
            serviceProvider.GetRequiredService<IOptions<BilibiliOptions>>(),
            serviceProvider.GetRequiredService<ILogger<BilibiliClient>>(),
            serviceProvider.GetRequiredService<BilibiliPublicSessionState>(),
            serviceProvider.GetRequiredService<IBilibiliRateLimitCoordinator>()));
        services.AddSingleton<IWbiSignatureService, WbiSignatureService>();

        services.AddHttpClient<IThumbnailService, ThumbnailService>(client =>
        {
            client.Timeout = Timeout.InfiniteTimeSpan;
            ConfigureHeaders(client);
        }).ConfigurePrimaryHttpMessageHandler(CreateRemoteMediaHandler);

        services.AddHttpClient<IHttpDownloadClient, HttpDownloadClient>(client =>
        {
            client.Timeout = Timeout.InfiniteTimeSpan;
            ConfigureHeaders(client);
        }).ConfigurePrimaryHttpMessageHandler(CreateRemoteMediaHandler);

        services.AddHttpClient<IFFmpegPackageDownloader, FFmpegPackageDownloader>(client =>
        {
            client.Timeout = Timeout.InfiniteTimeSpan;
            client.DefaultRequestHeaders.UserAgent.ParseAdd("BilibiliDownloader/1.0 FFmpegProvisioner");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/zip, application/octet-stream");
        }).ConfigurePrimaryHttpMessageHandler(CreateHandler);

        services.AddHostedService<ApplicationStartupService>();
        services.AddSingleton<DownloadManager>();
        services.AddSingleton<IDownloadManager>(serviceProvider => serviceProvider.GetRequiredService<DownloadManager>());
        services.AddHostedService(serviceProvider => serviceProvider.GetRequiredService<DownloadManager>());
        services.AddSingleton<ChannelDownloadCoordinator>();
        services.AddSingleton<IChannelDownloadCoordinator>(serviceProvider =>
            serviceProvider.GetRequiredService<ChannelDownloadCoordinator>());
        services.AddHostedService(serviceProvider => serviceProvider.GetRequiredService<ChannelDownloadCoordinator>());
        return services;
    }

    private static HttpMessageHandler CreateHandler() => new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
        UseCookies = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        ConnectTimeout = TimeSpan.FromSeconds(15),
        MaxConnectionsPerServer = 8
    };

    private static HttpMessageHandler CreateRemoteMediaHandler()
    {
        var handler = (SocketsHttpHandler)CreateHandler();
        handler.ConnectCallback = SafeNetworkConnector.ConnectAsync;
        return handler;
    }

    private static void ConfigureHeaders(HttpClient client)
    {
        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) " +
            "AppleWebKit/537.36 (KHTML, like Gecko) Chrome/151.0.0.0 Safari/537.36");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json, text/plain, */*");
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("zh-CN,zh;q=0.9,en;q=0.8");
        client.DefaultRequestHeaders.Referrer = new Uri("https://www.bilibili.com/");
    }
}
