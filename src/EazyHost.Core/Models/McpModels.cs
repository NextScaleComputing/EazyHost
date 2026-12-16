using EazyHost.Core.Enums;

namespace EazyHost.Core.Models;

public class CreateMcpApiKeyRequest
{
    public string Name { get; set; } = string.Empty;
    public McpApiKeyScope Scope { get; set; } = McpApiKeyScope.ReadWrite;
    public int? ExpiresInDays { get; set; }
    public DateTime? ExpiresAtUtc { get; set; }
}

public record McpApiKeySummaryDto(
    Guid Id,
    string UserId,
    string UserEmail,
    string UserFullName,
    string Name,
    string KeyPrefix,
    McpApiKeyScope Scope,
    bool IsActive,
    bool IsExpired,
    DateTime? ExpiresAtUtc,
    DateTime? LastUsedAtUtc,
    string? LastUsedIp,
    DateTime CreatedAtUtc,
    DateTime? RevokedAtUtc);

public record CreatedMcpApiKeyResult(
    McpApiKeySummaryDto Key,
    string PlaintextKey);

public record McpApiKeyValidationResult(
    Guid KeyId,
    string UserId,
    string Email,
    string FullName,
    IReadOnlyList<string> Roles,
    McpApiKeyScope Scope);
