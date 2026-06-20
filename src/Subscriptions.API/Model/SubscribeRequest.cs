using System.ComponentModel.DataAnnotations;

namespace eShop.Subscriptions.API.Model;

/// <summary>
/// Request to enroll the authenticated user in a plan (UC1). The customer is resolved from the
/// JWT — only the chosen plan (and an optional coupon) come from the body.
/// </summary>
public sealed record SubscribeRequest
{
    /// <summary>Handle of the plan to subscribe to (e.g. "eshop-pro" or "basic-plan").</summary>
    [Required]
    public string PlanHandle { get; init; } = string.Empty;

    /// <summary>Optional coupon code to apply at signup.</summary>
    public string? CouponCode { get; init; }
}
