namespace eShop.Subscriptions.API.Services;

/// <summary>
/// The single integration point with the billing provider (Maxio Advanced Billing).
/// Nothing else in the service talks to the provider directly; this abstraction normalizes
/// results into eShop DTOs and throws <see cref="MaxioBillingException"/> on provider errors.
/// </summary>
public interface IMaxioBillingService
{
    /// <summary>
    /// Retrieve the catalog of available recurring plans (the products in the configured
    /// product family) with price and billing interval.
    /// </summary>
    Task<IReadOnlyList<PlanDto>> GetPlansAsync(CancellationToken ct);

    /// <summary>
    /// Enroll the user in <paramref name="planHandle"/> (UC1). Ensures a provider-side customer
    /// exists for <paramref name="userReference"/> (idempotent — created only if missing), then
    /// creates the subscription and returns its resulting state.
    /// </summary>
    Task<SubscriptionDto> SubscribeAsync(
        string userReference, CustomerProfile profile, string planHandle, string? couponCode, CancellationToken ct);

    /// <summary>
    /// List the subscriptions owned by the user identified by <paramref name="userReference"/>.
    /// Returns an empty list when the user has no provider-side customer yet.
    /// </summary>
    Task<IReadOnlyList<SubscriptionDto>> GetSubscriptionsForUserAsync(string userReference, CancellationToken ct);

    /// <summary>
    /// Verify the configured metered component handle resolves to a component of <b>metered</b> kind
    /// on the configured family (UC2 precondition). Cached after the first success; throws
    /// <see cref="MaxioBillingException"/> (configuration error) when misconfigured — callers must
    /// run this before recording usage so that no usage is sent when the component is wrong.
    /// </summary>
    Task EnsureMeteredComponentAsync(CancellationToken ct);

    /// <summary>
    /// The owning customer's reference (eShop <c>sub</c>) for a subscription, or <c>null</c> if the
    /// subscription does not exist. Used to authorize that the caller owns the subscription.
    /// </summary>
    Task<string?> GetSubscriptionOwnerReferenceAsync(long subscriptionId, CancellationToken ct);

    /// <summary>
    /// Record metered usage against the subscription's <c>api-call</c> component and return the
    /// running period-to-date balance. Idempotent when <paramref name="idempotencyKey"/> is supplied.
    /// </summary>
    Task<UsageDto> RecordUsageAsync(
        long subscriptionId, decimal quantity, string? memo, string? idempotencyKey, CancellationToken ct);

    /// <summary>Read the period-to-date metered usage total for the subscription.</summary>
    Task<UsageDto> GetUsageTotalAsync(long subscriptionId, CancellationToken ct);

    /// <summary>Preview the cost of moving a subscription to <paramref name="targetPlanHandle"/> (UC3).</summary>
    Task<PlanChangePreviewDto> PreviewPlanChangeAsync(
        long subscriptionId, string targetPlanHandle, bool atRenewal, CancellationToken ct);

    /// <summary>
    /// Commit a plan change (UC3): immediately with proration, or scheduled at next renewal.
    /// Rejected as a stale preview when <c>expectedProrationInCents</c> no longer matches.
    /// </summary>
    Task<PlanChangeResultDto> CommitPlanChangeAsync(
        long subscriptionId, string targetPlanHandle, bool atRenewal, long? expectedProrationInCents, CancellationToken ct);

    /// <summary>Apply a lifecycle transition (UC4): pause / resume / cancel / reactivate.</summary>
    Task<LifecycleResultDto> ApplyLifecycleAsync(
        long subscriptionId, string action, bool endOfPeriod, string? reason, CancellationToken ct);
}
