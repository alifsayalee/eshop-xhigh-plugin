using MaxioAdvancedBilling;
using MaxioAdvancedBilling.Core.Authentication.Basic;
using MaxioAdvancedBilling.Servers;

public static class Extensions
{
    public static void AddApplicationServices(this IHostApplicationBuilder builder)
    {
        var services = builder.Services;

        // eShop shared JWT authentication. Validates Identity tokens; non-anonymous endpoints
        // opt in with RequireAuthorization()/[Authorize]. (No Identity section => no-op.)
        builder.AddDefaultAuthentication();

        // Typed Maxio configuration. The sensitive ApiKey flows in via user-secrets / AppHost
        // parameter; the non-secret ids and handles live in appsettings.json.
        services.AddOptions<MaxioOptions>()
            .BindConfiguration("Maxio");

        services.AddOptions<SubscriptionsOptions>()
            .BindConfiguration("Subscriptions");

        // Register the Maxio Advanced Billing SDK client. Everything that talks to the provider
        // goes through IMaxioBillingService, which wraps this client.
        services.AddMaxioAdvancedBillingClient(options =>
        {
            var maxio = builder.Configuration.GetSection("Maxio").Get<MaxioOptions>() ?? new MaxioOptions();

            options.Environment = string.Equals(maxio.Environment, "EU", StringComparison.OrdinalIgnoreCase)
                ? ServerEnvironment.Eu
                : ServerEnvironment.Us;

            // Maxio HTTP Basic auth: username = API key, password = literal "x".
            options.BasicAuth = new BasicAuthCredentials { Username = maxio.ApiKey, Password = "x" };

            // The site/subdomain is a templated server parameter (https://{site}.chargify.com).
            if (options.Environment == ServerEnvironment.Eu)
            {
                options.Server.Production.Eu.Site = maxio.Subdomain;
            }
            else
            {
                options.Server.Production.Us.Site = maxio.Subdomain;
            }
        });

        // Singleton: the billing service caches the one-time metered-component validation and the
        // in-memory usage idempotency set. Its injected SDK client is long-lived (as recommended).
        services.AddSingleton<IMaxioBillingService, MaxioBillingService>();

        // Validate the metered component at startup (best-effort; re-validated before first usage).
        services.AddHostedService<MeteredComponentStartupValidator>();

        // RabbitMQ event bus — subscription lifecycle integration events are published here.
        builder.AddRabbitMqEventBus("eventbus");

        // Resolve the eShop user identity (JWT sub claim) for customer mapping.
        services.AddHttpContextAccessor();
        services.AddTransient<IIdentityService, IdentityService>();
    }
}
