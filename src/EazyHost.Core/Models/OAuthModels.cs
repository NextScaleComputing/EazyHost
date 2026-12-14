using EazyHost.Core.Enums;

namespace EazyHost.Core.Models;

public class OAuthServerFormModel
{
    public Guid? Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Slug { get; set; }
    public OAuthProviderType ProviderType { get; set; } = OAuthProviderType.GenericOAuth2;
    public string? TenantId { get; set; }
    public string ClientId { get; set; } = string.Empty;
    public string? ClientSecret { get; set; }
    public string? DiscoveryUrl { get; set; }
    public string? AuthorizationEndpoint { get; set; }
    public string? TokenEndpoint { get; set; }
    public string? UserInfoEndpoint { get; set; }
    public string? Scopes { get; set; }
    public bool UsePkce { get; set; } = true;
    public string? EmailClaim { get; set; }
    public string? NameClaim { get; set; }
    public string? SubjectClaim { get; set; }
    public bool AutoCreateUsers { get; set; } = false;
    public string DefaultRole { get; set; } = "Customer";
    public string? AllowedDomains { get; set; }
    public int DisplayOrder { get; set; } = 0;
    public bool IsActive { get; set; } = true;
}

public record OAuthAuthorizationRequestResult(
    bool Succeeded,
    string? AuthorizationUrl,
    string? ErrorMessage);

public record OAuthCallbackResult(
    bool Succeeded,
    string? UserId,
    string? Email,
    string? ReturnUrl,
    string? ErrorMessage);

public record OAuthDiscoveryResult(
    bool Succeeded,
    string? AuthorizationEndpoint,
    string? TokenEndpoint,
    string? UserInfoEndpoint,
    string? ErrorMessage);
