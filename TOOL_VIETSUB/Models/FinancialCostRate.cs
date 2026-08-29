using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace TOOL_VIETSUB.Models;

[Table("financial_cost_rates")]
[Index(nameof(RateTypeCode), nameof(ProviderCode), nameof(EffectiveFromUtc),
    Name = "IX_financial_cost_rates_lookup", IsDescending = new[] { false, false, true })]
public sealed class FinancialCostRate
{
    [Key]
    [Column("cost_rate_id")]
    public Guid CostRateId { get; set; }

    [Column("rate_type_code")]
    [StringLength(20)]
    [Unicode(false)]
    public string RateTypeCode { get; set; } = null!;

    [Column("display_name")]
    [StringLength(120)]
    public string DisplayName { get; set; } = null!;

    [Column("provider_code")]
    [StringLength(30)]
    [Unicode(false)]
    public string ProviderCode { get; set; } = null!;

    [Column("model_id")]
    [StringLength(160)]
    public string? ModelId { get; set; }

    [Column("operation_code")]
    [StringLength(40)]
    [Unicode(false)]
    public string? OperationCode { get; set; }

    [Column("unit_code")]
    [StringLength(30)]
    [Unicode(false)]
    public string UnitCode { get; set; } = null!;

    [Column("input_cost_per_million", TypeName = "decimal(19, 8)")]
    public decimal InputCostPerMillion { get; set; }

    [Column("output_cost_per_million", TypeName = "decimal(19, 8)")]
    public decimal OutputCostPerMillion { get; set; }

    [Column("cached_input_cost_per_million", TypeName = "decimal(19, 8)")]
    public decimal CachedInputCostPerMillion { get; set; }

    [Column("request_unit_cost", TypeName = "decimal(19, 8)")]
    public decimal RequestUnitCost { get; set; }

    [Column("flat_unit_cost", TypeName = "decimal(19, 8)")]
    public decimal FlatUnitCost { get; set; }

    [Column("currency_code")]
    [StringLength(3)]
    [Unicode(false)]
    public string CurrencyCode { get; set; } = "USD";

    [Column("exchange_rate_to_vnd", TypeName = "decimal(19, 8)")]
    public decimal ExchangeRateToVnd { get; set; }

    [Column("effective_from_utc")]
    [Precision(3)]
    public DateTime EffectiveFromUtc { get; set; }

    [Column("effective_to_utc")]
    [Precision(3)]
    public DateTime? EffectiveToUtc { get; set; }

    [Column("is_active")]
    public bool IsActive { get; set; } = true;

    [Column("created_by_admin_id")]
    public Guid CreatedByAdminId { get; set; }

    [Column("created_at_utc")]
    [Precision(3)]
    public DateTime CreatedAtUtc { get; set; }

    [Column("updated_at_utc")]
    [Precision(3)]
    public DateTime UpdatedAtUtc { get; set; }

    [Column("row_version")]
    public byte[] RowVersion { get; set; } = null!;

    public User CreatedByAdmin { get; set; } = null!;
}

public static class FinancialCostRateTypes
{
    public const string CloudToken = "CLOUD_TOKEN";
    public const string UsageUnit = "USAGE_UNIT";
}

public static class FinancialCostStatuses
{
    public const string Priced = "PRICED";
    public const string Unpriced = "UNPRICED";
}
