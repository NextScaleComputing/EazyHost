using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace EazyHost.Infrastructure.Services;

public class AlertNotificationService : IAlertNotificationService
{
    public const string WebhookHttpClientName = "AlertWebhook";

    private readonly EazyHostDbContext _db;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ISecretProtector _protector;
    private readonly ILogger<AlertNotificationService> _logger;

    public AlertNotificationService(
        EazyHostDbContext db,
        IHttpClientFactory httpClientFactory,
        ISecretProtector protector,
        ILogger<AlertNotificationService> logger)
    {
        _db = db;
        _httpClientFactory = httpClientFactory;
        _protector = protector;
        _logger = logger;
    }

    public async Task NotifyIncidentAsync(AlertIncident incident, bool isResolved, CancellationToken ct = default)
    {
        var channels = await _db.AlertChannels
            .Where(c => c.IsEnabled)
            .ToListAsync(ct);

        var eligible = channels
            .Where(c => incident.Severity >= c.MinSeverity && (!isResolved || c.NotifyOnResolved))
            .ToList();

        if (eligible.Count == 0) return;

        foreach (var channel in eligible)
        {
            var result = await DeliverAsync(channel, incident, isResolved, isTest: false, ct);
            if (result.Success)
            {
                channel.LastDeliveredAtUtc = DateTime.UtcNow;
                channel.LastError = null;
            }
            else
            {
                channel.LastError = Truncate(result.Error, 950);
            }
            channel.UpdatedAtUtc = DateTime.UtcNow;
        }

        await _db.SaveChangesAsync(ct);
    }

    public async Task<ServiceResult> SendTestNotificationAsync(AlertChannel channel, CancellationToken ct = default)
    {
        var sampleIncident = new AlertIncident
        {
            Id = Guid.CreateVersion7(),
            RuleType = AlertRuleType.NodeOffline,
            Severity = AlertSeverity.Info,
            Status = AlertIncidentStatus.Open,
            TargetType = AlertTargetType.Node,
            TargetId = Guid.Empty,
            TargetName = "EazyHost Monitoring Test",
            Title = "Test Alert Notification",
            Message = $"This is a test notification for alert channel '{channel.Name}'.",
            OpenedAtUtc = DateTime.UtcNow,
            LastSeenAtUtc = DateTime.UtcNow
        };

        var result = await DeliverAsync(channel, sampleIncident, isResolved: false, isTest: true, ct);
        if (result.Success)
        {
            channel.LastDeliveredAtUtc = DateTime.UtcNow;
            channel.LastError = null;
        }
        else
        {
            channel.LastError = Truncate(result.Error, 950);
        }
        channel.UpdatedAtUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        return result;
    }

    private async Task<ServiceResult> DeliverAsync(
        AlertChannel channel,
        AlertIncident incident,
        bool isResolved,
        bool isTest,
        CancellationToken ct)
    {
        var webhookUrl = _protector.Unprotect(channel.EncryptedWebhookUrl);
        if (string.IsNullOrWhiteSpace(webhookUrl) || !Uri.TryCreate(webhookUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return ServiceResult.Fail("Invalid webhook URL.");
        }

        var payloadJson = BuildPayloadJson(channel.ChannelType, incident, isResolved, isTest);

        try
        {
            var client = _httpClientFactory.CreateClient(WebhookHttpClientName);
            using var request = new HttpRequestMessage(HttpMethod.Post, uri)
            {
                Content = new StringContent(payloadJson, Encoding.UTF8, "application/json")
            };

            if (channel.ChannelType == AlertChannelType.GenericWebhook &&
                !string.IsNullOrWhiteSpace(channel.EncryptedSigningSecret))
            {
                var secret = _protector.Unprotect(channel.EncryptedSigningSecret);
                if (!string.IsNullOrWhiteSpace(secret))
                {
                    var signature = ComputeHmacSha256Hex(payloadJson, secret);
                    request.Headers.Add("X-EazyHost-Signature", $"sha256={signature}");
                }
            }

            request.Headers.Add("X-EazyHost-Event", isTest ? "alert.test" : (isResolved ? "alert.resolved" : "alert.opened"));

            using var response = await client.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(ct);
                var msg = $"HTTP {(int)response.StatusCode}: {Truncate(body, 250)}";
                _logger.LogWarning("Alert channel {Channel} ({Type}) delivery failed: {Error}", channel.Name, channel.ChannelType, msg);
                return ServiceResult.Fail(msg);
            }

            return ServiceResult.Ok();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Alert channel {Channel} ({Type}) delivery exception", channel.Name, channel.ChannelType);
            return ServiceResult.Fail(ex.Message);
        }
    }

    public static string BuildPayloadJson(AlertChannelType channelType, AlertIncident incident, bool isResolved, bool isTest)
    {
        return channelType switch
        {
            AlertChannelType.Discord => BuildDiscordPayload(incident, isResolved, isTest),
            AlertChannelType.Slack => BuildSlackPayload(incident, isResolved, isTest),
            _ => BuildGenericWebhookPayload(incident, isResolved, isTest)
        };
    }

