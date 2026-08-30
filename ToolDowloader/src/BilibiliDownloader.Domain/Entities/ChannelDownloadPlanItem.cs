using BilibiliDownloader.Domain.Enums;

namespace BilibiliDownloader.Domain.Entities;

public sealed class ChannelDownloadPlanItem
{
    public Guid Id { get; set; }
    public Guid PlanId { get; set; }
    public ChannelDownloadPlan? Plan { get; set; }
    public Guid CatalogItemId { get; set; }
    public ChannelCatalogItem? CatalogItem { get; set; }
    public Guid? DownloadJobId { get; set; }
    public ChannelPlanItemStatus Status { get; set; }
    public int AttemptCount { get; set; }
    public string? LastErrorCode { get; set; }
    public string? LastErrorMessage { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
