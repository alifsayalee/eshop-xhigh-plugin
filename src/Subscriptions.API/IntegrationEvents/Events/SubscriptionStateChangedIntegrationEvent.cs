namespace eShop.Subscriptions.API.IntegrationEvents.Events;

// Published on a lifecycle transition (UC4): pause / resume / cancel / reactivate.
public record SubscriptionStateChangedIntegrationEvent(
    long SubscriptionId,
    string UserId,
    string Action,
    string PreviousState,
    string NewState,
    bool ScheduledAtPeriodEnd,
    DateTimeOffset? EffectiveDate) : IntegrationEvent;
