using System.Security.Cryptography;
using System.Text;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Infrastructure.Services;

public class McpApiKeyService : IMcpApiKeyService
{
    public const string KeyTokenPrefix = "ezm_";
    private const int KeyPrefixDisplayLength = 12;
    private static readonly TimeSpan LastUsedWriteThrottle = TimeSpan.FromSeconds(60);

    private readonly EazyHostDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;

    public McpApiKeyService(EazyHostDbContext db, UserManager<ApplicationUser> userManager)
    {
        _db = db;
        _userManager = userManager;
    }

    public async Task<List<McpApiKeySummaryDto>> ListAsync(string userId, bool includeAllForAdmin = false, CancellationToken ct = default)
    {
        var query = _db.McpApiKeys
            .AsNoTracking()
            .Include(k => k.User)
            .AsQueryable();

        if (!includeAllForAdmin)
            query = query.Where(k => k.UserId == userId);

        var now = DateTime.UtcNow;
        var keys = await query
            .OrderByDescending(k => k.CreatedAtUtc)
            .ToListAsync(ct);

        return keys.Select(k => ToSummary(k, now)).ToList();
    }

    public async Task<ServiceResult<CreatedMcpApiKeyResult>> CreateAsync(
        string userId,
        bool isAdmin,
        CreateMcpApiKeyRequest request,
        CancellationToken ct = default)
    {
        var name = request.Name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name))
            return ServiceResult<CreatedMcpApiKeyResult>.Fail("Key name is required.");

        if (name.Length > 120)
            return ServiceResult<CreatedMcpApiKeyResult>.Fail("Key name cannot exceed 120 characters.");

        if (request.Scope == McpApiKeyScope.FullAdmin && !isAdmin)
            return ServiceResult<CreatedMcpApiKeyResult>.Fail("Only administrators can create FullAdmin MCP API keys.");

        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user == null)
            return ServiceResult<CreatedMcpApiKeyResult>.Fail("User account not found.");

        DateTime? expiresAtUtc = null;
        if (request.ExpiresAtUtc.HasValue)
        {
            expiresAtUtc = DateTime.SpecifyKind(request.ExpiresAtUtc.Value, DateTimeKind.Utc);
            if (expiresAtUtc <= DateTime.UtcNow)
                return ServiceResult<CreatedMcpApiKeyResult>.Fail("Expiration date must be in the future.");
        }
        else if (request.ExpiresInDays.HasValue && request.ExpiresInDays.Value > 0)
        {
            if (request.ExpiresInDays.Value > 3650)
                return ServiceResult<CreatedMcpApiKeyResult>.Fail("Expiration cannot exceed 3650 days.");
            expiresAtUtc = DateTime.UtcNow.AddDays(request.ExpiresInDays.Value);
        }

        var plaintextKey = GeneratePlaintextKey();
        var keyHash = ComputeKeyHash(plaintextKey);
        var keyPrefix = plaintextKey[..Math.Min(KeyPrefixDisplayLength, plaintextKey.Length)];

        var entity = new McpApiKey
        {
            UserId = userId,
            Name = name,
            KeyPrefix = keyPrefix,
            KeyHash = keyHash,
            Scope = request.Scope,
            IsActive = true,
            ExpiresAtUtc = expiresAtUtc,
            CreatedAtUtc = DateTime.UtcNow
        };

        _db.McpApiKeys.Add(entity);
        await _db.SaveChangesAsync(ct);

        return ServiceResult<CreatedMcpApiKeyResult>.Ok(new CreatedMcpApiKeyResult(
            ToSummary(entity, DateTime.UtcNow, user),
            plaintextKey));
    }

    public async Task<ServiceResult> RevokeAsync(Guid keyId, string actorUserId, bool isAdmin, CancellationToken ct = default)
    {
        var key = await _db.McpApiKeys.FirstOrDefaultAsync(k => k.Id == keyId, ct);
        if (key == null)
            return ServiceResult.Fail("MCP API key not found.");

        if (!isAdmin && key.UserId != actorUserId)
            return ServiceResult.Fail("You do not have permission to revoke this MCP API key.");

        if (!key.IsActive)
            return ServiceResult.Ok();

        key.IsActive = false;
        key.RevokedAtUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> DeleteAsync(Guid keyId, string actorUserId, bool isAdmin, CancellationToken ct = default)
    {
        var key = await _db.McpApiKeys.FirstOrDefaultAsync(k => k.Id == keyId, ct);
        if (key == null)
            return ServiceResult.Fail("MCP API key not found.");

        if (!isAdmin && key.UserId != actorUserId)
            return ServiceResult.Fail("You do not have permission to delete this MCP API key.");

        _db.McpApiKeys.Remove(key);
        await _db.SaveChangesAsync(ct);
        return ServiceResult.Ok();
    }

    public async Task<McpApiKeyValidationResult?> ValidateKeyAsync(string plaintextKey, string? remoteIp = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(plaintextKey))
            return null;

        var candidate = plaintextKey.Trim();
        var candidateHash = ComputeKeyHash(candidate);

        var key = await _db.McpApiKeys
            .Include(k => k.User)
            .FirstOrDefaultAsync(k => k.KeyHash == candidateHash, ct);

        if (key == null || !key.IsActive || key.RevokedAtUtc.HasValue)
            return null;

        // Constant-time verification on the stored hash digest
        var expectedBytes = Encoding.ASCII.GetBytes(key.KeyHash);
        var providedBytes = Encoding.ASCII.GetBytes(candidateHash);
        if (!CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes))
            return null;

        var now = DateTime.UtcNow;
        if (key.ExpiresAtUtc.HasValue && key.ExpiresAtUtc.Value <= now)
            return null;

        // Throttle last-used timestamp updates to avoid write amplification under rapid MCP tool calls
        if (!key.LastUsedAtUtc.HasValue || (now - key.LastUsedAtUtc.Value) >= LastUsedWriteThrottle)
        {
            key.LastUsedAtUtc = now;
            if (!string.IsNullOrWhiteSpace(remoteIp))
                key.LastUsedIp = remoteIp.Length > 64 ? remoteIp[..64] : remoteIp;
            await _db.SaveChangesAsync(ct);
        }

        var roles = (await _userManager.GetRolesAsync(key.User)).ToList();

        // Downgrade FullAdmin scope defensively if the user is no longer an Administrator
        var effectiveScope = key.Scope == McpApiKeyScope.FullAdmin && !roles.Contains(DbSeeder.AdminRole, StringComparer.OrdinalIgnoreCase)
            ? McpApiKeyScope.ReadWrite
            : key.Scope;

        return new McpApiKeyValidationResult(
            key.Id,
            key.UserId,
            key.User.Email ?? string.Empty,
            key.User.FullName,
            roles,
            effectiveScope);
    }

    public static string GeneratePlaintextKey()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        var token = Convert.ToBase64String(bytes)
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');
        return $"{KeyTokenPrefix}{token}";
    }

    public static string ComputeKeyHash(string plaintextKey)
    {
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(plaintextKey));
        return Convert.ToHexStringLower(digest);
    }

    private static McpApiKeySummaryDto ToSummary(McpApiKey k, DateTime now, ApplicationUser? userOverride = null)
    {
        var owner = userOverride ?? k.User;
        var isExpired = k.ExpiresAtUtc.HasValue && k.ExpiresAtUtc.Value <= now;
        return new McpApiKeySummaryDto(
            k.Id,
            k.UserId,
            owner?.Email ?? string.Empty,
            owner?.FullName ?? string.Empty,
            k.Name,
            k.KeyPrefix,
            k.Scope,
            k.IsActive && !isExpired,
            isExpired,
            k.ExpiresAtUtc,
            k.LastUsedAtUtc,
            k.LastUsedIp,
            k.CreatedAtUtc,
            k.RevokedAtUtc);
    }
}
