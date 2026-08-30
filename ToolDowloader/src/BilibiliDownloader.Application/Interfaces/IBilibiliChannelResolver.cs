using BilibiliDownloader.Application.DTOs;
using BilibiliDownloader.Domain.Models;

namespace BilibiliDownloader.Application.Interfaces;

public interface IBilibiliChannelResolver
{
    Task<BilibiliChannelDto> ResolveChannelAsync(
        BilibiliChannelInput input,
        CancellationToken cancellationToken);

    Task<BilibiliChannelPageDto> GetVideosPageAsync(
        long channelId,
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<BilibiliVideoPartDto>> GetVideoPartsAsync(
        string bvid,
        CancellationToken cancellationToken);
}
