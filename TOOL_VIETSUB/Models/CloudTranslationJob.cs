using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace TOOL_VIETSUB.Models;

[Table("cloud_translation_jobs")]
[Index(nameof(UserId), nameof(RequestId), Name = "UQ_cloud_translation_jobs_user_request", IsUnique = true)]
[Index(nameof(ReservationId), Name = "UQ_cloud_translation_jobs_reservation", IsUnique = true)]
[Index(nameof(StatusCode), nameof(LeaseExpiresAtUtc), nameof(CreatedAtUtc), Name = "IX_cloud_translation_jobs_worker")]
public sealed class CloudTranslationJob
{
    [Key]
    [Column("translation_job_id")]
    public Guid TranslationJobId { get; set; }

    [Column("request_id")]
    public Guid RequestId { get; set; }

    [Column("user_id")]
    public Guid UserId { get; set; }

    [Column("project_id")]
    public Guid? ProjectId { get; set; }

    [Column("local_job_id")]
    public Guid? LocalJobId { get; set; }

    [Column("reservation_id")]
    public Guid ReservationId { get; set; }

    [Column("provider_code")]
    [StringLength(30)]
    [Unicode(false)]
    public string ProviderCode { get; set; } = null!;

    [Column("model_id")]
    [StringLength(160)]
    public string ModelId { get; set; } = null!;

    [Column("status_code")]
    [StringLength(20)]
    [Unicode(false)]
    public string StatusCode { get; set; } = CloudTranslationJobStatuses.Queued;

    [Column("request_hash")]
    [StringLength(64)]
    [Unicode(false)]
    public string RequestHash { get; set; } = null!;

    [Column("encrypted_request_payload")]
    public string EncryptedRequestPayload { get; set; } = null!;

    [Column("encrypted_result_payload")]
    public string? EncryptedResultPayload { get; set; }

    [Column("estimated_input_units", TypeName = "decimal(20,0)")]
    public decimal EstimatedInputUnits { get; set; }

    [Column("estimated_output_units", TypeName = "decimal(20,0)")]
    public decimal EstimatedOutputUnits { get; set; }

    [Column("actual_input_units", TypeName = "decimal(20,0)")]
    public decimal? ActualInputUnits { get; set; }

    [Column("actual_output_units", TypeName = "decimal(20,0)")]
    public decimal? ActualOutputUnits { get; set; }

    [Column("cached_input_units", TypeName = "decimal(20,0)")]
    public decimal? CachedInputUnits { get; set; }

    [Column("api_request_count")]
    public int ApiRequestCount { get; set; }

    [Column("retry_request_count")]
    public int RetryRequestCount { get; set; }

    [Column("usage_source_code")]
    [StringLength(20)]
    [Unicode(false)]
    public string? UsageSourceCode { get; set; }

    [Column("error_code")]
    [StringLength(80)]
    [Unicode(false)]
    public string? ErrorCode { get; set; }

    [Column("error_message")]
    [StringLength(500)]
    public string? ErrorMessage { get; set; }

    [Column("attempt_count")]
    public int AttemptCount { get; set; }

    [Column("lease_id")]
    public Guid? LeaseId { get; set; }

    [Column("lease_expires_at_utc")]
    [Precision(3)]
    public DateTime? LeaseExpiresAtUtc { get; set; }

    [Column("created_at_utc")]
    [Precision(3)]
    public DateTime CreatedAtUtc { get; set; }

    [Column("updated_at_utc")]
    [Precision(3)]
    public DateTime UpdatedAtUtc { get; set; }

    [Column("started_at_utc")]
    [Precision(3)]
    public DateTime? StartedAtUtc { get; set; }

    [Column("completed_at_utc")]
    [Precision(3)]
    public DateTime? CompletedAtUtc { get; set; }

    [Column("result_expires_at_utc")]
    [Precision(3)]
    public DateTime? ResultExpiresAtUtc { get; set; }

    [Column("row_version")]
    public byte[] RowVersion { get; set; } = null!;

    public User User { get; set; } = null!;

    public CloudUsageReservation Reservation { get; set; } = null!;
}

public static class CloudTranslationJobStatuses
{
    public const string Queued = "QUEUED";
    public const string Processing = "PROCESSING";
    public const string Settling = "SETTLING";
    public const string Succeeded = "SUCCEEDED";
    public const string Failed = "FAILED";
    public const string Unknown = "UNKNOWN";
    public const string Cancelled = "CANCELLED";

    public static bool IsTerminal(string status) =>
        status is Succeeded or Failed or Unknown or Cancelled;
}

public static class CloudTranslationUsageSources
{
    public const string Provider = "PROVIDER";
    public const string Estimated = "ESTIMATED";
}
