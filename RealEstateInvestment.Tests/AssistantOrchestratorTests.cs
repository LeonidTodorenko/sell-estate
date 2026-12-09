using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using RealEstateInvestment.Services.Assistant;
using Xunit;

namespace RealEstateInvestment.Tests;

public sealed class AssistantOrchestratorTests
{
    [Fact]
    public async Task SwitchesOnceAfterRateLimitAndReturnsNextProviderUsage()
    {
        var primary = new FixedProvider(new(null, "provider_429", 30, 429));
        var backup = new FixedProvider(new(new AssistantAnswer("answered", "v1", null, "ok", []), "generated",
            ProviderStatus: 200, InputTokens: 11, OutputTokens: 4));
        var orchestrator = new AssistantOrchestrator(
            [new("gemini", 100, "gemini-flash", primary), new("compatible", 200, "local-model", backup)],
            NullLogger<AssistantOrchestrator>.Instance);

        var result = await orchestrator.GenerateAsync("hello", false, [], [], default);

        Assert.Equal("generated", result.Reason);
        Assert.Equal("compatible", result.Provider);
        Assert.Equal(11, result.InputTokens);
        Assert.Equal(4, result.OutputTokens);
        Assert.Equal(1, primary.Calls);
        Assert.Equal(1, backup.Calls);
    }

    [Theory]
    [InlineData("provider_5xx", 503)]
    [InlineData("provider_timeout", null)]
    [InlineData("local_rate_limit", 429)]
    public async Task SwitchesOnTemporaryFailuresOnlyOnce(string reason, int? status)
    {
        var primary = new FixedProvider(new(null, reason, 10, status));
        var backup = new FixedProvider(new(new AssistantAnswer("answered", "v1", null, "ok", []), "generated"));
        var orchestrator = new AssistantOrchestrator(
            [new("gemini", 100, "gemini-flash", primary), new("compatible", 200, "local-model", backup)],
            NullLogger<AssistantOrchestrator>.Instance);

        var result = await orchestrator.GenerateAsync("hello", false, [], [], default);

        Assert.Equal("generated", result.Reason);
        Assert.Equal(1, primary.Calls);
        Assert.Equal(1, backup.Calls);
    }

    [Theory]
    [InlineData("provider_filtered", 200)]
    [InlineData("provider_401", 401)]
    public async Task DoesNotFailOverOnSafetyOrAuthorizationRejection(string reason, int status)
    {
        var primary = new FixedProvider(new(null, reason, ProviderStatus: status));
        var backup = new FixedProvider(new(new AssistantAnswer("answered", "v1", null, "must not run", []), "generated"));
        var orchestrator = new AssistantOrchestrator(
            [new("gemini", 100, "gemini-flash", primary), new("compatible", 200, "local-model", backup)],
            NullLogger<AssistantOrchestrator>.Instance);

        var result = await orchestrator.GenerateAsync("hello", false, [], [], default);

        Assert.Equal(reason, result.Reason);
        Assert.Equal(1, primary.Calls);
        Assert.Equal(0, backup.Calls);
    }

