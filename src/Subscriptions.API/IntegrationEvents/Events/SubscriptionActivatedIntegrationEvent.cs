namespace eShop.Subscriptions.API.IntegrationEvents.Events;

// An Integration Event is "something that has happened in the past" (past tense) that other
// microservices may react to. Published onto the RabbitMQ event bus when a subscription activates.
public record SubscriptionActivatedIntegrationEvent(
    long SubscriptionId,
    string UserId,
    string PlanHandle,
    string PlanName,
    string State,
    long PriceInCents,
    DateTimeOffset? NextBillingDate) : IntegrationEvent;
