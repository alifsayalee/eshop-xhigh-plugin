using System.ComponentModel.DataAnnotations;

namespace eShop.Subscriptions.API.Model;

/// <summary>Request to apply a lifecycle transition (UC4).</summary>
public sealed record LifecycleRequest
{
    /// <summary>One of: pause, resume, cancel, reactivate.</summary>
    [Required]
    public string Action { get; init; } = string.Empty;

    /// <summary>For cancel: true = defer to end of current billing period; false = cancel immediately.</summary>
    public bool EndOfPeriod { get; init; }

    /// <summary>Optional reason, recorded with the event.</summary>
    public string? Reason { get; init; }
}