    public static string ComputeHmacSha256Hex(string payload, string secret)
    {
        var keyBytes = Encoding.UTF8.GetBytes(secret);
        var payloadBytes = Encoding.UTF8.GetBytes(payload);
        using var hmac = new HMACSHA256(keyBytes);
        var hash = hmac.ComputeHash(payloadBytes);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static string BuildDiscordPayload(AlertIncident incident, bool isResolved, bool isTest)
    {
        var prefix = isTest ? "[TEST]" : (isResolved ? "[RESOLVED]" : $"[{incident.Severity.ToString().ToUpperInvariant()}]");
        var color = isResolved
            ? 0x10B981 // Emerald
            : incident.Severity switch
            {
                AlertSeverity.Critical => 0xEF4444, // Rose/Red
                AlertSeverity.Warning => 0xF59E0B,  // Amber
                _ => 0x3B82F6                       // Blue
            };

        var fields = new List<object>
        {
            new { name = "Target", value = $"{incident.TargetName} ({incident.TargetType})", inline = true },
            new { name = "Rule", value = incident.RuleType.ToString(), inline = true },
            new { name = "Status", value = isResolved ? "Resolved" : incident.Status.ToString(), inline = true }
        };

        if (incident.CurrentValue.HasValue && incident.ThresholdValue.HasValue)
        {
            fields.Add(new
            {
                name = "Metric",
                value = $"{incident.CurrentValue.Value:F1}% (threshold {incident.ThresholdValue.Value:F1}%)",
                inline = true
            });
        }

        var payload = new
        {
            username = "EazyHost Monitor",
            embeds = new[]
            {
                new
                {
                    title = $"{prefix} {incident.Title}",
                    description = incident.Message,
                    color,
                    fields,
                    timestamp = (isResolved ? incident.ResolvedAtUtc ?? DateTime.UtcNow : incident.OpenedAtUtc).ToString("O")
                }
            }
        };

        return JsonSerializer.Serialize(payload);
    }

    private static string BuildSlackPayload(AlertIncident incident, bool isResolved, bool isTest)
    {
        var prefix = isTest ? "[TEST]" : (isResolved ? "[RESOLVED]" : $"[{incident.Severity.ToString().ToUpperInvariant()}]");
        var color = isResolved
            ? "#10B981"
            : incident.Severity switch
            {
                AlertSeverity.Critical => "#EF4444",
                AlertSeverity.Warning => "#F59E0B",
                _ => "#3B82F6"
            };

        var fields = new List<object>
        {
            new { title = "Target", value = $"{incident.TargetName} ({incident.TargetType})", @short = true },
            new { title = "Rule", value = incident.RuleType.ToString(), @short = true },
            new { title = "Status", value = isResolved ? "Resolved" : incident.Status.ToString(), @short = true }
        };

        if (incident.CurrentValue.HasValue && incident.ThresholdValue.HasValue)
        {
            fields.Add(new
            {
                title = "Metric",
                value = $"{incident.CurrentValue.Value:F1}% (threshold {incident.ThresholdValue.Value:F1}%)",
                @short = true
            });
        }

        var payload = new
        {
            text = $"{prefix} {incident.Title}",
            attachments = new[]
            {
                new
                {
                    color,
                    title = $"{prefix} {incident.Title}",
                    text = incident.Message,
                    fields,
                    footer = "EazyHost Monitoring",
                    ts = new DateTimeOffset(isResolved ? incident.ResolvedAtUtc ?? DateTime.UtcNow : incident.OpenedAtUtc).ToUnixTimeSeconds()
                }
            }
        };

        return JsonSerializer.Serialize(payload);
    }

    private static string BuildGenericWebhookPayload(AlertIncident incident, bool isResolved, bool isTest)
    {
        var payload = new
        {
            @event = isTest ? "alert.test" : (isResolved ? "alert.resolved" : "alert.opened"),
            incidentId = incident.Id,
            ruleType = incident.RuleType.ToString(),
            severity = incident.Severity.ToString(),
            status = isResolved ? AlertIncidentStatus.Resolved.ToString() : incident.Status.ToString(),
            targetType = incident.TargetType.ToString(),
            targetId = incident.TargetId,
            targetName = incident.TargetName,
            title = incident.Title,
            message = incident.Message,
            currentValue = incident.CurrentValue,
            thresholdValue = incident.ThresholdValue,
            openedAtUtc = incident.OpenedAtUtc,
            resolvedAtUtc = incident.ResolvedAtUtc
        };

        return JsonSerializer.Serialize(payload);
    }

    private static string? Truncate(string? value, int maxLen)
    {
        if (string.IsNullOrEmpty(value)) return value;
        return value.Length <= maxLen ? value : value[..maxLen];
    }
}
