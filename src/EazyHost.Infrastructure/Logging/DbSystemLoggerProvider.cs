using EazyHost.Core.Entities;
using EazyHost.Core.Interfaces;
using Microsoft.Extensions.Logging;

namespace EazyHost.Infrastructure.Logging;

public class DbSystemLoggerProvider : ILoggerProvider
{
    private readonly ISystemLogWriter _writer;
    private readonly string _source;

    public DbSystemLoggerProvider(ISystemLogWriter writer, string source = "Web")
    {
        _writer = writer;
        _source = source;
    }

    public ILogger CreateLogger(string categoryName) => new DbSystemLogger(_writer, categoryName, _source);

    public void Dispose() { }

    private sealed class DbSystemLogger : ILogger
    {
        private readonly ISystemLogWriter _writer;
        private readonly string _categoryName;
        private readonly string _source;

        public DbSystemLogger(ISystemLogWriter writer, string categoryName, string source)
        {
            _writer = writer;
            _categoryName = categoryName;
            _source = source;
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel)
        {
            if (logLevel < LogLevel.Warning) return false;
            if (_categoryName.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.OrdinalIgnoreCase)) return false;
            if (_categoryName.Contains("SystemLogBackgroundService", StringComparison.OrdinalIgnoreCase)) return false;
            return _categoryName.StartsWith("EazyHost.", StringComparison.OrdinalIgnoreCase) || logLevel >= LogLevel.Error;
        }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;

            var message = formatter(state, exception);
            if (string.IsNullOrWhiteSpace(message) && exception != null)
                message = exception.Message;

            var shortName = _categoryName.Contains('.') ? _categoryName[(_categoryName.LastIndexOf('.') + 1)..] : _categoryName;
            _writer.Enqueue(new SystemLog
            {
                CreatedAtUtc = DateTime.UtcNow,
                Level = logLevel >= LogLevel.Error ? "Error" : "Warning",
                Category = ResolveCategory(_categoryName),
                Action = shortName,
                Message = message,
                Details = exception?.ToString(),
                Source = _source
            });
        }

        private static string ResolveCategory(string name)
        {
            if (name.Contains("ProvisioningWorker", StringComparison.OrdinalIgnoreCase)) return "Worker";
            if (name.Contains("ProxmoxBackup", StringComparison.OrdinalIgnoreCase)) return "Backup";
            if (name.Contains("StorageNas", StringComparison.OrdinalIgnoreCase)) return "Storage";
            if (name.Contains("Proxmox", StringComparison.OrdinalIgnoreCase) || name.Contains("HyperV", StringComparison.OrdinalIgnoreCase)) return "Node";
            if (name.Contains("Vm", StringComparison.OrdinalIgnoreCase)) return "VM";
            if (name.Contains("Ipam", StringComparison.OrdinalIgnoreCase)) return "IPAM";
            if (name.Contains("Account", StringComparison.OrdinalIgnoreCase) || name.Contains("Auth", StringComparison.OrdinalIgnoreCase)) return "Auth";
            return "System";
        }
    }
}
