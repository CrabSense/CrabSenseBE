using Microsoft.EntityFrameworkCore;
using Google.Apis.Auth.OAuth2;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CrabSenseBE.Application.Common;
using CrabSenseBE.Application.DTOs.Alert;
using CrabSenseBE.Application.DTOs.Auth;
using CrabSenseBE.Application.Interfaces;
using CrabSenseBE.Application.Options;
using CrabSenseBE.Domain.Entities;
using CrabSenseBE.Domain.Enums;
using CrabSenseBE.Domain.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CrabSenseBE.Application.Services;

public partial class NotificationService
{
    private async Task<(bool Ok, string Detail)> DispatchChannelAsync(
        NotificationChannel ch, string title, string body, Guid? userId, CancellationToken ct, Notification? notification = null)
    {
        try
        {
            return ch.ChannelCode switch
            {
                "telegram" => await SendTelegramAsync(ch.ConfigJson, title, body, ct),
                "zalo_oa" => await SendZaloAsync(ch.ConfigJson, title, body, ct),
                "push" when userId is null => (false, "userId required for push"),
                "push" => await SendPushAsync(userId!.Value, title, body, ct, notification),
                "email" => (false, "email provider not configured"),
                "in_app" => (true, "in-app"),
                _ => (false, "unsupported notification channel")
            };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            // Provider URLs or response bodies may contain credentials.
            _logger.LogWarning("Dispatch {Channel} failed: {ErrorType}", ch.ChannelCode, ex.GetType().Name);
            return (false, "Notification provider request failed.");
        }
    }

