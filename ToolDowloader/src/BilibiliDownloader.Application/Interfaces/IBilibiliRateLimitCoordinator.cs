namespace BilibiliDownloader.Application.Interfaces;

/// <summary>
/// Coordinates Bilibili's IP-wide public API cooldown across all requests.
/// </summary>
public interface IBilibiliRateLimitCoordinator
{
    Task WaitIfNeededAsync(
        IProgress<TimeSpan>? progress = null,
        CancellationToken cancellationToken = default);

    Task RegisterRateLimitAsync(CancellationToken cancellationToken = default);

    Task RegisterSuccessAsync(CancellationToken cancellationToken = default);
}
