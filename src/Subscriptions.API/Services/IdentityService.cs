namespace eShop.Subscriptions.API.Services;

/// <summary>
/// Resolves the current eShop user from the request's JWT, mirroring
/// <c>src/Ordering.API/Infrastructure/Services/IdentityService.cs</c>. The <c>sub</c> claim is the
/// stable, idempotent reference used to identify the same user against the billing provider.
/// </summary>
public interface IIdentityService
{
    /// <summary>The eShop user id (JWT <c>sub</c> claim).</summary>
    string? GetUserIdentity();

    /// <summary>The user's login/display name (<c>preferred_username</c>/<c>unique_name</c>).</summary>
    string? GetUserName();

    /// <summary>The user's given name (<c>name</c> claim).</summary>
    string? GetGivenName();

    /// <summary>The user's family name (<c>last_name</c> claim).</summary>
    string? GetFamilyName();

    /// <summary>The user's email address (<c>email</c> claim), if present.</summary>
    string? GetUserEmail();
}

public sealed class IdentityService(IHttpContextAccessor context) : IIdentityService
{
    private System.Security.Claims.ClaimsPrincipal? User => context.HttpContext?.User;

    public string? GetUserIdentity()
        => User?.FindFirst("sub")?.Value;

    public string? GetUserName()
        => User?.FindFirst("preferred_username")?.Value
           ?? User?.FindFirst("unique_name")?.Value
           ?? User?.Identity?.Name;

    public string? GetGivenName()
        => User?.FindFirst("name")?.Value;

    public string? GetFamilyName()
        => User?.FindFirst("last_name")?.Value;

    public string? GetUserEmail()
        => User?.FindFirst("email")?.Value;
}
