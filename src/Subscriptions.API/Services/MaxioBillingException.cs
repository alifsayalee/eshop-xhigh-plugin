namespace eShop.Subscriptions.API.Services;

/// <summary>
/// Normalized error raised by the single billing-provider integration point
/// (<see cref="MaxioBillingService"/>). Endpoints translate it into a Problem response so a
/// provider failure never leaks SDK exception types and never persists phantom state in eShop.
/// </summary>
public sealed class MaxioBillingException(string message, int statusCode, string? detail = null)
    : Exception(message)
{
    /// <summary>Suggested HTTP status code to surface to the caller.</summary>
    public int StatusCode { get; } = statusCode;

    /// <summary>Optional provider-side detail (already truncated/sanitized).</summary>
    public string? Detail { get; } = detail;
}
