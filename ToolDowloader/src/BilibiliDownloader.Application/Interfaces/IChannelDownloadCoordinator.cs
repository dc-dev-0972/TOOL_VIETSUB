using BilibiliDownloader.Application.DTOs;
using BilibiliDownloader.Domain.Entities;

namespace BilibiliDownloader.Application.Interfaces;

public interface IChannelDownloadCoordinator
{
    event EventHandler<ChannelDownloadPlan>? PlanChanged;

    Task<Guid> CreatePlanAsync(
        ChannelDownloadPlanRequestDto request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ChannelDownloadPlan>> GetPlansAsync(
        Guid? channelId = null,
        CancellationToken cancellationToken = default);

    Task<bool> CancelPlanAsync(Guid planId, CancellationToken cancellationToken = default);
}
