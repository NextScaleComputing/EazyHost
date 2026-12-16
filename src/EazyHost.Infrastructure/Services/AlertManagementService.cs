using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Infrastructure.Services;

public class AlertManagementService : IAlertManagementService
{
    private readonly EazyHostDbContext _db;
    private readonly ISecretProtector _protector;
    private readonly IAlertNotificationService _notifications;

    public AlertManagementService(
        EazyHostDbContext db,
        ISecretProtector protector,
        IAlertNotificationService notifications)
    {
        _db = db;
        _protector = protector;
        _notifications = notifications;
    }

    public Task<List<AlertRule>> GetRulesAsync(CancellationToken ct = default) =>
        _db.AlertRules.OrderBy(r => r.RuleType).ToListAsync(ct);

    public async Task<ServiceResult<AlertRule>> UpdateRuleAsync(AlertRuleFormModel model, CancellationToken ct = default)
    {
        var rule = await _db.AlertRules.FirstOrDefaultAsync(r => r.Id == model.Id, ct);
        if (rule == null) return ServiceResult<AlertRule>.Fail("Alert rule not found.");

        if (string.IsNullOrWhiteSpace(model.Name))
            return ServiceResult<AlertRule>.Fail("Rule name is required.");

        var requiresThreshold = rule.RuleType is AlertRuleType.NodeCpuHigh
            or AlertRuleType.NodeMemoryHigh
            or AlertRuleType.NodeStorageHigh;

        if (requiresThreshold && (!model.ThresholdPercent.HasValue || model.ThresholdPercent.Value < 1 || model.ThresholdPercent.Value > 100))
            return ServiceResult<AlertRule>.Fail("Threshold must be between 1% and 100%.");

        rule.Name = model.Name.Trim();
        rule.Severity = model.Severity;
        rule.ThresholdPercent = requiresThreshold ? Math.Round(model.ThresholdPercent!.Value, 1) : null;
        rule.HysteresisPercent = requiresThreshold ? Math.Clamp(Math.Round(model.HysteresisPercent, 1), 0, 50) : 0;
        rule.ConsecutiveFailuresRequired = Math.Clamp(model.ConsecutiveFailuresRequired, 1, 20);
        rule.IsEnabled = model.IsEnabled;
        rule.UpdatedAtUtc = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);
        return ServiceResult<AlertRule>.Ok(rule);
    }

    public async Task<ServiceResult> ToggleRuleAsync(Guid id, CancellationToken ct = default)
    {
        var rule = await _db.AlertRules.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (rule == null) return ServiceResult.Fail("Alert rule not found.");

        rule.IsEnabled = !rule.IsEnabled;
        rule.UpdatedAtUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return ServiceResult.Ok();
    }

    public async Task<List<AlertChannelViewModel>> GetChannelsAsync(CancellationToken ct = default)
    {
        var channels = await _db.AlertChannels
            .OrderBy(c => c.Name)
            .ToListAsync(ct);

        return channels.Select(c =>
        {
            var rawUrl = _protector.Unprotect(c.EncryptedWebhookUrl);
            return new AlertChannelViewModel
            {
                Id = c.Id,
                Name = c.Name,
                ChannelType = c.ChannelType,
                MaskedWebhookUrl = MaskUrl(rawUrl),
                HasSigningSecret = !string.IsNullOrWhiteSpace(c.EncryptedSigningSecret),
                MinSeverity = c.MinSeverity,
                NotifyOnResolved = c.NotifyOnResolved,
                IsEnabled = c.IsEnabled,
                LastDeliveredAtUtc = c.LastDeliveredAtUtc,
                LastError = c.LastError,
                CreatedAtUtc = c.CreatedAtUtc
            };
        }).ToList();
    }

    public async Task<ServiceResult<AlertChannel>> CreateChannelAsync(AlertChannelFormModel model, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(model.Name))
            return ServiceResult<AlertChannel>.Fail("Channel name is required.");

        if (!IsValidHttpUrl(model.WebhookUrl))
            return ServiceResult<AlertChannel>.Fail("A valid http:// or https:// webhook URL is required.");

        var now = DateTime.UtcNow;
        var channel = new AlertChannel
        {
            Name = model.Name.Trim(),
            ChannelType = model.ChannelType,
            EncryptedWebhookUrl = _protector.Protect(model.WebhookUrl!.Trim()),
            EncryptedSigningSecret = string.IsNullOrWhiteSpace(model.SigningSecret)
                ? null
                : _protector.Protect(model.SigningSecret.Trim()),
            MinSeverity = model.MinSeverity,
            NotifyOnResolved = model.NotifyOnResolved,
            IsEnabled = model.IsEnabled,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        _db.AlertChannels.Add(channel);
        await _db.SaveChangesAsync(ct);
        return ServiceResult<AlertChannel>.Ok(channel);
    }

    public async Task<ServiceResult<AlertChannel>> UpdateChannelAsync(Guid id, AlertChannelFormModel model, CancellationToken ct = default)
    {
        var channel = await _db.AlertChannels.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (channel == null) return ServiceResult<AlertChannel>.Fail("Alert channel not found.");

        if (string.IsNullOrWhiteSpace(model.Name))
            return ServiceResult<AlertChannel>.Fail("Channel name is required.");

        if (!string.IsNullOrWhiteSpace(model.WebhookUrl))
        {
            if (!IsValidHttpUrl(model.WebhookUrl))
                return ServiceResult<AlertChannel>.Fail("A valid http:// or https:// webhook URL is required.");
            channel.EncryptedWebhookUrl = _protector.Protect(model.WebhookUrl.Trim());
        }

        if (!string.IsNullOrWhiteSpace(model.SigningSecret))
        {
            channel.EncryptedSigningSecret = _protector.Protect(model.SigningSecret.Trim());
        }

        channel.Name = model.Name.Trim();
        channel.ChannelType = model.ChannelType;
        channel.MinSeverity = model.MinSeverity;
        channel.NotifyOnResolved = model.NotifyOnResolved;
        channel.IsEnabled = model.IsEnabled;
        channel.UpdatedAtUtc = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);
        return ServiceResult<AlertChannel>.Ok(channel);
    }

    public async Task<ServiceResult> ToggleChannelAsync(Guid id, CancellationToken ct = default)
    {
        var channel = await _db.AlertChannels.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (channel == null) return ServiceResult.Fail("Alert channel not found.");

        channel.IsEnabled = !channel.IsEnabled;
        channel.UpdatedAtUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> DeleteChannelAsync(Guid id, CancellationToken ct = default)
    {
        var channel = await _db.AlertChannels.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (channel == null) return ServiceResult.Fail("Alert channel not found.");

        _db.AlertChannels.Remove(channel);
        await _db.SaveChangesAsync(ct);
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> TestChannelAsync(Guid id, CancellationToken ct = default)
    {
        var channel = await _db.AlertChannels.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (channel == null) return ServiceResult.Fail("Alert channel not found.");

        return await _notifications.SendTestNotificationAsync(channel, ct);
    }

    private static bool IsValidHttpUrl(string? url) =>
        !string.IsNullOrWhiteSpace(url) &&
        Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    public static string MaskUrl(string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl)) return "••••••••";
        if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri)) return "••••••••";

        var path = uri.AbsolutePath;
        if (path.Length > 14)
            path = $"{path[..10]}••••{path[^4..]}";
        else if (path.Length > 4)
            path = $"{path[..4]}••••";

        return $"{uri.Scheme}://{uri.Host}{path}";
    }
}
