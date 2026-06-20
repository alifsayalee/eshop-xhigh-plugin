namespace eShop.Subscriptions.API.Services;

/// <summary>
/// At service startup, validates that the configured metered component resolves to a metered-kind
/// component on the family (UC2 precondition). Best-effort: a transient provider outage at boot is
/// logged but does not fail startup — the first usage call re-validates before sending any usage.
/// </summary>
public sealed class MeteredComponentStartupValidator(
    IMaxioBillingService billing,
    ILogger<MeteredComponentStartupValidator> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await billing.EnsureMeteredComponentAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex,
                "Metered-component validation failed at startup; usage recording will re-validate on first call");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