    private async Task<(bool Ok, string Detail)> SendTelegramAsync(
        string? configJson, string title, string body, CancellationToken ct)
    {
        var (botToken, chatId) = ParseTelegramConfig(configJson);
        if (string.IsNullOrWhiteSpace(botToken) || string.IsNullOrWhiteSpace(chatId))
            return (false, "ConfigJson needs bot_token + chat_id");

        var client = _httpClientFactory.CreateClient("telegram");
        var url = $"https://api.telegram.org/bot{botToken}/sendMessage";
        var payload = new
        {
            chat_id = chatId,
            text = $"*{EscapeMd(title)}*\n{EscapeMd(body)}",
            parse_mode = "Markdown"
        };
        using var res = await client.PostAsJsonAsync(url, payload, ct);
        var raw = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode)
            return (false, $"Telegram HTTP {(int)res.StatusCode}");
        using var parsed = JsonDocument.Parse(raw);
        return parsed.RootElement.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True
            ? (true, "telegram sent") : (false, "Telegram rejected message");
    }

    private async Task<(bool Ok, string Detail)> SendZaloAsync(
        string? configJson, string title, string body, CancellationToken ct)
    {
        // Zalo OA official send requires access_token + user_id; message template varies by OA setup.
        var (accessToken, userId) = ParseZaloConfig(configJson);
        if (string.IsNullOrWhiteSpace(accessToken) || string.IsNullOrWhiteSpace(userId))
            return (false, "ConfigJson needs access_token + user_id");

        var client = _httpClientFactory.CreateClient("zalo");
        const string url = "https://openapi.zalo.me/v3.0/oa/message/cs";
        var payload = new
        {
            recipient = new { user_id = userId },
            message = new { text = $"{title}\n{body}" }
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(payload) };
        request.Headers.TryAddWithoutValidation("access_token", accessToken);
        using var res = await client.SendAsync(request, ct);
        var raw = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode)
            return (false, $"Zalo HTTP {(int)res.StatusCode}");
        using var parsed = JsonDocument.Parse(raw);
        return parsed.RootElement.TryGetProperty("error", out var error) && error.TryGetInt32(out var code) && code == 0
            ? (true, "zalo sent") : (false, "Zalo rejected message");
    }

    private async Task<(bool Ok, string Detail)> SendPushAsync(
        Guid userId, string title, string body, CancellationToken ct, Notification? notification)
    {
        var tokens = (await _uow.UserPushTokens.FindAsync(
            t => t.UserId == userId && t.IsActive, ct)).ToList();
        if (tokens.Count == 0) return (false, "no registered device tokens");
        if (!_fcm.Enabled || string.IsNullOrWhiteSpace(_fcm.ProjectId)
            || (string.IsNullOrWhiteSpace(_fcm.CredentialsJson) && string.IsNullOrWhiteSpace(_fcm.CredentialsPath)))
            return (false, "FCM HTTP v1 not configured; push was not sent.");
        var project = _fcm.ProjectId.Trim();
        if (!System.Text.RegularExpressions.Regex.IsMatch(project, "^[a-zA-Z0-9-]+$"))
            return (false, "Invalid FCM project ID.");

        var json = !string.IsNullOrWhiteSpace(_fcm.CredentialsJson)
            ? _fcm.CredentialsJson : await File.ReadAllTextAsync(_fcm.CredentialsPath!, ct);
        using var credentialDoc = JsonDocument.Parse(json!);
        if (!credentialDoc.RootElement.TryGetProperty("type", out var type) || type.GetString() != "service_account")
            return (false, "FCM requires service-account credentials.");
        var credential = GoogleCredential.FromJson(json!)
            .CreateScoped("https://www.googleapis.com/auth/firebase.messaging");
        var bearer = await credential.UnderlyingCredential.GetAccessTokenForRequestAsync(null, ct);
        var client = _httpClientFactory.CreateClient("fcm");
        var url = $"https://fcm.googleapis.com/v1/projects/{project}/messages:send";
        var sent = 0;
        foreach (var token in tokens.DistinctBy(t => t.Token))
        {
            var payload = PushPayload(token, userId, title, body, notification);
            var outcome = await DispatchDeviceAsync(client, url, bearer, payload, ct);
            if (outcome == "accepted")
            {
                sent++;
                token.LastSeenAt = DateTime.UtcNow;
                _uow.UserPushTokens.Update(token);
            }
            else if (outcome == "unregistered")
            {
                token.IsActive = false;
                _uow.UserPushTokens.Update(token);
            }
            if (notification != null)
                await _uow.NotificationDeliveries.AddAsync(new NotificationDelivery
                {
                    NotificationId = notification.Id, ChannelCode = "push", Recipient = token.Id.ToString(),
                    Status = outcome == "accepted" ? "sent" : "failed",
                    ErrorMessage = outcome == "accepted" ? null : outcome,
                    SentAt = outcome == "accepted" ? DateTime.UtcNow : null
                }, ct);
        }
        var total = tokens.Select(t => t.Token).Distinct().Count();
        return (sent == total, $"devices: accepted {sent}/{total}");
    }

    internal static async Task<string> DispatchDeviceAsync(HttpClient client, string url,
        string bearer, object payload, CancellationToken ct)
    {
        // Retry explicit transient rejections only. A lost response can mean delivery succeeded.
        for (var attempt = 0; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(payload) };
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(8));
                using var res = await client.SendAsync(req, timeout.Token);
                if ((int)res.StatusCode is 429 or 500 or 502 or 503 or 504 && attempt < 2)
                {
                    var retry = res.Headers.RetryAfter;
                    var delay = retry?.Delta ?? (retry?.Date - DateTimeOffset.UtcNow)
                        ?? TimeSpan.FromSeconds((int)res.StatusCode == 429 ? 60 : 1 << attempt);
                    if (delay > TimeSpan.FromSeconds(3)) return "retry_after_exceeds_budget";
                    await Task.Delay(delay < TimeSpan.Zero ? TimeSpan.Zero : delay, ct);
                    continue;
                }
                var raw = await res.Content.ReadAsStringAsync(timeout.Token);
                if (!res.IsSuccessStatusCode)
                    return (int)res.StatusCode == 404 && raw.Contains("UNREGISTERED", StringComparison.Ordinal)
                        ? "unregistered" : $"http_{(int)res.StatusCode}";
                using var parsed = JsonDocument.Parse(raw);
                return parsed.RootElement.ValueKind == JsonValueKind.Object &&
                    parsed.RootElement.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String &&
                    !string.IsNullOrWhiteSpace(name.GetString()) ? "accepted" : "invalid_receipt";
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return "timeout_unknown"; }
            catch (Exception e) when (e is HttpRequestException or IOException or JsonException)
            { return "delivery_unknown"; }
        }
    }
}
