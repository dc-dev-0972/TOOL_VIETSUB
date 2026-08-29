using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace TOOL_VIETSUB.Models;

[Table("financial_adjustments")]
[Index(nameof(OccurredAtUtc), nameof(StatusCode), Name = "IX_financial_adjustments_period", IsDescending = new[] { true, false })]
public sealed class FinancialAdjustment
{
    [Key]
    [Column("adjustment_id")]
    public Guid AdjustmentId { get; set; }

    [Column("adjustment_type_code")]
    [StringLength(24)]
    [Unicode(false)]
    public string AdjustmentTypeCode { get; set; } = null!;

    [Column("order_id")]
    public Guid? OrderId { get; set; }

    [Column("payment_transaction_id")]
    public Guid? PaymentTransactionId { get; set; }

    [Column("description")]
    [StringLength(300)]
    public string Description { get; set; } = null!;

    [Column("amount", TypeName = "decimal(19, 6)")]
    public decimal Amount { get; set; }

    [Column("currency_code")]
    [StringLength(3)]
    [Unicode(false)]
    public string CurrencyCode { get; set; } = "VND";

    [Column("exchange_rate_to_vnd", TypeName = "decimal(19, 8)")]
    public decimal ExchangeRateToVnd { get; set; } = 1m;

    [Column("amount_vnd", TypeName = "decimal(19, 2)")]
    public decimal AmountVnd { get; set; }

    [Column("occurred_at_utc")]
    [Precision(3)]
    public DateTime OccurredAtUtc { get; set; }

    [Column("status_code")]
    [StringLength(12)]
    [Unicode(false)]
    public string StatusCode { get; set; } = FinancialAdjustmentStatuses.Active;

    [Column("created_by_admin_id")]
    public Guid CreatedByAdminId { get; set; }

    [Column("voided_by_admin_id")]
    public Guid? VoidedByAdminId { get; set; }

    [Column("voided_at_utc")]
    [Precision(3)]
    public DateTime? VoidedAtUtc { get; set; }

    [Column("created_at_utc")]
    [Precision(3)]
    public DateTime CreatedAtUtc { get; set; }

    [Column("updated_at_utc")]
    [Precision(3)]
    public DateTime UpdatedAtUtc { get; set; }

    [Column("row_version")]
    public byte[] RowVersion { get; set; } = null!;

    public PurchaseOrder? Order { get; set; }

    public PurchasePaymentTransaction? PaymentTransaction { get; set; }

    public User CreatedByAdmin { get; set; } = null!;

    public User? VoidedByAdmin { get; set; }
}

public static class FinancialAdjustmentTypes
{
    public const string Refund = "REFUND";
    public const string PaymentFee = "PAYMENT_FEE";
    public const string OperatingCost = "OPERATING_COST";
    public const string OtherCost = "OTHER_COST";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        Refund,
        PaymentFee,
        OperatingCost,
        OtherCost,
    };
}

public static class FinancialAdjustmentStatuses
{
    public const string Active = "ACTIVE";
    public const string Void = "VOID";
}
