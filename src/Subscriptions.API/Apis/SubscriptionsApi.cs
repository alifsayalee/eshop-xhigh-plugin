using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace eShop.Subscriptions.API.Apis;

public static class SubscriptionsApi
{
    public static IEndpointRouteBuilder MapSubscriptionsApi(this IEndpointRouteBuilder app)
    {
        var vApi = app.NewVersionedApi("Subscriptions");
        var api = vApi.MapGroup("api/subscriptions").HasApiVersion(1, 0);

        // Anonymous: browsing the plan catalog requires no login (UC1, step 1).
        api.MapGet("/plans", GetPlans)
            .AllowAnonymous()
            .WithName("ListPlans")
            .WithSummary("List subscription plans")
            .WithDescription("Get the catalog of available recurring plans with price and billing interval.")
            .WithTags("Plans");

        // Authenticated: enroll the current user in a plan (UC1 hero).
        api.MapPost("/", Subscribe)
            .RequireAuthorization()
            .WithName("Subscribe")
            .WithSummary("Subscribe to a plan")
            .WithDescription("Enroll the authenticated user in the chosen plan, creating the billing customer if needed.")
            .WithTags("Subscriptions");

        // Authenticated: the current user's own subscriptions (UC1 read-back / account page).
        api.MapGet("/mine", GetMySubscriptions)
            .RequireAuthorization()
            .WithName("GetMySubscriptions")
            .WithSummary("List my subscriptions")
            .WithDescription("List the authenticated user's subscriptions.")
            .WithTags("Subscriptions");

        // Authenticated: report metered usage (UC2). Owner of the subscription, or an admin.
        api.MapPost("/{id:long}/usage", ReportUsage)
            .RequireAuthorization()
            .WithName("ReportUsage")
            .WithSummary("Report metered usage")
            .WithDescription("Record api-call usage against a subscription; returns the period-to-date balance.")
            .WithTags("Usage");

        // Authenticated: read period-to-date usage total (UC2). Owner of the subscription, or an admin.
        api.MapGet("/{id:long}/usage", GetUsage)
            .RequireAuthorization()
            .WithName("GetUsage")
            .WithSummary("Get period-to-date usage")
            .WithDescription("Read the running period-to-date metered usage total for a subscription.")
            .WithTags("Usage");

        // Authenticated: preview a plan change before committing (UC3).
        api.MapPost("/{id:long}/plan-change/preview", PreviewPlanChange)
            .RequireAuthorization()
            .WithName("PreviewPlanChange")
            .WithSummary("Preview a plan change")
            .WithDescription("Preview the prorated cost (now) or new price (at renewal) of moving to another plan.")
            .WithTags("PlanChange");

        // Authenticated: commit a plan change (UC3).
        api.MapPost("/{id:long}/plan-change", CommitPlanChange)
            .RequireAuthorization()
            .WithName("CommitPlanChange")
            .WithSummary("Change plan")
            .WithDescription("Commit a plan change immediately with proration, or scheduled at next renewal.")
            .WithTags("PlanChange");

        // Authenticated: lifecycle transitions (UC4). Owner of the subscription, or an admin.
        api.MapPost("/{id:long}/lifecycle", Lifecycle)
            .RequireAuthorization()
            .WithName("SubscriptionLifecycle")
            .WithSummary("Lifecycle action")
            .WithDescription("Pause, resume, cancel (immediate or end-of-period), or reactivate a subscription.")
            .WithTags("Lifecycle");

        return app;
    }

