using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KreyolMusic.Core.Email;

public sealed record EmailMessage(string To, string Subject, string Html, string Text)
{
    /// <summary>The address behind the "Unsubscribe" button mail apps show (RFC 8058). It must accept a POST without a
    /// sign-in. Null for emails a fan can't unsubscribe from, such as sign-in codes.</summary>
    public string? UnsubscribeUrl { get; init; }
}

public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken ct = default);
}

public sealed class ResendOptions
{
    public const string Section = "Resend";

    /// <summary>Secret. Set as the environment variable Resend__ApiKey.</summary>
    public string ApiKey { get; set; } = "";

    /// <summary>Must be an address on a domain verified in Resend.</summary>
    public string From { get; set; } = "Kreyol Music <no-reply@kreyolmusic.com>";
}

/// <summary>Sends through the Resend HTTP API (https://resend.com/docs/api-reference/emails/send-email).</summary>
public sealed class ResendEmailSender(HttpClient http, IOptions<ResendOptions> options, ILogger<ResendEmailSender> logger)
    : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "emails")
        {
            Content = JsonContent.Create(new ResendPayload(options.Value.From, [message.To], message.Subject,
                message.Html, message.Text, message.UnsubscribeUrl is null ? null : new()
                {
                    ["List-Unsubscribe"] = $"<{message.UnsubscribeUrl}>",
                    ["List-Unsubscribe-Post"] = "List-Unsubscribe=One-Click",
                })),
        };
        request.Headers.Authorization = new("Bearer", options.Value.ApiKey);
        using var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            logger.LogError("Resend refused the email: {Status} {Body}", (int)response.StatusCode, body);
            throw new InvalidOperationException($"Email could not be sent (Resend {(int)response.StatusCode}).");
        }
    }

    private sealed record ResendPayload(
        [property: JsonPropertyName("from")] string From,
        [property: JsonPropertyName("to")] string[] To,
        [property: JsonPropertyName("subject")] string Subject,
        [property: JsonPropertyName("html")] string Html,
        [property: JsonPropertyName("text")] string Text,
        [property: JsonPropertyName("headers"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Dictionary<string, string>? Headers);
}

/// <summary>Development only: writes the email, code included, to the log instead of sending it.</summary>
public sealed class LogEmailSender(ILogger<LogEmailSender> logger) : IEmailSender
{
    public Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        logger.LogWarning("DEV EMAIL (not sent) to {To}: {Subject}\n{Text}", message.To, message.Subject, message.Text);
        return Task.CompletedTask;
    }
}
