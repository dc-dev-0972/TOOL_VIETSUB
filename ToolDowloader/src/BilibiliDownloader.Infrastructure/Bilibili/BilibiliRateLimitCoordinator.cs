using BilibiliDownloader.Application.Interfaces;
using BilibiliDownloader.Domain.Entities;
using BilibiliDownloader.Infrastructure.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using BilibiliDownloader.Infrastructure.Configuration;

namespace BilibiliDownloader.Infrastructure.Bilibili;

/// <summary>
/// A process-wide, persisted circuit breaker for Bilibili public API calls.
/// Bilibili throttles the public fingerprint/IP, not an individual channel, so
/// every channel scan and video request must share this state.
/// </summary>
public sealed class BilibiliRateLimitCoordinator(
    IDbContextFactory<AppDbContext> contextFactory,
    ILogger<BilibiliRateLimitCoordinator> logger,
    IOptions<ChannelScanOptions>? options = null) : IBilibiliRateLimitCoordinator, IDisposable
{
    private readonly TimeSpan _firstCooldown = TimeSpan.FromMinutes(Math.Clamp(
        options?.Value.RateLimitCooldownFirstMinutes ?? 5,
        1,
        120));
    private readonly TimeSpan _secondCooldown = TimeSpan.FromMinutes(Math.Clamp(
        options?.Value.RateLimitCooldownSecondMinutes ?? 15,
        1,
        240));
    private readonly TimeSpan _maximumCooldown = TimeSpan.FromMinutes(Math.Clamp(
        options?.Value.RateLimitCooldownMaximumMinutes ?? 30,
        1,
        360));
    private readonly SemaphoreSlim _gate = new(1, 1);
    private BilibiliRateLimitState? _state;

    public async Task WaitIfNeededAsync(
        IProgress<TimeSpan>? progress = null,
        CancellationToken cancellationToken = default)
    {
        while (true)
        {
            DateTime? cooldownUntil;
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var state = await GetStateAsync(cancellationToken).ConfigureAwait(false);
                cooldownUntil = state.CooldownUntilUtc;
            }
            finally
            {
                _gate.Release();
            }

            var remaining = cooldownUntil is null
                ? TimeSpan.Zero
                : cooldownUntil.Value - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero)
            {
                progress?.Report(TimeSpan.Zero);
                return;
            }

            progress?.Report(remaining);
            await Task.Delay(
                remaining > TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : remaining,
                cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task RegisterRateLimitAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var state = await GetStateAsync(cancellationToken).ConfigureAwait(false);
            var now = DateTime.UtcNow;
            state.ConsecutiveRateLimits = state.CooldownUntilUtc is not null &&
                                          state.CooldownUntilUtc > now
                ? Math.Max(1, state.ConsecutiveRateLimits + 1)
                : 1;
            var cooldown = state.ConsecutiveRateLimits switch
            {
                1 => _firstCooldown,
                2 => _secondCooldown,
                _ => _maximumCooldown
            };
            state.CooldownUntilUtc = now.Add(cooldown);
            state.LastRateLimitedAtUtc = now;
            state.UpdatedAtUtc = now;
            await SaveStateAsync(state, cancellationToken).ConfigureAwait(false);
            logger.LogWarning(
                "Bilibili public API rate limit registered; cooldown until {CooldownUntilUtc} (consecutive {ConsecutiveRateLimits})",
                state.CooldownUntilUtc,
                state.ConsecutiveRateLimits);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The circuit breaker must not turn a transient SQLite problem into
            // a failed network request. The in-memory state remains active.
            logger.LogWarning(exception, "Unable to persist Bilibili rate-limit state");
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RegisterSuccessAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var state = await GetStateAsync(cancellationToken).ConfigureAwait(false);
            if ((state.CooldownUntilUtc is null || state.CooldownUntilUtc <= DateTime.UtcNow) &&
                state.ConsecutiveRateLimits > 0)
            {
                state.CooldownUntilUtc = null;
                state.ConsecutiveRateLimits = 0;
                state.LastRateLimitedAtUtc = null;
                state.UpdatedAtUtc = DateTime.UtcNow;
                await SaveStateAsync(state, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogDebug(exception, "Unable to persist Bilibili successful-request state");
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<BilibiliRateLimitState> GetStateAsync(CancellationToken cancellationToken)
    {
        if (_state is not null)
        {
            return _state;
        }

        try
        {
            await using var context = await contextFactory
                .CreateDbContextAsync(cancellationToken)
                .ConfigureAwait(false);
            _state = await context.BilibiliRateLimitStates
                .SingleOrDefaultAsync(item => item.Id == 1, cancellationToken)
                .ConfigureAwait(false) ?? new BilibiliRateLimitState
                {
                    Id = 1,
                    UpdatedAtUtc = DateTime.UtcNow
                };
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Unable to load Bilibili rate-limit state; using memory until database is ready");
            _state = new BilibiliRateLimitState
            {
                Id = 1,
                UpdatedAtUtc = DateTime.UtcNow
            };
        }

        return _state;
    }

    private async Task SaveStateAsync(
        BilibiliRateLimitState state,
        CancellationToken cancellationToken)
    {
        await using var context = await contextFactory
            .CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);
        var stored = await context.BilibiliRateLimitStates
            .SingleOrDefaultAsync(item => item.Id == 1, cancellationToken)
            .ConfigureAwait(false);
        if (stored is null)
        {
            context.BilibiliRateLimitStates.Add(state);
        }
        else
        {
            stored.CooldownUntilUtc = state.CooldownUntilUtc;
            stored.ConsecutiveRateLimits = state.ConsecutiveRateLimits;
            stored.LastRateLimitedAtUtc = state.LastRateLimitedAtUtc;
            stored.UpdatedAtUtc = state.UpdatedAtUtc;
            _state = stored;
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public void Dispose() => _gate.Dispose();
}
