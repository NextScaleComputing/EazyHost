using System.ComponentModel.DataAnnotations.Schema;
using EazyHost.Core.Enums;

namespace EazyHost.Core.Entities;

[Table("OAuthServers")]
public class OAuthServer
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public OAuthProviderType ProviderType { get; set; } = OAuthProviderType.GenericOAuth2;
    public string? TenantId { get; set; }
    public string ClientId { get; set; } = string.Empty;
    public string ClientSecretEncrypted { get; set; } = string.Empty;
    public string? DiscoveryUrl { get; set; }
    public string AuthorizationEndpoint { get; set; } = string.Empty;
    public string TokenEndpoint { get; set; } = string.Empty;
    public string? UserInfoEndpoint { get; set; }
    public string Scopes { get; set; } = "openid profile email";
    public bool UsePkce { get; set; } = true;
    public string EmailClaim { get; set; } = "email";
    public string NameClaim { get; set; } = "name";
    public string SubjectClaim { get; set; } = "sub";
    public bool AutoCreateUsers { get; set; } = false;
    public string DefaultRole { get; set; } = "Customer";
    public string? AllowedDomains { get; set; }
    public int DisplayOrder { get; set; } = 0;
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
