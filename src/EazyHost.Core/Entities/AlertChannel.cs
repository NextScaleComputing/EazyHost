using EazyHost.Core.Enums;

namespace EazyHost.Core.Entities;

public class AlertChannel
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string Name { get; set; } = string.Empty;
    public AlertChannelType ChannelType { get; set; } = AlertChannelType.Discord;
    public string EncryptedWebhookUrl { get; set; } = string.Empty;
    public string? EncryptedSigningSecret { get; set; }
    public AlertSeverity MinSeverity { get; set; } = AlertSeverity.Warning;
    public bool NotifyOnResolved { get; set; } = true;
    public bool IsEnabled { get; set; } = true;
    public DateTime? LastDeliveredAtUtc { get; set; }
    public string? LastError { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
