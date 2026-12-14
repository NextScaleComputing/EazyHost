using System.Threading.Channels;
using EazyHost.Core.Entities;
using EazyHost.Core.Interfaces;

namespace EazyHost.Infrastructure.Logging;

public class SystemLogChannel : ISystemLogWriter
{
    private readonly Channel<SystemLog> _channel = Channel.CreateBounded<SystemLog>(new BoundedChannelOptions(4096)
    {
        FullMode = BoundedChannelFullMode.DropOldest,
        SingleReader = true,
        SingleWriter = false
    });

    public ChannelReader<SystemLog> Reader => _channel.Reader;

    public void Enqueue(SystemLog entry)
    {
        entry.Level = TrimMax(entry.Level, 16, "Info");
        entry.Category = TrimMax(entry.Category, 32, "System");
        entry.Action = TrimMax(entry.Action, 120, "Event");
        entry.Message = TrimMax(entry.Message, 1000, "");
        entry.UserId = TrimMaxOrNull(entry.UserId, 255);
        entry.UserName = TrimMaxOrNull(entry.UserName, 150);
        entry.EntityType = TrimMaxOrNull(entry.EntityType, 40);
        entry.EntityId = TrimMaxOrNull(entry.EntityId, 64);
        entry.HttpMethod = TrimMaxOrNull(entry.HttpMethod, 12);
        entry.RequestPath = TrimMaxOrNull(entry.RequestPath, 256);
        entry.IpAddress = TrimMaxOrNull(entry.IpAddress, 64);
        entry.Source = TrimMax(entry.Source, 24, "Web");
        if (entry.CreatedAtUtc == default) entry.CreatedAtUtc = DateTime.UtcNow;

        _channel.Writer.TryWrite(entry);
    }

    private static string TrimMax(string? value, int max, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value)) return fallback;
        var s = value.Trim();
        return s.Length <= max ? s : s[..max];
    }

    private static string? TrimMaxOrNull(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var s = value.Trim();
        return s.Length <= max ? s : s[..max];
    }
}
