using System.Net.Http.Json;

namespace eShop.WebApp.Services;

/// <summary>
/// Typed client for Subscriptions.API. Registered with <c>.AddApiVersion(1.0)</c> (appends the
/// api-version) and <c>.AddAuthToken()</c> (forwards the signed-in user's bearer token), mirroring
/// the Catalog/Ordering typed clients.
/// </summary>
public class SubscriptionsService(HttpClient httpClient)
{
    private const string BaseUrl = "api/subscriptions/";

    public async Task<PlanDto[]> GetPlansAsync()
        => await httpClient.GetFromJsonAsync<PlanDto[]>($"{BaseUrl}plans") ?? [];

    public async Task<SubscriptionDto[]> GetMySubscriptionsAsync()
        => await httpClient.GetFromJsonAsync<SubscriptionDto[]>($"{BaseUrl}mine") ?? [];

    public Task<SubscriptionDto?> SubscribeAsync(string planHandle, string? couponCode = null)
        => PostAsync<SubscriptionDto>(BaseUrl, new { planHandle, couponCode });

    public Task<UsageDto?> GetUsageAsync(long subscriptionId)
        => httpClient.GetFromJsonAsync<UsageDto>($"{BaseUrl}{subscriptionId}/usage");

    public Task<UsageDto?> ReportUsageAsync(long subscriptionId, decimal quantity, string? memo, string? idempotencyKey)
        => PostAsync<UsageDto>($"{BaseUrl}{subscriptionId}/usage", new { quantity, memo, idempotencyKey });

    public Task<PlanChangePreviewDto?> PreviewPlanChangeAsync(long subscriptionId, string targetPlanHandle, bool atRenewal)
        => PostAsync<PlanChangePreviewDto>($"{BaseUrl}{subscriptionId}/plan-change/preview", new { targetPlanHandle, atRenewal });

    public Task<PlanChangeResultDto?> CommitPlanChangeAsync(long subscriptionId, string targetPlanHandle, bool atRenewal, long? expectedProrationInCents)
        => PostAsync<PlanChangeResultDto>($"{BaseUrl}{subscriptionId}/plan-change", new { targetPlanHandle, atRenewal, expectedProrationInCents });

    public Task<LifecycleResultDto?> LifecycleAsync(long subscriptionId, string action, bool endOfPeriod, string? reason)
        => PostAsync<LifecycleResultDto>($"{BaseUrl}{subscriptionId}/lifecycle", new { action, endOfPeriod, reason });

    private async Task<T?> PostAsync<T>(string uri, object body)
    {
        var response = await httpClient.PostAsJsonAsync(uri, body);
        if (response.IsSuccessStatusCode)
        {
            return await response.Content.ReadFromJsonAsync<T>();
        }

        // Surface the provider/validation message from the Problem response.
        string? detail = null;
        try
        {
            var problem = await response.Content.ReadFromJsonAsync<ProblemResponse>();
            detail = problem?.Detail ?? problem?.Title;
        }
        catch { /* non-problem body */ }

        throw new SubscriptionsApiException(detail ?? $"Request failed ({(int)response.StatusCode}).", (int)response.StatusCode);
    }

    private sealed record ProblemResponse(string? Title, string? Detail, int? Status);
}

/// <summary>Error carrying the Problem detail + status from a failed Subscriptions.API call.</summary>
public sealed class SubscriptionsApiException(string message, int statusCode) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}

// --- Client-side DTOs (match the API JSON; bound case-insensitively by System.Text.Json web defaults) ---

public record PlanDto(string Handle, long Id, string Name, string? Description, long PriceInCents, int Interval, string IntervalUnit, bool RequiresPaymentMethod);

public record SubscriptionDto(long Id, string PlanHandle, string PlanName, string State, long PriceInCents, int Interval, string IntervalUnit, long MrrInCents, DateTimeOffset? NextBillingDate, string CustomerReference);

public record UsageDto(long SubscriptionId, string ComponentHandle, double PeriodToDateUnits, long UnitPriceInCents, long EstimatedPeriodChargeInCents, decimal? QuantityRecorded, string? Memo, bool Deduplicated, long? UsageId);

public record PlanChangePreviewDto(long SubscriptionId, string CurrentPlanHandle, string TargetPlanHandle, bool AtRenewal, long ProratedAdjustmentInCents, long ChargeInCents, long CreditAppliedInCents, long PaymentDueInCents, long? NewPlanPriceInCents, DateTimeOffset? EffectiveDate);

public record PlanChangeResultDto(long SubscriptionId, string PreviousPlanHandle, string NewPlanHandle, string State, bool AtRenewal, long ProrationInCents, DateTimeOffset? EffectiveDate);

public record LifecycleResultDto(long SubscriptionId, string Action, string PreviousState, string NewState, bool ScheduledAtPeriodEnd, DateTimeOffset? EffectiveDate);
