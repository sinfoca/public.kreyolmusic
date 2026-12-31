using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace KreyolMusic.Core.Translation;

public sealed class DeepSeekOptions
{
    public const string Section = "Ai:DeepSeek";

    /// <summary>Secret. Set as the environment variable Ai__DeepSeek__ApiKey.</summary>
    public string ApiKey { get; set; } = "";
    public string Model { get; set; } = "deepseek-flash";

    /// <summary>US dollars per million tokens, at DeepSeek's peak-hour rate (https://api-docs.deepseek.com/quick_start/pricing,
    /// December 2026). Off-peak hours cost half, so the real bill is at most what is counted here.
    /// Update these when the model or DeepSeek's prices change: the monthly limit relies on them.</summary>
    public decimal CachedInputPrice { get; set; } = 0.006m;
    public decimal InputPrice { get; set; } = 0.30m;
    public decimal OutputPrice { get; set; } = 1.20m;
}

/// <summary>What DeepSeek wrote, and what it cost. Problem is set when the answer was cut off (it is paid for all the same).</summary>
public sealed record ChatAnswer(string? Content, string? Problem, decimal Usd, int InputTokens, int OutputTokens);

/// <summary>DeepSeek's chat completions API (https://api-docs.deepseek.com), asked for a JSON object.</summary>
public sealed class DeepSeekChat(HttpClient http, DeepSeekOptions options)
{
    internal static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>A request ready to send, and the most it can cost.</summary>
    public (string RequestJson, decimal MaxUsd) Prepare(string instructions, string text, int maxOutput, double temperature)
    {
        var request = JsonSerializer.Serialize(new
        {
            model = options.Model,
            messages = new object[] { new { role = "system", content = instructions }, new { role = "user", content = text } },
            thinking = new { type = "disabled" },
            response_format = new { type = "json_object" },
            temperature,
            max_tokens = maxOutput,
            stream = false,
        }, Json);
        // A token is at least one byte, so the request's size in bytes is more than its tokens can be.
        return (request, RoundUp((Encoding.UTF8.GetByteCount(request) * options.InputPrice + maxOutput * options.OutputPrice) / 1_000_000m));
    }

    /// <exception cref="TranslationRefusedException">Refused, and not billed.</exception>
    public async Task<ChatAnswer> SendAsync(string requestJson, CancellationToken ct = default)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, "chat/completions")
        {
            Content = new StringContent(requestJson, Encoding.UTF8, "application/json"),
        };
        message.Headers.Authorization = new("Bearer", options.ApiKey.Trim());
        using var response = await http.SendAsync(message, ct);
        if (!response.IsSuccessStatusCode) throw Refused(response.StatusCode);

        var root = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct));
        var usage = root?["usage"] ?? throw new InvalidOperationException("DeepSeek's answer has no usage.");
        int Count(string name) => usage[name]?.GetValue<int>() ?? 0;
        var (input, output, cached) = (Count("prompt_tokens"), Count("completion_tokens"), Count("prompt_cache_hit_tokens"));
        var usd = RoundUp((cached * options.CachedInputPrice + (input - cached) * options.InputPrice + output * options.OutputPrice) / 1_000_000m);

        var choice = root["choices"]?[0];
        if (choice?["finish_reason"]?.GetValue<string>() is var reason and not "stop")
            return new(null, $"The answer was incomplete ({reason}).", usd, input, output);
        return new(choice["message"]?["content"]?.GetValue<string>(), null, usd, input, output);
    }

    private static TranslationRefusedException Refused(HttpStatusCode status) => (int)status switch
    {
        401 or 403 => new("DeepSeek refused the API key. Check Ai__DeepSeek__ApiKey in Azure.", true),
        402 => new("The DeepSeek account has no credit left. Add credit at platform.deepseek.com.", true),
        429 => new("DeepSeek is receiving too many requests. Trying again at the next run.", true),
        404 => new("DeepSeek doesn't know this model.", true),
        >= 500 => new($"DeepSeek is unavailable ({(int)status}). Trying again at the next run.", true),
        _ => new($"DeepSeek refused this text ({(int)status}).", false),
    };

    private static decimal RoundUp(decimal usd) => Math.Ceiling(usd * 1_000_000m) / 1_000_000m;
}
