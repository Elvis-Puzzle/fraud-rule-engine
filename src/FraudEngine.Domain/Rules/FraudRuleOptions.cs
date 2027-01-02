using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace FraudEngine.Domain.Rules;

/// <summary>
/// Thresholds for every rule. Stored in the database as numbered versions, so risk appetite can be
/// tuned without a deployment and every case can be traced to the values that raised it. Every amount is in <see cref="BaseCurrency"/>.
/// </summary>
public sealed record FraudRuleOptions
{
    /// <summary>ISO 4217 code of the currency all thresholds are expressed in.</summary>
    [Required, RegularExpression("^[A-Za-z]{3}$")]
    public string BaseCurrency { get; init; } = "ZAR";

    /// <summary>Value of one unit of each supported foreign currency in <see cref="BaseCurrency"/>.</summary>
    [Required]
    public Dictionary<string, decimal> CurrencyRates { get; init; } = [];

    [Range(1, int.MaxValue)]
    public decimal HighValueThreshold { get; init; } = 50_000m;

    [Range(1, 1440)]
    public int VelocityWindowMinutes { get; init; } = 10;

    [Range(1, 1000)]
    public int VelocityMaxTransactions { get; init; } = 5;

    [Range(1, int.MaxValue)]
    public decimal StructuringSubThreshold { get; init; } = 10_000m;

    [Range(1, int.MaxValue)]
    public decimal StructuringAggregateThreshold { get; init; } = 25_000m;

    [Range(1, 1440)]
    public int StructuringWindowMinutes { get; init; } = 60;

    [Range(1, 1440)]
    public int ImpossibleTravelWindowMinutes { get; init; } = 120;

    /// <summary>IANA time zone the unusual-hour window is expressed in.</summary>
    [Required]
    public string UnusualHourTimeZone { get; init; } = "Africa/Johannesburg";

    [Range(0, 23)]
    public int UnusualHourStart { get; init; } = 0;

    [Range(0, 23)]
    public int UnusualHourEnd { get; init; } = 4;

    [Range(1, int.MaxValue)]
    public decimal UnusualHourAmountThreshold { get; init; } = 5_000m;

    [Range(1, int.MaxValue)]
    public decimal NewPayeeAmountThreshold { get; init; } = 15_000m;

    /// <summary>Kept in its own table, not in the versioned settings: it changes far more often.</summary>
    [JsonIgnore]
    public string[] BlacklistedMerchantCategoryCodes { get; init; } = [];

    /// <inheritdoc cref="BlacklistedMerchantCategoryCodes"/>
    [JsonIgnore]
    public string[] BlacklistedMerchantNames { get; init; } = [];

    [Range(1, 1440)]
    public int DuplicateWindowMinutes { get; init; } = 2;

    [Range(1, 1440)]
    public int HistoryLookbackMinutes { get; init; } = 1440;
}
