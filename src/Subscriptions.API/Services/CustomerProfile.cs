namespace eShop.Subscriptions.API.Services;

/// <summary>
/// The eShop user's profile used to create the billing-provider customer record on first
/// subscribe. The stable, idempotent reference is the JWT <c>sub</c> claim, passed separately.
/// </summary>
public sealed record CustomerProfile(string Email, string FirstName, string LastName);
