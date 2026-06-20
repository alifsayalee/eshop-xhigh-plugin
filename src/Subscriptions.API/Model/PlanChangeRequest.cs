using System.ComponentModel.DataAnnotations;

namespace eShop.Subscriptions.API.Model;

/// <summary>Request to preview or commit a plan change (UC3).</summary>
public sealed record PlanChangeRequest
{
    /// <summary>Handle of the plan to move to (e.g. "eshop-pro" or "basic-plan").</summary>
    [Required]
    public string TargetPlanHandle { get; init; } = string.Empty;

    /// <summary>False = apply now with proration; true = schedule at next renewal without proration.</summary>
    public bool AtRenewal { get; init; }

    /// <summary>
    /// Commit-only: the prorated amount-due the client previewed. If the recomputed amount differs
    /// (billing boundary crossed), the commit is rejected as a stale preview (AC-07b).
    /// </summary>
    public long? ExpectedProrationInCents { get; init; }
}
