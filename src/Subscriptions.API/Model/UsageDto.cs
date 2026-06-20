namespace eShop.Subscriptions.API.Model;

/// <summary>
/// The metered usage state of a subscription: the running period-to-date balance and (after a
/// report) the recorded quantity. The charge accrues to the next renewal invoice.
/// </summary>
public sealed record UsageDto
{
    public required long SubscriptionId { get; init; }
    public required string ComponentHandle { get; init; }

    /// <summary>Running period-to-date metered units (the billable unit balance, floored at 0).</summary>
    public required double PeriodToDateUnits { get; init; }

    /// <summary>Per-unit price in cents (e.g. 1 = $0.01).</summary>
    public required long UnitPriceInCents { get; init; }

    /// <summary>Estimated charge accruing this period (units × unit price), to appear on the next invoice.</summary>
    public required long EstimatedPeriodChargeInCents { get; init; }

    // --- present only on a record-usage response ---

    /// <summary>Quantity recorded by this request (null on a read).</summary>
    public decimal? QuantityRecorded { get; init; }

    public string? Memo { get; init; }

    /// <summary>True when an idempotency key matched a prior report and nothing new was recorded.</summary>
    public bool Deduplicated { get; init; }

    /// <summary>Maxio usage record id (null on a read or a deduplicated report).</summary>
    public long? UsageId { get; init; }
}
