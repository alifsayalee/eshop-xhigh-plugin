namespace eShop.Subscriptions.API.Model;

/// <summary>Outcome of a committed plan change (UC3, step 6).</summary>
public sealed record PlanChangeResultDto
{
    public required long SubscriptionId { get; init; }
    public required string PreviousPlanHandle { get; init; }
    public required string NewPlanHandle { get; init; }
    public required string State { get; init; }
    public required bool AtRenewal { get; init; }

    /// <summary>Prorated amount applied now (0 for an at-renewal change).</summary>
    public long ProrationInCents { get; init; }

    public DateTimeOffset? EffectiveDate { get; init; }
}
