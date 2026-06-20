namespace eShop.Subscriptions.API;

/// <summary>
/// Non-Maxio service configuration. Bound from the "Subscriptions" section.
/// </summary>
public sealed class SubscriptionsOptions
{
    /// <summary>
    /// Usernames treated as administrators (placeholder admin gate per plan §9 — full role wiring
    /// is out of scope). An admin may report usage / act on any subscription; non-admins are limited
    /// to their own subscriptions.
    /// </summary>
    public string[] AdminUsernames { get; set; } = [];
}
