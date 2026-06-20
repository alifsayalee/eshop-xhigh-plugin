namespace eShop.Subscriptions.API.Model;

/// <summary>The previewed cost of a plan change before the customer confirms (UC3, step 2).</summary>
public sealed record PlanChangePreviewDto
{
    public required long SubscriptionId { get; init; }
    public required string CurrentPlanHandle { get; init; }
    public required string TargetPlanHandle { get; init; }
    public required bool AtRenewal { get; init; }

    // --- "apply now" proration (cents) ---
    public long ProratedAdjustmentInCents { get; init; }
    public long ChargeInCents { get; init; }
    public long CreditAppliedInCents { get; init; }

    /// <summary>The headline amount the customer pays now for an immediate change.</summary>
    public long PaymentDueInCents { get; init; }

    // --- "at renewal" ---
    /// <summary>New plan's recurring price effective from the next period (for at-renewal changes).</summary>
    public long? NewPlanPriceInCents { get; init; }

    /// <summary>When the change takes effect (now, or the next renewal date).</summary>
    public DateTimeOffset? EffectiveDate { get; init; }
}
