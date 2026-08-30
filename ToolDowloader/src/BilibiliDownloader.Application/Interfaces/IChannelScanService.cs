using BilibiliDownloader.Application.DTOs;
using BilibiliDownloader.Domain.Enums;

namespace BilibiliDownloader.Application.Interfaces;

public interface IChannelScanService
{
    Task<ChannelScanResultDto> ScanAsync(
        string channelInput,
        ChannelScanMode mode,
        IProgress<ChannelScanProgressDto>? progress = null,
        CancellationToken cancellationToken = default);
}
