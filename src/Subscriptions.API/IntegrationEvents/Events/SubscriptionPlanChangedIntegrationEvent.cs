namespace eShop.Subscriptions.API.IntegrationEvents.Events;

// Published when a subscription moves between plans (UC3), immediately or scheduled at renewal.
public record SubscriptionPlanChangedIntegrationEvent(
    long SubscriptionId,
    string UserId,
    string PreviousPlanHandle,
    string NewPlanHandle,
    long ProrationInCents,
    bool AtRenewal,
    DateTimeOffset? EffectiveDate) : IntegrationEvent;
