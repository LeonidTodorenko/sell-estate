using System.Net;
using System.Text;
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
    public async Task LocalOpenAiCompatibleAdapterParsesUsageWithoutCredential()
    {
        using var adapter = new OpenAiCompatibleAdapter(new HttpClient(new Handler(request =>
        {
            Assert.Equal("/v1/chat/completions", request.RequestUri!.AbsolutePath);
            Assert.Null(request.Headers.Authorization);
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

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(send(request));
    }
}
