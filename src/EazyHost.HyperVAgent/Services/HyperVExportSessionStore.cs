using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace EazyHost.HyperVAgent.Services;

public sealed class HyperVExportSessionStore
{
    public sealed record ExportDiskEntry(
        string SessionId,
        string Token,
        int DiskIndex,
        string FilePath,
        string FileName,
        long FileSizeBytes,
        long VirtualSizeBytes,
        string VhdFormat,
        bool IsTemporaryFile);

    public sealed class ExportSession
    {
        public string SessionId { get; init; } = string.Empty;
        public string VmGuid { get; init; } = string.Empty;
        public DateTime CreatedAtUtc { get; init; } = DateTime.UtcNow;
        public DateTime ExpiresAtUtc { get; init; } = DateTime.UtcNow.AddHours(24);
        public string? TempDirectory { get; init; }
        public List<ExportDiskEntry> Disks { get; init; } = new();
    }

    private readonly ConcurrentDictionary<string, ExportSession> _sessions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ExportDiskEntry> _tokens = new(StringComparer.Ordinal);

    public static string GenerateToken(int numBytes = 32)
    {
        var bytes = RandomNumberGenerator.GetBytes(numBytes);
        return Convert.ToBase64String(bytes)
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');
    }

    public ExportSession RegisterSession(string vmGuid, string? tempDir, List<ExportDiskEntry> disks, TimeSpan? ttl = null)
    {
        PurgeExpired();
        var sessionId = disks.FirstOrDefault()?.SessionId ?? GenerateToken(16);
        var session = new ExportSession
        {
            SessionId = sessionId,
            VmGuid = vmGuid,
            CreatedAtUtc = DateTime.UtcNow,
            ExpiresAtUtc = DateTime.UtcNow.Add(ttl ?? TimeSpan.FromHours(24)),
            TempDirectory = tempDir,
            Disks = disks
        };

        _sessions[sessionId] = session;
        foreach (var disk in disks)
            _tokens[disk.Token] = disk;

        return session;
    }

    public bool TryResolveToken(string token, out ExportDiskEntry? entry)
    {
        PurgeExpired();
        if (_tokens.TryGetValue(token, out var found) &&
            _sessions.TryGetValue(found.SessionId, out var session) &&
            session.ExpiresAtUtc > DateTime.UtcNow &&
            File.Exists(found.FilePath))
        {
            entry = found;
            return true;
        }

        entry = null;
        return false;
    }

    public bool CloseSession(string sessionId)
    {
        if (!_sessions.TryRemove(sessionId, out var session))
            return false;

        foreach (var disk in session.Disks)
            _tokens.TryRemove(disk.Token, out _);

        CleanupTempDirectory(session.TempDirectory);
        return true;
    }

    public void PurgeExpired()
    {
        var now = DateTime.UtcNow;
        foreach (var kv in _sessions)
        {
            if (kv.Value.ExpiresAtUtc <= now)
                CloseSession(kv.Key);
        }
    }

    private static void CleanupTempDirectory(string? tempDir)
    {
        if (string.IsNullOrWhiteSpace(tempDir)) return;
        try
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
        catch
        {
            // Best-effort cleanup; files may still be releasing handles briefly
        }
    }
}