    [Fact]
    public async Task RealGeminiAdapter503FailsOverAgainFromItsCooldown()
    {
        var handler = new Handler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            response.Headers.RetryAfter = new(TimeSpan.FromSeconds(60));
            return response;
        });
        using var gemini = new GeminiFaqAdapter(new HttpClient(handler), "fixture-key", TimeProvider.System,
            TimeSpan.FromSeconds(1));
        var backup = new FixedProvider(new(new AssistantAnswer("answered", "v1", null, "ok", []), "generated"));
        using var orchestrator = new AssistantOrchestrator(
            [new("gemini", 100, "gemini-flash", gemini, TimeSpan.FromSeconds(1)),
                new("compatible", 200, "local-model", backup, TimeSpan.FromSeconds(1))],
            NullLogger<AssistantOrchestrator>.Instance);

        var first = await orchestrator.GenerateAsync("hello", false, [], [], default);
        var second = await orchestrator.GenerateAsync("hello again", false, [], [], default);

        Assert.Equal("generated", first.Reason);
        Assert.Equal("generated", second.Reason);
        Assert.Equal(1, handler.Calls);
        Assert.Equal(2, backup.Calls);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "provider_401")]
    [InlineData(HttpStatusCode.Forbidden, "provider_403")]
    public async Task RealGeminiAuthErrorsDoNotFailOverDuringCooldown(HttpStatusCode status, string reason)
    {
        var handler = new Handler(_ =>
        {
            var response = new HttpResponseMessage(status);
            response.Headers.RetryAfter = new(TimeSpan.FromSeconds(60));
            return response;
        });
        using var gemini = new GeminiFaqAdapter(new HttpClient(handler), "fixture-key", TimeProvider.System,
            TimeSpan.FromSeconds(1));
        var backup = new FixedProvider(new(new AssistantAnswer("answered", "v1", null, "must not run", []), "generated"));
        using var orchestrator = new AssistantOrchestrator(
            [new("gemini", 100, "gemini-flash", gemini, TimeSpan.FromSeconds(1)),
                new("compatible", 200, "local-model", backup, TimeSpan.FromSeconds(1))],
            NullLogger<AssistantOrchestrator>.Instance);

        Assert.Equal(reason, (await orchestrator.GenerateAsync("hello", false, [], [], default)).Reason);
        Assert.Equal(reason, (await orchestrator.GenerateAsync("hello again", false, [], [], default)).Reason);
        Assert.Equal(1, handler.Calls);
        Assert.Equal(0, backup.Calls);
    }

    [Fact]
    public async Task RealGeminiSafetyRejectionDoesNotFailOver()
    {
        var handler = new Handler(_ => new(HttpStatusCode.OK)
        {
            Content = new StringContent("""
                {"candidates":[{"finishReason":"BLOCKLIST","content":{"parts":[{"text":"blocked"}]}}]}
                """, Encoding.UTF8, "application/json")
        });
        using var gemini = new GeminiFaqAdapter(new HttpClient(handler), "fixture-key", TimeProvider.System,
            TimeSpan.FromSeconds(1));
        var backup = new FixedProvider(new(new AssistantAnswer("answered", "v1", null, "must not run", []), "generated"));
        using var orchestrator = new AssistantOrchestrator(
            [new("gemini", 100, "gemini-flash", gemini), new("compatible", 200, "local-model", backup)],
            NullLogger<AssistantOrchestrator>.Instance);

        var result = await orchestrator.GenerateAsync("hello", false, [], [], default);

        Assert.Equal("provider_filtered", result.Reason);
        Assert.Equal(0, backup.Calls);
    }

    [Fact]
    public async Task CallerCancellationFromRealGeminiIsPropagatedWithoutFailover()
    {
        var handler = new AsyncHandler(async (_, ct) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var gemini = new GeminiFaqAdapter(new HttpClient(handler), "fixture-key", TimeProvider.System,
            TimeSpan.FromSeconds(5));
        var backup = new FixedProvider(new(new AssistantAnswer("answered", "v1", null, "must not run", []), "generated"));
        using var orchestrator = new AssistantOrchestrator(
            [new("gemini", 100, "gemini-flash", gemini, TimeSpan.FromSeconds(5)), new("compatible", 200, "local-model", backup)],
            NullLogger<AssistantOrchestrator>.Instance);
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            orchestrator.GenerateAsync("hello", false, [], [], cancel.Token));

        Assert.Equal(1, handler.Calls);
        Assert.Equal(0, backup.Calls);
    }

    [Fact]
    public async Task ProviderDeadlineLeavesReservedTimeForFallback()
    {
        var primary = new WaitingProvider();
        var backup = new WaitingProvider(TimeSpan.FromMilliseconds(30));
        using var orchestrator = new AssistantOrchestrator(
            [new("primary", 100, "primary-model", primary, TimeSpan.FromSeconds(1)),
                new("backup", 200, "backup-model", backup, TimeSpan.FromMilliseconds(200))],
            NullLogger<AssistantOrchestrator>.Instance, TimeSpan.FromMilliseconds(400));

        var result = await orchestrator.GenerateAsync("hello", false, [], [], default);

        Assert.Equal("generated", result.Reason);
        Assert.Equal(1, primary.Calls);
        Assert.Equal(1, backup.Calls);
    }

    [Fact]
    public async Task OrchestratorBudgetExhaustionReturnsControlledResult()
    {
        var primary = new WaitingProvider();
        using var orchestrator = new AssistantOrchestrator(
            [new("primary", 100, "primary-model", primary)], NullLogger<AssistantOrchestrator>.Instance,
            TimeSpan.FromMilliseconds(50));

        var result = await orchestrator.GenerateAsync("hello", false, [], [], default);

        Assert.Equal("orchestrator_budget_exhausted", result.Reason);
        Assert.Equal(1, primary.Calls);
    }

    [Fact]
    public async Task ControllerTurnsInternalBudgetExhaustionIntoFaqFallback()
    {
        using var host = new AssistantTestHost(services => services.AddSingleton<IAssistantConversationProvider>(
            new FixedProvider(new(null, "orchestrator_budget_exhausted"))));
        host.Login(host.Actor);

        using var response = await host.Client.PostAsJsonAsync("/api/assistant/ask", new
        {
            text = "Tell me something general",
            allowExternal = true
        });
        response.EnsureSuccessStatusCode();
        var answer = await response.Content.ReadFromJsonAsync<AssistantAnswer>();

        Assert.Equal("faq_fallback", answer!.Status);
        Assert.Contains("Live chat is temporarily unavailable.", answer.Answer);
    }

    [Fact]
    public async Task LocalOpenAiCompatibleAdapterParsesUsageWithoutCredential()
    {
        using var adapter = new OpenAiCompatibleAdapter(new HttpClient(new Handler(request =>
        {
            Assert.Equal("/v1/chat/completions", request.RequestUri!.AbsolutePath);
            Assert.Null(request.Headers.Authorization);
            using var prompt = System.Text.Json.JsonDocument.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
            var system = prompt.RootElement.GetProperty("messages")[0].GetProperty("content").GetString()!;
            Assert.Contains("identity verification", system);
            Assert.Contains("A property plan lists deadlines.", system);
            Assert.DoesNotContain(".cs", system);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {"choices":[{"finish_reason":"stop","message":{"content":"A property plan lists deadlines. [1]"}}],"usage":{"prompt_tokens":21,"completion_tokens":8}}
                    """, Encoding.UTF8, "application/json")
            };
        })), new Uri("http://127.0.0.1:1234/v1/chat/completions"), "fixture-model", null,
            TimeSpan.FromSeconds(2), TimeProvider.System);

        var result = await adapter.GenerateAsync("payment plan", false, [],
            [new AssistantAnswer("answered", "v1", "payment-plan", "A property plan lists deadlines.", ["fixture"])], default);

        Assert.Equal("generated", result.Reason);
        Assert.Equal("openai-compatible", result.Provider);
        Assert.Equal("fixture-model", result.Model);
        Assert.Equal(21, result.InputTokens);
        Assert.Equal(8, result.OutputTokens);
        Assert.Equal("A property plan lists deadlines.", result.Answer!.Answer);
    }

    private sealed class FixedProvider(AssistantGeneration result) : IAssistantConversationProvider
    {
        public int Calls { get; private set; }
        public Task<AssistantGeneration> GenerateAsync(string question, bool russian, IReadOnlyList<AssistantTurn> history,
            IReadOnlyList<AssistantAnswer> sources, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(result);
        }
    }

    private sealed class WaitingProvider(TimeSpan? delay = null) : IAssistantConversationProvider
    {
        public int Calls { get; private set; }
        public async Task<AssistantGeneration> GenerateAsync(string question, bool russian, IReadOnlyList<AssistantTurn> history,
            IReadOnlyList<AssistantAnswer> sources, CancellationToken ct)
        {
            Calls++;
            if (delay is { } wait) await Task.Delay(wait, ct);
            else await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return new(new AssistantAnswer("answered", "v1", null, "ok", []), "generated");
        }
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> send) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Call(request);
        private Task<HttpResponseMessage> Call(HttpRequestMessage request)
        {
            Calls++;
            return Task.FromResult(send(request));
        }
    }

    private sealed class AsyncHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return send(request, cancellationToken);
        }
    }
}
