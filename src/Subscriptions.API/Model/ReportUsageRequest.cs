namespace eShop.Subscriptions.API.Model;

/// <summary>
/// Request to record metered usage against a subscription's <c>api-call</c> component (UC2).
/// </summary>
public sealed record ReportUsageRequest
{
    /// <summary>Quantity of units consumed. May be negative for a correction (balance floors at 0).</summary>
    public decimal Quantity { get; init; }

    /// <summary>Optional memo recorded with the usage.</summary>
    public string? Memo { get; init; }

    /// <summary>
    /// Optional idempotency key. When supplied, a repeat report with the same key is not re-recorded
    /// (handles event-bus redelivery — AC-12). In-memory/per-instance for the stateless deployment.
    /// </summary>
    public string? IdempotencyKey { get; init; }
}
