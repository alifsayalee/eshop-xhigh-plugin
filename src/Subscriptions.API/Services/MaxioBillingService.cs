using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using MaxioAdvancedBilling;
using MaxioAdvancedBilling.Core.ErrorResponse;
using MaxioAdvancedBilling.Core.Exceptions;
using MaxioAdvancedBilling.Errors;
using MaxioAdvancedBilling.Models;
using MaxioAdvancedBilling.Models.Enums;

namespace eShop.Subscriptions.API.Services;

/// <summary>
/// Maxio Advanced Billing implementation of <see cref="IMaxioBillingService"/>, built on the
/// APIMatic-generated <see cref="MaxioAdvancedBillingClient"/>. This is the only type that calls
/// the provider SDK; it maps SDK models to eShop DTOs and SDK exceptions to
/// <see cref="MaxioBillingException"/>.
/// </summary>
public sealed class MaxioBillingService(
    MaxioAdvancedBillingClient client,
    IOptions<MaxioOptions> options,
    ILogger<MaxioBillingService> logger) : IMaxioBillingService
{
    private readonly MaxioAdvancedBillingClient _client = client;
    private readonly MaxioOptions _options = options.Value;
    private readonly ILogger<MaxioBillingService> _logger = logger;

    // Cached metered-component validation (registered as a singleton so this survives across requests).
    private readonly SemaphoreSlim _validateLock = new(1, 1);
    private volatile bool _meteredValidated;
    private long _unitPriceInCents = 1; // $0.01 default; refined from the component on validation

    // Best-effort in-memory usage idempotency (stateless deployment — per instance). A durable
    // store would be the optional persistence path; here a repeat key within this process is deduped.
    private readonly ConcurrentDictionary<string, UsageDto> _usageIdempotency = new();

    // ---------------------------------------------------------------- Plans (UC1, step 1) ----

    public async Task<IReadOnlyList<PlanDto>> GetPlansAsync(CancellationToken ct)
    {
        var products = await GuardAsync<IReadOnlyList<ProductResponse>, ListProductsForProductFamilyError>(
            "list plans",
            c => _client.ProductFamilies.ListProductsForProductFamily(
                productFamilyId: _options.ProductFamilyId.ToString(CultureInfo.InvariantCulture),
                dateField: null, filter: null, startDate: null, endDate: null,
                startDatetime: null, endDatetime: null, includeArchived: false,
                include: null, page: 1d, perPage: 200d, ct: c),
            ct);

        return products
            .Select(p => p.Product)
            .Where(p => p.ArchivedAt is null)
            .Select(MapPlan)
            .OrderBy(p => p.PriceInCents)
            .ToList();
    }

    // ---------------------------------------------------------------- Subscribe (UC1) --------

    public async Task<SubscriptionDto> SubscribeAsync(
        string userReference, CustomerProfile profile, string planHandle, string? couponCode, CancellationToken ct)
    {
        // 1. Ensure a provider-side customer exists for this eShop user (idempotent on the reference).
        var customerId = await EnsureCustomerAsync(userReference, profile, ct);

        // 2. Enroll the customer in the chosen plan.
        var request = new CreateSubscriptionRequest
        {
            Subscription = new CreateSubscription
            {
                ProductHandle = planHandle,
                CustomerId = customerId,
                CouponCode = string.IsNullOrWhiteSpace(couponCode) ? null : couponCode,
                // Demo path subscribes without card capture: remittance issues an invoice instead
                // of attempting automatic collection (which would 422 with no payment method on file).
                PaymentCollectionMethod = CollectionMethod.Remittance,
            }
        };

        var response = await GuardAsync<SubscriptionResponse, CreateSubscriptionError>(
            "create the subscription",
            c => _client.Subscriptions.CreateSubscription(request, c),
            ct);

        var subscription = response.Subscription
            ?? throw new MaxioBillingException(
                "The billing provider did not return the created subscription.",
                StatusCodes.Status502BadGateway);

        return MapSubscription(subscription, userReference);
    }

    // ---------------------------------------------------------------- My subscriptions (UC1) --

    public async Task<IReadOnlyList<SubscriptionDto>> GetSubscriptionsForUserAsync(string userReference, CancellationToken ct)
    {
        var customer = await TryReadCustomerByReferenceAsync(userReference, ct);
        if (customer?.Id is not double customerId)
        {
            // No customer yet => no subscriptions.
            return [];
        }

        var subscriptions = await GuardRawAsync(
            "list your subscriptions",
            c => _client.Customers.ListCustomerSubscriptions(customerId, c),
            ct);

        return subscriptions
            .Where(s => s.Subscription is not null)
            .Select(s => MapSubscription(s.Subscription!, userReference))
            .OrderByDescending(s => s.Id)
            .ToList();
    }

    // ---------------------------------------------------------------- Usage (UC2) -------------

    public async Task EnsureMeteredComponentAsync(CancellationToken ct)
    {
        if (_meteredValidated)
        {
            return;
        }

        await _validateLock.WaitAsync(ct);
        try
        {
            if (_meteredValidated)
            {
                return;
            }

            var response = await GuardRawAsync(
                "verify the metered component",
                c => _client.Components.FindComponent(_options.MeteredComponentHandle, c),
                ct);

            var component = response.Component;

            if (component.Kind != ComponentKind.MeteredComponent)
            {
                throw new MaxioBillingException(
                    $"Configured component '{_options.MeteredComponentHandle}' is of kind " +
                    $"'{component.Kind?.Value ?? "unknown"}', not metered; usage recording is disabled.",
                    StatusCodes.Status500InternalServerError);
            }

            if (component.ProductFamilyId is double familyId && (long)familyId != _options.ProductFamilyId)
            {
                throw new MaxioBillingException(
                    $"Configured component '{_options.MeteredComponentHandle}' is on family {(long)familyId}, " +
                    $"not the expected {_options.ProductFamilyId}; usage recording is disabled.",
                    StatusCodes.Status500InternalServerError);
            }

            _unitPriceInCents = ResolveUnitPriceInCents(component);
            _meteredValidated = true;
            _logger.LogInformation(
                "Verified metered component '{Handle}' (id {Id}) on family {Family} at {UnitPrice}c/unit",
                component.Handle, component.Id, component.ProductFamilyId, _unitPriceInCents);
        }
        finally
        {
            _validateLock.Release();
        }
    }

    public async Task<string?> GetSubscriptionOwnerReferenceAsync(long subscriptionId, CancellationToken ct)
    {
        try
        {
            var response = await _client.Subscriptions.ReadSubscription((double)subscriptionId, include: null, ct);
            return response.Subscription?.Customer?.Reference;
        }
        catch (SdkException<RawError> ex) when (ex.Error.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
        catch (SdkException<RawError> ex)
        {
            throw ToBillingException("read the subscription", ex.Error);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            _logger.LogError(ex, "ReadSubscription transport failure");
            throw Unreachable("read the subscription");
        }
    }

    public async Task<UsageDto> RecordUsageAsync(
        long subscriptionId, decimal quantity, string? memo, string? idempotencyKey, CancellationToken ct)
    {
        // Refuse to send usage unless the configured component is verified metered (no provider call otherwise).
        await EnsureMeteredComponentAsync(ct);

        // Idempotency: a repeat report with the same key is not re-recorded (AC-12).
        var dedupeKey = idempotencyKey is { Length: > 0 } ? $"{subscriptionId}:{idempotencyKey}" : null;
        if (dedupeKey is not null && _usageIdempotency.TryGetValue(dedupeKey, out var cached))
        {
            _logger.LogInformation("Duplicate usage report ignored for key {Key} on subscription {SubscriptionId}", idempotencyKey, subscriptionId);
            return cached with { Deduplicated = true, UsageId = null };
        }

        var usage = await GuardAsync<UsageResponse, CreateUsageError>(
            "record usage",
            c => _client.SubscriptionComponents.CreateUsage(
                subscriptionIdOrReference: (double)subscriptionId,
                componentId: (double)_options.MeteredComponentId,
                body: new CreateUsageRequest { Usage = new CreateUsage { Quantity = quantity, Memo = memo } },
                ct: c),
            ct);

        var balance = await ReadUnitBalanceAsync(subscriptionId, ct);

        var dto = BuildUsageDto(subscriptionId, balance) with
        {
            QuantityRecorded = quantity,
            Memo = memo,
            UsageId = usage.Usage.Id,
        };

        if (dedupeKey is not null)
        {
            _usageIdempotency[dedupeKey] = dto;
        }

        return dto;
    }

    public async Task<UsageDto> GetUsageTotalAsync(long subscriptionId, CancellationToken ct)
    {
        await EnsureMeteredComponentAsync(ct);
        var balance = await ReadUnitBalanceAsync(subscriptionId, ct);
        return BuildUsageDto(subscriptionId, balance);
    }

    private async Task<double> ReadUnitBalanceAsync(long subscriptionId, CancellationToken ct)
    {
        var response = await GuardAsync<SubscriptionComponentResponse, ReadSubscriptionComponentError>(
            "read the usage balance",
            c => _client.SubscriptionComponents.ReadSubscriptionComponent(
                (double)subscriptionId, (double)_options.MeteredComponentId, c),
            ct);
        return response.Component?.UnitBalance ?? 0d;
    }

    private UsageDto BuildUsageDto(long subscriptionId, double units) => new()
    {
        SubscriptionId = subscriptionId,
        ComponentHandle = _options.MeteredComponentHandle,
        PeriodToDateUnits = units,
        UnitPriceInCents = _unitPriceInCents,
        EstimatedPeriodChargeInCents = (long)Math.Round(units * _unitPriceInCents, MidpointRounding.AwayFromZero),
    };

    private static long ResolveUnitPriceInCents(Component component)
    {
        if (component.PricePerUnitInCents is long cents)
        {
            return cents;
        }

        if (decimal.TryParse(component.UnitPrice, NumberStyles.Any, CultureInfo.InvariantCulture, out var unitPrice))
        {
            return (long)Math.Round(unitPrice * 100m, MidpointRounding.AwayFromZero);
        }

        return 1; // $0.01 default
    }

    // ---------------------------------------------------------------- Plan change (UC3) -------

    public async Task<PlanChangePreviewDto> PreviewPlanChangeAsync(
        long subscriptionId, string targetPlanHandle, bool atRenewal, CancellationToken ct)
    {
        var subscription = await ReadAsync(subscriptionId, ct);
        var currentPlan = subscription.Product?.Handle ?? string.Empty;

        if (atRenewal)
        {
            // No proration; the new plan price takes effect at the next renewal.
            var plans = await GetPlansAsync(ct);
            var target = plans.FirstOrDefault(p => string.Equals(p.Handle, targetPlanHandle, StringComparison.OrdinalIgnoreCase));
            return new PlanChangePreviewDto
            {
                SubscriptionId = subscriptionId,
                CurrentPlanHandle = currentPlan,
                TargetPlanHandle = targetPlanHandle,
                AtRenewal = true,
                NewPlanPriceInCents = target?.PriceInCents,
                EffectiveDate = subscription.CurrentPeriodEndsAt,
            };
        }

        var preview = await PreviewMigrationAsync(subscriptionId, targetPlanHandle, ct);
        return new PlanChangePreviewDto
        {
            SubscriptionId = subscriptionId,
            CurrentPlanHandle = currentPlan,
            TargetPlanHandle = targetPlanHandle,
            AtRenewal = false,
            ProratedAdjustmentInCents = preview.ProratedAdjustmentInCents ?? 0L,
            ChargeInCents = preview.ChargeInCents ?? 0L,
            CreditAppliedInCents = preview.CreditAppliedInCents ?? 0L,
            PaymentDueInCents = preview.PaymentDueInCents ?? 0L,
            EffectiveDate = DateTimeOffset.UtcNow,
        };
    }

    public async Task<PlanChangeResultDto> CommitPlanChangeAsync(
        long subscriptionId, string targetPlanHandle, bool atRenewal, long? expectedProrationInCents, CancellationToken ct)
    {
        var subscription = await ReadAsync(subscriptionId, ct);
        var previousPlan = subscription.Product?.Handle ?? string.Empty;

        if (atRenewal)
        {
            var updated = await GuardAsync<SubscriptionResponse, UpdateSubscriptionError>(
                "schedule the plan change",
                c => _client.Subscriptions.UpdateSubscription(
                    (double)subscriptionId,
                    new UpdateSubscriptionRequest
                    {
                        Subscription = new UpdateSubscription { ProductHandle = targetPlanHandle, ProductChangeDelayed = true }
                    },
                    c),
                ct);

            return new PlanChangeResultDto
            {
                SubscriptionId = subscriptionId,
                PreviousPlanHandle = previousPlan,
                NewPlanHandle = targetPlanHandle,
                State = updated.Subscription?.State?.Value ?? "active",
                AtRenewal = true,
                ProrationInCents = 0L,
                EffectiveDate = subscription.CurrentPeriodEndsAt,
            };
        }

        // Re-preview to get the authoritative proration and enforce the stale-preview guard (AC-07b).
        var preview = await PreviewMigrationAsync(subscriptionId, targetPlanHandle, ct);
        var paymentDue = preview.PaymentDueInCents ?? 0L;

        if (expectedProrationInCents is long expected && expected != paymentDue)
        {
            throw new MaxioBillingException(
                $"Stale preview: the prorated amount is now {paymentDue} cents but {expected} was expected. " +
                "Re-preview and confirm again.",
                StatusCodes.Status409Conflict);
        }

        var migrated = await GuardAsync<SubscriptionResponse, MigrateSubscriptionProductError>(
            "change the plan",
            c => _client.SubscriptionProducts.MigrateSubscriptionProduct(
                (double)subscriptionId,
                new SubscriptionProductMigrationRequest { Migration = new SubscriptionProductMigration { ProductHandle = targetPlanHandle } },
                c),
            ct);

        return new PlanChangeResultDto
        {
            SubscriptionId = subscriptionId,
            PreviousPlanHandle = previousPlan,
            NewPlanHandle = migrated.Subscription?.Product?.Handle ?? targetPlanHandle,
            State = migrated.Subscription?.State?.Value ?? "active",
            AtRenewal = false,
            ProrationInCents = paymentDue,
            EffectiveDate = DateTimeOffset.UtcNow,
        };
    }

    private async Task<SubscriptionMigrationPreview> PreviewMigrationAsync(long subscriptionId, string targetPlanHandle, CancellationToken ct)
    {
        var response = await GuardAsync<SubscriptionMigrationPreviewResponse, PreviewSubscriptionProductMigrationError>(
            "preview the plan change",
            c => _client.SubscriptionProducts.PreviewSubscriptionProductMigration(
                (double)subscriptionId,
                new SubscriptionMigrationPreviewRequest { Migration = new SubscriptionMigrationPreviewOptions { ProductHandle = targetPlanHandle } },
                c),
            ct);
        return response.Migration;
    }

    // ---------------------------------------------------------------- Lifecycle (UC4) ---------

    public async Task<LifecycleResultDto> ApplyLifecycleAsync(
        long subscriptionId, string action, bool endOfPeriod, string? reason, CancellationToken ct)
    {
        var subscription = await ReadAsync(subscriptionId, ct);
        var previousState = subscription.State?.Value ?? "unknown";
        var normalized = action.Trim().ToLowerInvariant();

        string newState;
        var scheduledAtPeriodEnd = false;
        DateTimeOffset? effectiveDate = DateTimeOffset.UtcNow;

        switch (normalized)
        {
            case "pause":
                newState = (await GuardAsync<SubscriptionResponse, PauseSubscriptionError>(
                    "pause the subscription",
                    c => _client.SubscriptionStatus.PauseSubscription((double)subscriptionId, null, c), ct))
                    .Subscription?.State?.Value ?? "on_hold";
                break;

            case "resume":
                newState = (await GuardAsync<SubscriptionResponse, ResumeSubscriptionError>(
                    "resume the subscription",
                    c => _client.SubscriptionStatus.ResumeSubscription((double)subscriptionId, null, c), ct))
                    .Subscription?.State?.Value ?? "active";
                break;

            case "reactivate":
                newState = (await GuardAsync<SubscriptionResponse, ReactivateSubscriptionError>(
                    "reactivate the subscription",
                    c => _client.SubscriptionStatus.ReactivateSubscription((double)subscriptionId, null, c), ct))
                    .Subscription?.State?.Value ?? "active";
                break;

            case "cancel" when endOfPeriod:
                // Defer termination to the end of the current billing period (AC-10).
                await GuardAsync<DelayedCancellationResponse, InitiateDelayedCancellationError>(
                    "schedule the cancellation",
                    c => _client.SubscriptionStatus.InitiateDelayedCancellation((double)subscriptionId, null, c), ct);
                var afterSchedule = await ReadAsync(subscriptionId, ct);
                newState = afterSchedule.State?.Value ?? previousState;
                scheduledAtPeriodEnd = true;
                effectiveDate = afterSchedule.CurrentPeriodEndsAt;
                break;

            case "cancel":
                newState = (await GuardAsync<SubscriptionResponse, CancelSubscriptionApiError>(
                    "cancel the subscription",
                    c => _client.SubscriptionStatus.CancelSubscription((double)subscriptionId, null, c), ct))
                    .Subscription?.State?.Value ?? "canceled";
                break;

            default:
                throw new MaxioBillingException($"Unknown lifecycle action '{action}'.", StatusCodes.Status400BadRequest);
        }

        if (!string.IsNullOrWhiteSpace(reason))
        {
            _logger.LogInformation("Lifecycle '{Action}' on subscription {SubscriptionId} reason: {Reason}", normalized, subscriptionId, reason);
        }

        return new LifecycleResultDto
        {
            SubscriptionId = subscriptionId,
            Action = normalized,
            PreviousState = previousState,
            NewState = newState,
            ScheduledAtPeriodEnd = scheduledAtPeriodEnd,
            EffectiveDate = effectiveDate,
        };
    }

    private async Task<Subscription> ReadAsync(long subscriptionId, CancellationToken ct)
    {
        var response = await GuardRawAsync(
            "read the subscription",
            c => _client.Subscriptions.ReadSubscription((double)subscriptionId, include: null, c),
            ct);
        return response.Subscription
            ?? throw new MaxioBillingException("Subscription not found.", StatusCodes.Status404NotFound);
    }

    // ---------------------------------------------------------------- Customer resolution -----

    private async Task<double> EnsureCustomerAsync(string reference, CustomerProfile profile, CancellationToken ct)
    {
        var existing = await TryReadCustomerByReferenceAsync(reference, ct);
        if (existing?.Id is double existingId)
        {
            _logger.LogInformation("Reusing existing Maxio customer {CustomerId} for reference {Reference}", existingId, reference);
            return existingId;
        }

        var created = await GuardAsync<CustomerResponse, CreateCustomerError>(
            "create the customer",
            c => _client.Customers.CreateCustomer(new CreateCustomerRequest
            {
                Customer = new CreateCustomer
                {
                    FirstName = profile.FirstName,
                    LastName = profile.LastName,
                    Email = profile.Email,
                    Reference = reference,
                }
            }, c),
            ct);

        var id = created.Customer.Id
            ?? throw new MaxioBillingException("The billing provider did not return a customer id.", StatusCodes.Status502BadGateway);

        _logger.LogInformation("Created Maxio customer {CustomerId} for reference {Reference}", id, reference);
        return id;
    }

    private async Task<Customer?> TryReadCustomerByReferenceAsync(string reference, CancellationToken ct)
    {
        try
        {
            var response = await _client.Customers.ReadCustomerByReference(reference, ct);
            return response.Customer;
        }
        catch (SdkException<RawError> ex) when (ex.Error.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
        catch (SdkException<RawError> ex)
        {
            throw ToBillingException("look up the customer", ex.Error);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            _logger.LogError(ex, "ReadCustomerByReference transport failure");
            throw Unreachable("look up the customer");
        }
    }

    // ---------------------------------------------------------------- Mapping ------------------

    private static PlanDto MapPlan(Product p) => new()
    {
        Handle = p.Handle ?? string.Empty,
        Id = (long)(p.Id ?? 0d),
        Name = p.Name ?? string.Empty,
        Description = p.Description,
        PriceInCents = p.PriceInCents ?? 0L,
        Interval = (int)(p.Interval ?? 0d),
        IntervalUnit = p.IntervalUnit?.Value ?? "month",
        RequiresPaymentMethod = p.RequireCreditCard ?? false,
    };

    private static SubscriptionDto MapSubscription(Subscription s, string customerReference)
    {
        var priceInCents = s.ProductPriceInCents ?? s.Product?.PriceInCents ?? 0L;
        var interval = (int)(s.Product?.Interval ?? 0d);
        var intervalUnit = s.Product?.IntervalUnit?.Value ?? "month";

        return new SubscriptionDto
        {
            Id = (long)(s.Id ?? 0d),
            PlanHandle = s.Product?.Handle ?? string.Empty,
            PlanName = s.Product?.Name ?? string.Empty,
            State = s.State?.Value ?? "unknown",
            PriceInCents = priceInCents,
            Interval = interval,
            IntervalUnit = intervalUnit,
            MrrInCents = NormalizeMonthly(priceInCents, interval, intervalUnit),
            NextBillingDate = s.NextAssessmentAt ?? s.CurrentPeriodEndsAt,
            CustomerReference = customerReference,
        };
    }

    private static long NormalizeMonthly(long priceInCents, int interval, string intervalUnit)
    {
        if (interval <= 0)
        {
            return priceInCents;
        }

        return intervalUnit.ToLowerInvariant() switch
        {
            "month" => priceInCents / interval,
            "year" => priceInCents / (12L * interval),
            "day" => priceInCents * 30L / interval,
            _ => priceInCents,
        };
    }

    // ---------------------------------------------------------------- Provider-call guards -----

    /// <summary>Runs an SDK call whose error model is a typed <typeparamref name="TError"/>.</summary>
    private async Task<T> GuardAsync<T, TError>(
        string operation, Func<CancellationToken, Task<T>> call, CancellationToken ct)
        where TError : ApiError
    {
        try
        {
            return await call(ct);
        }
        catch (SdkException<TError> ex)
        {
            throw ToBillingException(operation, ex.Error);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            _logger.LogError(ex, "Maxio call '{Operation}' failed at the transport layer", operation);
            throw Unreachable(operation);
        }
    }

    /// <summary>Runs an SDK call whose error model is <see cref="RawError"/> directly (no typed body).</summary>
    private async Task<T> GuardRawAsync<T>(
        string operation, Func<CancellationToken, Task<T>> call, CancellationToken ct)
    {
        try
        {
            return await call(ct);
        }
        catch (SdkException<RawError> ex)
        {
            throw ToBillingException(operation, ex.Error);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            _logger.LogError(ex, "Maxio call '{Operation}' failed at the transport layer", operation);
            throw Unreachable(operation);
        }
    }

    private MaxioBillingException ToBillingException(string operation, ApiError error)
    {
        // Surface a typed 422 validation body clearly (payment-method required, a 3-D Secure action
        // link, usage validation, or an illegal lifecycle/plan-change transition) so the caller gets
        // a clear next step instead of an opaque error (AC-04/AC-05/AC-09).
        if (TryGetValidationMessages(error, out var messages))
        {
            var detail = string.Join("; ", messages);
            _logger.LogWarning("Maxio rejected '{Operation}' (422): {Detail}", operation, detail);
            return new MaxioBillingException(
                $"The billing provider could not {operation}.",
                StatusCodes.Status422UnprocessableEntity,
                Truncate(detail));
        }

        if (error.TryGetRawError(out var raw))
        {
            var status = (int)raw.StatusCode;
            var body = raw.ReadAsString();
            _logger.LogError("Maxio call '{Operation}' returned HTTP {Status}: {Body}", operation, status, body);
            return new MaxioBillingException(
                $"The billing provider rejected the request to {operation}.",
                status,
                Truncate(body));
        }

        _logger.LogError("Maxio call '{Operation}' returned a typed error with no raw body", operation);
        return new MaxioBillingException(
            $"The billing provider returned an error while trying to {operation}.",
            StatusCodes.Status502BadGateway);
    }

    private MaxioBillingException ToBillingException(string operation, RawError raw)
    {
        var status = (int)raw.StatusCode;
        var body = raw.ReadAsString();
        _logger.LogError("Maxio call '{Operation}' returned HTTP {Status}: {Body}", operation, status, body);
        return new MaxioBillingException(
            $"The billing provider rejected the request to {operation}.",
            status,
            Truncate(body));
    }

    // Extracts the 422 validation messages from the operation error types that expose them
    // (the common ErrorListResponse1 shape across create/migrate/lifecycle operations).
    private static bool TryGetValidationMessages(ApiError error, out IReadOnlyList<string> messages)
    {
        IReadOnlyList<string>? found = error switch
        {
            CreateSubscriptionError e when e.TryGetErrorListResponse1(out var v) => v.Errors,
            CreateUsageError e when e.TryGetErrorListResponse1(out var v) => v.Errors,
            MigrateSubscriptionProductError e when e.TryGetErrorListResponse1(out var v) => v.Errors,
            PreviewSubscriptionProductMigrationError e when e.TryGetErrorListResponse1(out var v) => v.Errors,
            UpdateSubscriptionError e when e.TryGetErrorListResponse1(out var v) => v.Errors,
            PauseSubscriptionError e when e.TryGetErrorListResponse1(out var v) => v.Errors,
            ResumeSubscriptionError e when e.TryGetErrorListResponse1(out var v) => v.Errors,
            ReactivateSubscriptionError e when e.TryGetErrorListResponse1(out var v) => v.Errors,
            InitiateDelayedCancellationError e when e.TryGetErrorListResponse1(out var v) => v.Errors,
            _ => null,
        };
        messages = found ?? Array.Empty<string>();
        return found is not null;
    }

    private static MaxioBillingException Unreachable(string operation) =>
        new($"The billing provider is unreachable while trying to {operation}.", StatusCodes.Status502BadGateway);

    private static string Truncate(string value) =>
        value.Length <= 500 ? value : value[..500];
}
