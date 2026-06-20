namespace eShop.Subscriptions.API;

/// <summary>
/// Typed configuration for the Maxio Advanced Billing integration.
/// Bound from the "Maxio" configuration section. Only <see cref="ApiKey"/> is sensitive and
/// must be supplied through user-secrets (locally) or an AppHost parameter (at runtime) —
/// never committed. The handles/ids are non-secret sandbox metadata and live in appsettings.json.
/// </summary>
public sealed class MaxioOptions
{
    // --- Credentials ---
    public string ApiKey { get; set; } = string.Empty;
    public string Subdomain { get; set; } = string.Empty;
    public string Environment { get; set; } = "US";

    // --- Demo entities (Product Family / Products / Metered Component) ---
    public string ProductFamilyHandle { get; set; } = string.Empty;
    public long ProductFamilyId { get; set; }

    public string DefaultProductHandle { get; set; } = string.Empty;
    public long DefaultProductId { get; set; }

    public string AlternateProductHandle { get; set; } = string.Empty;
    public long AlternateProductId { get; set; }

    public string MeteredComponentHandle { get; set; } = string.Empty;
    public long MeteredComponentId { get; set; }
}
