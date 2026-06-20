namespace eShop.Subscriptions.API.Model;

/// <summary>
/// A subscription plan offered to customers, projected from a Maxio recurring product.
/// </summary>
public sealed record PlanDto
{
    public required string Handle { get; init; }
    public required long Id { get; init; }
    public required string Name { get; init; }
    public string? Description { get; init; }

    /// <summary>Recurring price in cents (e.g. 29900 = $299.00).</summary>
    public required long PriceInCents { get; init; }

    /// <summary>Billing interval count (e.g. 1).</summary>
    public required int Interval { get; init; }

    /// <summary>Billing interval unit (e.g. "month").</summary>
    public required string IntervalUnit { get; init; }

    /// <summary>True when the plan requires a payment method to subscribe.</summary>
    public required bool RequiresPaymentMethod { get; init; }
}
