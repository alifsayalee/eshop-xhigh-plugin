using Microsoft.AspNetCore.Mvc;

namespace eShop.Subscriptions.API.Model;

/// <summary>
/// Aggregator of the per-request dependencies for the Subscriptions endpoints, injected via
/// <c>[AsParameters]</c> — mirrors <c>Catalog.API</c>'s <c>CatalogServices</c>. Holds the billing
/// provider integration point, configuration, logger, event bus, and identity resolver.
/// </summary>
public class SubscriptionsServices(
    IMaxioBillingService billing,
    IOptions<MaxioOptions> options,
    IOptions<SubscriptionsOptions> subscriptionsOptions,
    ILogger<SubscriptionsServices> logger,
    [FromServices] IEventBus eventBus,
    [FromServices] IIdentityService identity)
{
    public IMaxioBillingService Billing { get; } = billing;
    public IOptions<MaxioOptions> Options { get; } = options;
    public IOptions<SubscriptionsOptions> SubscriptionsOptions { get; } = subscriptionsOptions;
    public ILogger<SubscriptionsServices> Logger { get; } = logger;
    public IEventBus EventBus { get; } = eventBus;
    public IIdentityService Identity { get; } = identity;
}
