using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace RealEstateInvestment.Services.Assistant;

/// <summary>OpenAI chat-completions compatible provider. All endpoint and credential values come from trusted server configuration.</summary>
public sealed class OpenAiCompatibleAdapter(HttpClient http, Uri endpoint, string model, string? apiKey,
    TimeSpan timeout, TimeProvider clock) : IAssistantConversationProvider, IDisposable
{
    private DateTimeOffset retryAt;
    private readonly SemaphoreSlim slot = new(1, 1);
    public void Dispose() { slot.Dispose(); http.Dispose(); }

    public async Task<AssistantGeneration> GenerateAsync(string question, bool russian,
        IReadOnlyList<AssistantTurn> history, IReadOnlyList<AssistantAnswer> sources, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(apiKey) && !(endpoint.IsLoopback && endpoint.Scheme == "http"))
            return new(null, "disabled", Provider: "openai-compatible", Model: model);
        if (!await slot.WaitAsync(0, ct)) return new(null, "provider_busy", 2, Provider: "openai-compatible", Model: model);
        try
        {
            var now = clock.GetUtcNow();
            if (now < retryAt)
                return new(null, "provider_cooldown", (int)Math.Clamp(Math.Ceiling((retryAt - now).TotalSeconds), 1, 3600), Provider: "openai-compatible", Model: model);

            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(timeout);
            var system = GeminiFaqAdapter.BuildSystemInstruction(russian) + "\n\n" +
                string.Join("\n\n", sources.Select((s, i) => $"[{i + 1}] {s.Answer}"));
            var messages = new List<object> { new { role = "system", content = system } };
            foreach (var turn in history.TakeLast(4))
            {
                messages.Add(new { role = "user", content = turn.Question });
                messages.Add(new { role = "assistant", content = turn.Answer });
            }
            messages.Add(new { role = "user", content = question });
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = JsonContent.Create(new { model, messages, temperature = 0.2, max_tokens = 450 })
            };
            if (!string.IsNullOrWhiteSpace(apiKey))
                request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            if (!response.IsSuccessStatusCode)
            {
                var status = (int)response.StatusCode;
                if (status == 429 || status >= 500)
                {
                    var retry = response.Headers.RetryAfter?.Date ?? now + (response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(15));
                    retryAt = retry > now ? retry : now.AddSeconds(1);
                }
                return new(null, status == 429 ? "provider_429" : status >= 500 ? "provider_5xx" : $"provider_{status}",
                    status == 429 || status >= 500 ? (int)Math.Clamp(Math.Ceiling((retryAt - now).TotalSeconds), 1, 3600) : null,
                    status, "openai-compatible", model);
            }
            await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token);
            using var memory = new MemoryStream();
            var buffer = new byte[2048];
            int read;
            while ((read = await stream.ReadAsync(buffer, deadline.Token)) > 0)
            {
                if (memory.Length + read > 8192) return new(null, "provider_invalid_response", ProviderStatus: 200, Provider: "openai-compatible", Model: model);
                memory.Write(buffer, 0, read);
            }
            using var json = JsonDocument.Parse(memory.ToArray());
            var root = json.RootElement;
            var choice = root.GetProperty("choices")[0];
            if (choice.TryGetProperty("finish_reason", out var finish) && finish.GetString() is not ("stop" or null))
                return new(null, "provider_incomplete", ProviderStatus: 200, Provider: "openai-compatible", Model: model);
            var answer = choice.GetProperty("message").GetProperty("content").GetString()?.Trim();
            if (string.IsNullOrWhiteSpace(answer))
                return new(null, "provider_invalid_answer", ProviderStatus: 200, Provider: "openai-compatible", Model: model);
            var validated = GeminiFaqAdapter.ValidateGeneratedAnswer(answer, russian, sources);
            if (validated is null)
                return new(null, "provider_invalid_answer", ProviderStatus: 200, Provider: "openai-compatible", Model: model);

            int? inputTokens = null, outputTokens = null;
            if (root.TryGetProperty("usage", out var usage))
            {
                if (usage.TryGetProperty("prompt_tokens", out var p) && p.TryGetInt32(out var pi) && pi >= 0) inputTokens = pi;
                if (usage.TryGetProperty("completion_tokens", out var c) && c.TryGetInt32(out var ci) && ci >= 0) outputTokens = ci;
            }
            return new(validated,
                "generated", ProviderStatus: 200, Provider: "openai-compatible", Model: model,
                InputTokens: inputTokens, OutputTokens: outputTokens);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            retryAt = clock.GetUtcNow().AddSeconds(15);
            return new(null, "provider_timeout", 15, Provider: "openai-compatible", Model: model);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or InvalidOperationException or KeyNotFoundException or IndexOutOfRangeException)
        {
            retryAt = clock.GetUtcNow().AddSeconds(15);
            return new(null, "provider_error", 15, Provider: "openai-compatible", Model: model);
        }
        finally { slot.Release(); }
    }
}
