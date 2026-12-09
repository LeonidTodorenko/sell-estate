using Microsoft.Extensions.Configuration;
using System.Diagnostics;

namespace RealEstateInvestment.Services.Assistant;

public sealed record AssistantProviderEntry(string Name, int Priority, string Model,
    IAssistantConversationProvider Provider, TimeSpan? Timeout = null);

/// <summary>Runs each configured provider at most once, within one request budget.</summary>
public sealed class AssistantOrchestrator(IReadOnlyList<AssistantProviderEntry> providers,
    ILogger<AssistantOrchestrator> logger, TimeSpan? requestBudgetOverride = null) : IAssistantConversationProvider, IDisposable
{
    private static readonly TimeSpan RequestBudget = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan FallbackReserve = TimeSpan.FromSeconds(8);
    public void Dispose()
    {
        foreach (var provider in providers.Select(x => x.Provider).Distinct())
            if (provider is IDisposable disposable && provider is not GeminiFaqAdapter) disposable.Dispose();
    }

    public async Task<AssistantGeneration> GenerateAsync(string question, bool russian,
        IReadOnlyList<AssistantTurn> history, IReadOnlyList<AssistantAnswer> sources, CancellationToken ct)
    {
        var requestBudget = requestBudgetOverride ?? RequestBudget;
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(requestBudget);
        var elapsed = Stopwatch.StartNew();
        AssistantGeneration? last = null;
        var ordered = providers.OrderBy(p => p.Priority).Take(2).ToArray();
        for (var index = 0; index < ordered.Length; index++)
        {
            if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
            var remaining = requestBudget - elapsed.Elapsed;
            if (budget.IsCancellationRequested || remaining <= TimeSpan.Zero)
                return new(null, "orchestrator_budget_exhausted", Provider: last?.Provider, Model: last?.Model);
            var entry = ordered[index];
            var fallbackReserve = index + 1 < ordered.Length
                ? Min(ordered[index + 1].Timeout ?? FallbackReserve, FallbackReserve)
                : TimeSpan.Zero;
            var attemptLimit = Min(entry.Timeout ?? TimeSpan.FromSeconds(12), remaining - fallbackReserve);
            if (attemptLimit <= TimeSpan.Zero)
                return new(null, "orchestrator_budget_exhausted", Provider: last?.Provider, Model: last?.Model);

            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(budget.Token);
            attempt.CancelAfter(attemptLimit);
            var attemptStarted = Stopwatch.GetTimestamp();
            AssistantGeneration result;
            try
            {
                result = await entry.Provider.GenerateAsync(question, russian, history, sources, attempt.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                var reason = budget.IsCancellationRequested ? "orchestrator_budget_exhausted" : "provider_timeout";
                result = new(null, reason, Provider: entry.Name, Model: entry.Model);
            }
            result = result with { Provider = result.Provider ?? entry.Name, Model = result.Model ?? entry.Model };
            last = result;
            logger.LogInformation("Assistant provider attempt provider={Provider} model={Model} reason={Reason} status={Status} duration_ms={DurationMs} retry_after_s={RetryAfterSeconds} input_tokens={InputTokens} output_tokens={OutputTokens}",
                result.Provider, result.Model, result.Reason, result.ProviderStatus,
                (long)Stopwatch.GetElapsedTime(attemptStarted).TotalMilliseconds, result.RetryAfterSeconds,
                result.InputTokens, result.OutputTokens);
            if (result.Answer is not null) return result;
            if (budget.IsCancellationRequested)
                return new(null, "orchestrator_budget_exhausted", Provider: result.Provider, Model: result.Model);
            if (index + 1 >= ordered.Length || !ShouldFailOver(result)) break;
            logger.LogInformation("Assistant provider switch from={Provider} to={NextProvider} reason={Reason}",
                entry.Name, ordered[index + 1].Name, result.Reason);
        }

        return last ?? new(null, "disabled");
    }

    private static TimeSpan Min(TimeSpan left, TimeSpan right) => left <= right ? left : right;

    private static bool ShouldFailOver(AssistantGeneration result) => result.Reason is
        "disabled" or "provider_busy" or "local_rate_limit" or "provider_cooldown" or "provider_429" or "provider_5xx" or "provider_timeout" or "provider_error";

    public static bool HasConfiguredOpenAiCompatibleProvider(IConfiguration? config)
    {
        if (config is null) return false;
        var section = config.GetSection("Assistant:Providers:OpenAICompatible");
        var endpointValue = section["Endpoint"]?.Trim();
        var model = section["Model"]?.Trim();
        var hasCredential = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASSISTANT_OPENAI_API_KEY"));
        return section.GetValue("Enabled", false) && Uri.TryCreate(endpointValue, UriKind.Absolute, out var endpoint) &&
            (endpoint.Scheme == "https" || endpoint.Scheme == "http" && endpoint.IsLoopback) &&
            string.IsNullOrEmpty(endpoint.UserInfo) && string.IsNullOrEmpty(endpoint.Fragment) &&
            !string.IsNullOrWhiteSpace(model) && model.Length <= 100 &&
            (endpoint.IsLoopback && endpoint.Scheme == "http" || hasCredential);
    }

    public static AssistantOrchestrator FromConfiguration(IServiceProvider services, IConfiguration config,
        ILogger<AssistantOrchestrator> logger)
    {
        var entries = new List<AssistantProviderEntry>();
        var gemini = config.GetSection("Assistant:Gemini");
        var geminiTimeout = TimeSpan.FromMilliseconds(Math.Clamp(gemini.GetValue<int?>("TimeoutMs") ?? 12000, 500, 15000));
        entries.Add(new("gemini", gemini.GetValue("Priority", 100), "gemini-3.5-flash-lite",
            services.GetRequiredService<GeminiFaqAdapter>(), geminiTimeout));

        var compatible = config.GetSection("Assistant:Providers:OpenAICompatible");
        var endpointValue = compatible["Endpoint"]?.Trim();
        var model = compatible["Model"]?.Trim();
        if (HasConfiguredOpenAiCompatibleProvider(config) && Uri.TryCreate(endpointValue, UriKind.Absolute, out var endpoint))
        {
            var timeout = TimeSpan.FromMilliseconds(Math.Clamp(compatible.GetValue<int?>("TimeoutMs") ?? 8000, 500, 12000));
            var http = new HttpClient(new SocketsHttpHandler
            {
                AllowAutoRedirect = false, UseCookies = false, UseProxy = false,
                PooledConnectionLifetime = TimeSpan.FromMinutes(5), ActivityHeadersPropagator = null
            });
            var adapter = new OpenAiCompatibleAdapter(http, endpoint, model!, Environment.GetEnvironmentVariable("ASSISTANT_OPENAI_API_KEY"), timeout, TimeProvider.System);
            entries.Add(new("openai-compatible", compatible.GetValue("Priority", 200), model!, adapter, timeout));
        }
        return new(entries, logger);
    }
}
