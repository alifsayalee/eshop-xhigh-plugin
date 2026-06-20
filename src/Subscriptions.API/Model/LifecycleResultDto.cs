namespace eShop.Subscriptions.API.Model;

/// <summary>Outcome of a lifecycle transition (UC4, step 4).</summary>
public sealed record LifecycleResultDto
{
    public required long SubscriptionId { get; init; }
    public required string Action { get; init; }
    public required string PreviousState { get; init; }
    public required string NewState { get; init; }

    /// <summary>True for an end-of-period cancel (termination deferred to the period boundary).</summary>
    public bool ScheduledAtPeriodEnd { get; init; }

    public DateTimeOffset? EffectiveDate { get; init; }
}
