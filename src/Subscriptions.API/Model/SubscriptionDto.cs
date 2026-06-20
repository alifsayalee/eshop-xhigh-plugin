namespace eShop.Subscriptions.API.Model;

/// <summary>
/// A customer's subscription as projected from Maxio for read-back and confirmation.
/// </summary>
public sealed record SubscriptionDto
{
    public required long Id { get; init; }
    public required string PlanHandle { get; init; }
    public required string PlanName { get; init; }

    /// <summary>Lifecycle state (e.g. "active", "paused", "canceled").</summary>
    public required string State { get; init; }

    /// <summary>Recurring price in cents.</summary>
    public required long PriceInCents { get; init; }

    public required int Interval { get; init; }
    public required string IntervalUnit { get; init; }

    /// <summary>Monthly-normalized recurring revenue in cents (MRR).</summary>
    public long MrrInCents { get; init; }

    /// <summary>Next assessment / renewal date.</summary>
    public DateTimeOffset? NextBillingDate { get; init; }

    /// <summary>The eShop user reference (JWT sub) that owns this subscription.</summary>
    public required string CustomerReference { get; init; }
}