    [ProducesResponseType<IReadOnlyList<PlanDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status502BadGateway, "application/problem+json")]
    public static async Task<Results<Ok<IReadOnlyList<PlanDto>>, ProblemHttpResult>> GetPlans(
        [AsParameters] SubscriptionsServices services,
        CancellationToken ct)
    {
        try
        {
            var plans = await services.Billing.GetPlansAsync(ct);
            return TypedResults.Ok(plans);
        }
        catch (MaxioBillingException ex)
        {
            services.Logger.LogError(ex, "Failed to list plans");
            return TypedResults.Problem(detail: ex.Detail ?? ex.Message, statusCode: ex.StatusCode, title: ex.Message);
        }
    }

    [ProducesResponseType<SubscriptionDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public static async Task<Results<Ok<SubscriptionDto>, BadRequest<ProblemDetails>, UnauthorizedHttpResult, ProblemHttpResult>> Subscribe(
        SubscribeRequest request,
        [AsParameters] SubscriptionsServices services,
        CancellationToken ct)
    {
        var userId = services.Identity.GetUserIdentity();
        if (string.IsNullOrEmpty(userId))
        {
            return TypedResults.Unauthorized();
        }

        // AC-14: validate input before any provider call.
        var options = services.Options.Value;
        var planHandle = request?.PlanHandle?.Trim();
        if (string.IsNullOrWhiteSpace(planHandle))
        {
            return TypedResults.BadRequest<ProblemDetails>(new() { Detail = "planHandle is required." });
        }

        if (!IsKnownPlan(planHandle, options))
        {
            return TypedResults.BadRequest<ProblemDetails>(new()
            {
                Detail = $"Unknown plan '{planHandle}'. Choose one of: {options.DefaultProductHandle}, {options.AlternateProductHandle}."
            });
        }

        var profile = BuildProfile(services.Identity, userId);

        try
        {
            var subscription = await services.Billing.SubscribeAsync(userId, profile, planHandle, request!.CouponCode, ct);

            // Best-effort publish (stateless integration — no outbox).
            await PublishActivatedAsync(services, userId, subscription);

            services.Logger.LogInformation(
                "User {UserId} subscribed to {Plan}: subscription {SubscriptionId} is {State}",
                userId, subscription.PlanHandle, subscription.Id, subscription.State);

            return TypedResults.Ok(subscription);
        }
        catch (MaxioBillingException ex)
        {
            // AC-15: a provider failure persists nothing in eShop; we just surface the error.
            services.Logger.LogError(ex, "Subscribe failed for user {UserId} plan {Plan}", userId, planHandle);
            return TypedResults.Problem(detail: ex.Detail ?? ex.Message, statusCode: ex.StatusCode, title: ex.Message);
        }
    }

    [ProducesResponseType<IReadOnlyList<SubscriptionDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status502BadGateway, "application/problem+json")]
    public static async Task<Results<Ok<IReadOnlyList<SubscriptionDto>>, UnauthorizedHttpResult, ProblemHttpResult>> GetMySubscriptions(
        [AsParameters] SubscriptionsServices services,
        CancellationToken ct)
    {
        var userId = services.Identity.GetUserIdentity();
        if (string.IsNullOrEmpty(userId))
        {
            return TypedResults.Unauthorized();
        }

        try
        {
            var subscriptions = await services.Billing.GetSubscriptionsForUserAsync(userId, ct);
            return TypedResults.Ok(subscriptions);
        }
        catch (MaxioBillingException ex)
        {
            services.Logger.LogError(ex, "Failed to list subscriptions for user {UserId}", userId);
            return TypedResults.Problem(detail: ex.Detail ?? ex.Message, statusCode: ex.StatusCode, title: ex.Message);
        }
    }

    [ProducesResponseType<UsageDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public static async Task<Results<Ok<UsageDto>, BadRequest<ProblemDetails>, NotFound, ForbidHttpResult, UnauthorizedHttpResult, ProblemHttpResult>> ReportUsage(
        long id,
        ReportUsageRequest request,
        [AsParameters] SubscriptionsServices services,
        CancellationToken ct)
    {
        var userId = services.Identity.GetUserIdentity();
        if (string.IsNullOrEmpty(userId))
        {
            return TypedResults.Unauthorized();
        }

        // AC-14: validate input before any provider call.
        if (request is null || request.Quantity == 0m)
        {
            return TypedResults.BadRequest<ProblemDetails>(new() { Detail = "quantity must be a non-zero number." });
        }

        var isAdmin = IsAdmin(services);

        try
        {
            var access = await AuthorizeAccessAsync(services, userId, isAdmin, id, ct);
            if (access == AccessResult.NotFound)
            {
                return TypedResults.NotFound();
            }
            if (access == AccessResult.Forbidden)
            {
                return TypedResults.Forbid();
            }

            var usage = await services.Billing.RecordUsageAsync(id, request.Quantity, request.Memo, request.IdempotencyKey, ct);
            services.Logger.LogInformation(
                "Recorded {Quantity} usage on subscription {SubscriptionId} by {User} (admin={Admin}); period-to-date {Units} units",
                request.Quantity, id, userId, isAdmin, usage.PeriodToDateUnits);
            return TypedResults.Ok(usage);
        }
        catch (MaxioBillingException ex)
        {
            services.Logger.LogError(ex, "Report usage failed for subscription {SubscriptionId}", id);
            return TypedResults.Problem(detail: ex.Detail ?? ex.Message, statusCode: ex.StatusCode, title: ex.Message);
        }
    }

    [ProducesResponseType<UsageDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public static async Task<Results<Ok<UsageDto>, NotFound, ForbidHttpResult, UnauthorizedHttpResult, ProblemHttpResult>> GetUsage(
        long id,
        [AsParameters] SubscriptionsServices services,
        CancellationToken ct)
    {
        var userId = services.Identity.GetUserIdentity();
        if (string.IsNullOrEmpty(userId))
        {
            return TypedResults.Unauthorized();
        }

        var isAdmin = IsAdmin(services);

        try
        {
            var access = await AuthorizeAccessAsync(services, userId, isAdmin, id, ct);
            if (access == AccessResult.NotFound)
            {
                return TypedResults.NotFound();
            }
            if (access == AccessResult.Forbidden)
            {
                return TypedResults.Forbid();
            }

            var usage = await services.Billing.GetUsageTotalAsync(id, ct);
            return TypedResults.Ok(usage);
        }
        catch (MaxioBillingException ex)
        {
            services.Logger.LogError(ex, "Get usage failed for subscription {SubscriptionId}", id);
            return TypedResults.Problem(detail: ex.Detail ?? ex.Message, statusCode: ex.StatusCode, title: ex.Message);
        }
    }

    [ProducesResponseType<PlanChangePreviewDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public static async Task<Results<Ok<PlanChangePreviewDto>, BadRequest<ProblemDetails>, NotFound, ForbidHttpResult, UnauthorizedHttpResult, ProblemHttpResult>> PreviewPlanChange(
        long id,
        PlanChangeRequest request,
        [AsParameters] SubscriptionsServices services,
        CancellationToken ct)
    {
        var userId = services.Identity.GetUserIdentity();
        if (string.IsNullOrEmpty(userId))
        {
            return TypedResults.Unauthorized();
        }

        var options = services.Options.Value;
        var target = request?.TargetPlanHandle?.Trim();
        if (string.IsNullOrWhiteSpace(target) || !IsKnownPlan(target, options))
        {
            return TypedResults.BadRequest<ProblemDetails>(new()
            {
                Detail = $"targetPlanHandle must be one of: {options.DefaultProductHandle}, {options.AlternateProductHandle}."
            });
        }

        try
        {
            var access = await AuthorizeAccessAsync(services, userId, IsAdmin(services), id, ct);
            if (access == AccessResult.NotFound) return TypedResults.NotFound();
            if (access == AccessResult.Forbidden) return TypedResults.Forbid();

            var preview = await services.Billing.PreviewPlanChangeAsync(id, target, request!.AtRenewal, ct);
            return TypedResults.Ok(preview);
        }
        catch (MaxioBillingException ex)
        {
            services.Logger.LogError(ex, "Preview plan change failed for subscription {SubscriptionId}", id);
            return TypedResults.Problem(detail: ex.Detail ?? ex.Message, statusCode: ex.StatusCode, title: ex.Message);
        }
    }

    [ProducesResponseType<PlanChangeResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public static async Task<Results<Ok<PlanChangeResultDto>, BadRequest<ProblemDetails>, NotFound, ForbidHttpResult, UnauthorizedHttpResult, ProblemHttpResult>> CommitPlanChange(
        long id,
        PlanChangeRequest request,
        [AsParameters] SubscriptionsServices services,
        CancellationToken ct)
    {
        var userId = services.Identity.GetUserIdentity();
        if (string.IsNullOrEmpty(userId))
        {
            return TypedResults.Unauthorized();
        }

        var options = services.Options.Value;
        var target = request?.TargetPlanHandle?.Trim();
        if (string.IsNullOrWhiteSpace(target) || !IsKnownPlan(target, options))
        {
            return TypedResults.BadRequest<ProblemDetails>(new()
            {
                Detail = $"targetPlanHandle must be one of: {options.DefaultProductHandle}, {options.AlternateProductHandle}."
            });
        }

        try
        {
            var access = await AuthorizeAccessAsync(services, userId, IsAdmin(services), id, ct);
            if (access == AccessResult.NotFound) return TypedResults.NotFound();
            if (access == AccessResult.Forbidden) return TypedResults.Forbid();

            var result = await services.Billing.CommitPlanChangeAsync(id, target, request!.AtRenewal, request.ExpectedProrationInCents, ct);

            await PublishPlanChangedAsync(services, userId, result);

            services.Logger.LogInformation(
                "Plan change committed on subscription {SubscriptionId}: {Old} -> {New} (atRenewal={AtRenewal}, proration {Proration}c)",
                id, result.PreviousPlanHandle, result.NewPlanHandle, result.AtRenewal, result.ProrationInCents);
            return TypedResults.Ok(result);
        }
        catch (MaxioBillingException ex)
        {
            services.Logger.LogError(ex, "Commit plan change failed for subscription {SubscriptionId}", id);
            return TypedResults.Problem(detail: ex.Detail ?? ex.Message, statusCode: ex.StatusCode, title: ex.Message);
        }
    }

    private static readonly string[] ValidLifecycleActions = ["pause", "resume", "cancel", "reactivate"];

    [ProducesResponseType<LifecycleResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public static async Task<Results<Ok<LifecycleResultDto>, BadRequest<ProblemDetails>, NotFound, ForbidHttpResult, UnauthorizedHttpResult, ProblemHttpResult>> Lifecycle(
        long id,
        LifecycleRequest request,
        [AsParameters] SubscriptionsServices services,
        CancellationToken ct)
    {
        var userId = services.Identity.GetUserIdentity();
        if (string.IsNullOrEmpty(userId))
        {
            return TypedResults.Unauthorized();
        }

        var action = request?.Action?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(action) || !ValidLifecycleActions.Contains(action))
        {
            return TypedResults.BadRequest<ProblemDetails>(new()
            {
                Detail = $"action must be one of: {string.Join(", ", ValidLifecycleActions)}."
            });
        }

        try
        {
            var access = await AuthorizeAccessAsync(services, userId, IsAdmin(services), id, ct);
            if (access == AccessResult.NotFound) return TypedResults.NotFound();
            if (access == AccessResult.Forbidden) return TypedResults.Forbid();

            var result = await services.Billing.ApplyLifecycleAsync(id, action, request!.EndOfPeriod, request.Reason, ct);

            await PublishStateChangedAsync(services, userId, result);

            services.Logger.LogInformation(
                "Lifecycle '{Action}' on subscription {SubscriptionId}: {Old} -> {New} (scheduledAtPeriodEnd={Scheduled})",
                result.Action, id, result.PreviousState, result.NewState, result.ScheduledAtPeriodEnd);
            return TypedResults.Ok(result);
        }
        catch (MaxioBillingException ex)
        {
            services.Logger.LogError(ex, "Lifecycle '{Action}' failed for subscription {SubscriptionId}", action, id);
            return TypedResults.Problem(detail: ex.Detail ?? ex.Message, statusCode: ex.StatusCode, title: ex.Message);
        }
    }

    // ---------------------------------------------------------------- helpers ------------------

    private enum AccessResult { Allowed, Forbidden, NotFound }

    /// <summary>An admin may act on any subscription; a customer only on subscriptions they own.</summary>
    private static async Task<AccessResult> AuthorizeAccessAsync(
        SubscriptionsServices services, string userId, bool isAdmin, long subscriptionId, CancellationToken ct)
    {
        var ownerReference = await services.Billing.GetSubscriptionOwnerReferenceAsync(subscriptionId, ct);
        if (ownerReference is null)
        {
            return AccessResult.NotFound;
        }
        if (isAdmin || string.Equals(ownerReference, userId, StringComparison.Ordinal))
        {
            return AccessResult.Allowed;
        }
        return AccessResult.Forbidden;
    }

    // Placeholder admin gate (plan §9): admin == username in the configured allowlist.
    private static bool IsAdmin(SubscriptionsServices services)
    {
        var username = services.Identity.GetUserName();
        return username is not null
            && services.SubscriptionsOptions.Value.AdminUsernames.Contains(username, StringComparer.OrdinalIgnoreCase);
    }


    private static bool IsKnownPlan(string planHandle, MaxioOptions options) =>
        planHandle.Equals(options.DefaultProductHandle, StringComparison.OrdinalIgnoreCase)
        || planHandle.Equals(options.AlternateProductHandle, StringComparison.OrdinalIgnoreCase);

    private static CustomerProfile BuildProfile(IIdentityService identity, string userId)
    {
        var firstName = Coalesce(identity.GetGivenName(), identity.GetUserName(), "eShop");
        var lastName = Coalesce(identity.GetFamilyName(), "Customer");
        var email = identity.GetUserEmail();
        if (string.IsNullOrWhiteSpace(email))
        {
            // Deterministic fallback so customer creation always succeeds; the stable reference is the sub.
            email = $"{userId}@users.eshop-subscribe.local";
        }

        return new CustomerProfile(email, firstName, lastName);
    }

    private static string Coalesce(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? string.Empty;

    private static async Task PublishActivatedAsync(SubscriptionsServices services, string userId, SubscriptionDto subscription)
    {
        try
        {
            await services.EventBus.PublishAsync(new SubscriptionActivatedIntegrationEvent(
                subscription.Id,
                userId,
                subscription.PlanHandle,
                subscription.PlanName,
                subscription.State,
                subscription.PriceInCents,
                subscription.NextBillingDate));
        }
        catch (Exception ex)
        {
            // Source of truth is Maxio; a publish failure must not fail the subscribe (best-effort, no outbox).
            services.Logger.LogError(ex, "Failed to publish SubscriptionActivated for subscription {SubscriptionId} (best-effort)", subscription.Id);
        }
    }

    private static async Task PublishPlanChangedAsync(SubscriptionsServices services, string userId, PlanChangeResultDto result)
    {
        try
        {
            await services.EventBus.PublishAsync(new SubscriptionPlanChangedIntegrationEvent(
                result.SubscriptionId, userId, result.PreviousPlanHandle, result.NewPlanHandle,
                result.ProrationInCents, result.AtRenewal, result.EffectiveDate));
        }
        catch (Exception ex)
        {
            services.Logger.LogError(ex, "Failed to publish SubscriptionPlanChanged for subscription {SubscriptionId} (best-effort)", result.SubscriptionId);
        }
    }

    private static async Task PublishStateChangedAsync(SubscriptionsServices services, string userId, LifecycleResultDto result)
    {
        try
        {
            await services.EventBus.PublishAsync(new SubscriptionStateChangedIntegrationEvent(
                result.SubscriptionId, userId, result.Action, result.PreviousState, result.NewState,
                result.ScheduledAtPeriodEnd, result.EffectiveDate));
        }
        catch (Exception ex)
        {
            services.Logger.LogError(ex, "Failed to publish SubscriptionStateChanged for subscription {SubscriptionId} (best-effort)", result.SubscriptionId);
        }
    }
}
