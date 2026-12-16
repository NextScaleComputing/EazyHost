using EazyHost.Core.Models;

namespace EazyHost.Core.Interfaces;

public interface IMcpApiKeyService
{
    Task<List<McpApiKeySummaryDto>> ListAsync(string userId, bool includeAllForAdmin = false, CancellationToken ct = default);
    Task<ServiceResult<CreatedMcpApiKeyResult>> CreateAsync(string userId, bool isAdmin, CreateMcpApiKeyRequest request, CancellationToken ct = default);
    Task<ServiceResult> RevokeAsync(Guid keyId, string actorUserId, bool isAdmin, CancellationToken ct = default);
    Task<ServiceResult> DeleteAsync(Guid keyId, string actorUserId, bool isAdmin, CancellationToken ct = default);
    Task<McpApiKeyValidationResult?> ValidateKeyAsync(string plaintextKey, string? remoteIp = null, CancellationToken ct = default);
}
