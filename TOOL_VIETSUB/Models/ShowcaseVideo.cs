using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace TOOL_VIETSUB.Models;

[Table("marketing_showcase_videos")]
public sealed class ShowcaseVideo
{
    [Key]
    [Column("showcase_video_id")]
    public Guid ShowcaseVideoId { get; set; }

    [Column("category_code")]
    [StringLength(30)]
    [Unicode(false)]
    public string CategoryCode { get; set; } = null!;

    [Column("title")]
    [StringLength(120)]
    public string Title { get; set; } = null!;

    [Column("description")]
    [StringLength(500)]
    public string Description { get; set; } = null!;

    [Column("original_file_name")]
    [StringLength(260)]
    public string OriginalFileName { get; set; } = null!;

    [Column("stored_file_name")]
    [StringLength(80)]
    [Unicode(false)]
    public string StoredFileName { get; set; } = null!;

    [Column("content_type")]
    [StringLength(50)]
    [Unicode(false)]
    public string ContentType { get; set; } = null!;

    [Column("file_size_bytes")]
    public long FileSizeBytes { get; set; }

    [Column("checksum_sha256")]
    [StringLength(64)]
    [Unicode(false)]
    public string ChecksumSha256 { get; set; } = null!;

    [Column("poster_file_name")]
    [StringLength(80)]
    [Unicode(false)]
    public string? PosterFileName { get; set; }

    [Column("poster_content_type")]
    [StringLength(50)]
    [Unicode(false)]
    public string? PosterContentType { get; set; }

    [Column("poster_size_bytes")]
    public long? PosterSizeBytes { get; set; }

    [Column("poster_checksum_sha256")]
    [StringLength(64)]
    [Unicode(false)]
    public string? PosterChecksumSha256 { get; set; }

    [Column("status_code")]
    [StringLength(20)]
    [Unicode(false)]
    public string StatusCode { get; set; } = null!;

    [Column("sort_order")]
    public int SortOrder { get; set; }

    [Column("created_by_user_id")]
    public Guid CreatedByUserId { get; set; }

    [Column("updated_by_user_id")]
    public Guid UpdatedByUserId { get; set; }

    [Column("published_at_utc")]
    [Precision(3)]
    public DateTime? PublishedAtUtc { get; set; }

    [Column("created_at_utc")]
    [Precision(3)]
    public DateTime CreatedAtUtc { get; set; }

    [Column("updated_at_utc")]
    [Precision(3)]
    public DateTime UpdatedAtUtc { get; set; }

    [Column("deleted_at_utc")]
    [Precision(3)]
    public DateTime? DeletedAtUtc { get; set; }

    [Column("row_version")]
    public byte[] RowVersion { get; set; } = null!;

    [ForeignKey(nameof(CreatedByUserId))]
    public User CreatedByUser { get; set; } = null!;

    [ForeignKey(nameof(UpdatedByUserId))]
    public User UpdatedByUser { get; set; } = null!;
}
