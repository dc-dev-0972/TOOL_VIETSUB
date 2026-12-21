namespace BilibiliDownloader.Domain.Entities;

/// <summary>
/// Singleton persisted state for Bilibili's public API rate limit.
/// The limit is IP-wide, so it must not be stored only on one channel scan.
/// </summary>
public sealed class BilibiliRateLimitState
{
    public int Id { get; set; } = 1;
    public DateTime? CooldownUntilUtc { get; set; }
    public int ConsecutiveRateLimits { get; set; }
    public DateTime? LastRateLimitedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
