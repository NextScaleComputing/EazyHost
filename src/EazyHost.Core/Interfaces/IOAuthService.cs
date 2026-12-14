using EazyHost.Core.Entities;
using EazyHost.Core.Models;

namespace EazyHost.Core.Interfaces;

public interface IOAuthService
{
    Task<List<OAuthServer>> GetAllAsync(CancellationToken ct = default);
    Task<List<OAuthServer>> GetActiveAsync(CancellationToken ct = default);
    Task<OAuthServer?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<OAuthServer?> GetBySlugAsync(string slug, CancellationToken ct = default);
    Task<(bool Succeeded, OAuthServer? Server, string? Error)> CreateAsync(OAuthServerFormModel model, CancellationToken ct = default);
    Task<(bool Succeeded, OAuthServer? Server, string? Error)> UpdateAsync(Guid id, OAuthServerFormModel model, CancellationToken ct = default);
    Task<(bool Succeeded, string? Error)> ToggleActiveAsync(Guid id, CancellationToken ct = default);
    Task<(bool Succeeded, string? Error)> DeleteAsync(Guid id, CancellationToken ct = default);
    Task<OAuthDiscoveryResult> DiscoverAsync(string discoveryUrl, CancellationToken ct = default);
    Task<OAuthAuthorizationRequestResult> BuildAuthorizationUrlAsync(string slug, string callbackUrl, string? returnUrl, CancellationToken ct = default);
    Task<OAuthCallbackResult> HandleCallbackAsync(string slug, string code, string state, string callbackUrl, CancellationToken ct = default);
}
