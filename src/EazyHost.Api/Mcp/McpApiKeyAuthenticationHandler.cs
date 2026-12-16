using System.Security.Claims;
using System.Text.Encodings.Web;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Core.Security;
using EazyHost.Infrastructure.Data;
using EazyHost.Infrastructure.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace EazyHost.Api.Mcp;

public static class McpApiKeyAuthenticationDefaults
{
    public const string AuthenticationScheme = "McpApiKey";
    public const string PolicyName = "McpAccess";
    public const string HeaderName = "X-Api-Key";
}

public static class McpClaimTypes
{
    public const string Scope = "mcp_scope";
    public const string KeyId = "mcp_key_id";
}

public class McpApiKeyAuthenticationOptions : AuthenticationSchemeOptions;

public class McpApiKeyAuthenticationHandler : AuthenticationHandler<McpApiKeyAuthenticationOptions>
{
    private readonly IOptionsMonitor<McpOptions> _mcpOptions;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IMcpApiKeyService _apiKeyService;

    public McpApiKeyAuthenticationHandler(
        IOptionsMonitor<McpApiKeyAuthenticationOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        IOptionsMonitor<McpOptions> mcpOptions,
        UserManager<ApplicationUser> userManager,
        IMcpApiKeyService apiKeyService)
        : base(options, logger, encoder)
    {
        _mcpOptions = mcpOptions;
        _userManager = userManager;
        _apiKeyService = apiKeyService;
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var configuredStaticKey = _mcpOptions.CurrentValue.ApiKey;
        var remoteIp = Context.Connection.RemoteIpAddress?.ToString();

        // 1. Explicit X-Api-Key header takes precedence and fails closed if invalid.
        if (Request.Headers.TryGetValue(McpApiKeyAuthenticationDefaults.HeaderName, out var headerValues))
        {
            var providedKey = headerValues.ToString().Trim();
            if (string.IsNullOrEmpty(providedKey))
                return AuthenticateResult.Fail("Empty MCP API key.");

            if (ApiKeyValidator.IsValid(providedKey, configuredStaticKey))
                return await BuildStaticKeyResultAsync();

            var validated = await _apiKeyService.ValidateKeyAsync(providedKey, remoteIp, Context.RequestAborted);
            if (validated != null)
                return BuildDatabaseKeyResult(validated);

            return AuthenticateResult.Fail("Invalid, revoked, or expired MCP API key.");
        }

        // 2. Allow MCP API key via Authorization: Bearer <key> without interfering with JWT Bearer tokens.
        if (Request.Headers.TryGetValue("Authorization", out var authValues))
        {
            var authHeader = authValues.ToString().Trim();
            if (authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                var token = authHeader["Bearer ".Length..].Trim();
                if (string.IsNullOrEmpty(token))
                    return AuthenticateResult.NoResult();

                if (ApiKeyValidator.IsValid(token, configuredStaticKey))
                    return await BuildStaticKeyResultAsync();

                if (!LooksLikeJwt(token))
                {
                    var validated = await _apiKeyService.ValidateKeyAsync(token, remoteIp, Context.RequestAborted);
                    if (validated != null)
                        return BuildDatabaseKeyResult(validated);

                    if (token.StartsWith(McpApiKeyService.KeyTokenPrefix, StringComparison.Ordinal))
                        return AuthenticateResult.Fail("Invalid, revoked, or expired MCP API key.");
                }
            }
        }

        return AuthenticateResult.NoResult();
    }

    private static bool LooksLikeJwt(string token)
    {
        var firstDot = token.IndexOf('.');
        if (firstDot <= 0) return false;
        var secondDot = token.IndexOf('.', firstDot + 1);
        return secondDot > firstDot + 1 && token.IndexOf('.', secondDot + 1) < 0;
    }

    private AuthenticateResult BuildDatabaseKeyResult(McpApiKeyValidationResult validated)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, validated.UserId),
            new(ClaimTypes.Email, validated.Email),
            new(ClaimTypes.Name, string.IsNullOrWhiteSpace(validated.FullName) ? validated.Email : validated.FullName),
            new(McpClaimTypes.KeyId, validated.KeyId.ToString()),
            new(McpClaimTypes.Scope, validated.Scope.ToString()),
            new("auth_method", "mcp_db_key")
        };

        foreach (var role in validated.Roles)
        {
            claims.Add(new Claim(ClaimTypes.Role, role));
        }

        var identity = new ClaimsIdentity(claims, Scheme.Name);
        var principal = new ClaimsPrincipal(identity);
        return AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name));
    }

    private async Task<AuthenticateResult> BuildStaticKeyResultAsync()
    {
        var mcpOptions = _mcpOptions.CurrentValue;
        ApplicationUser? user = null;

        if (!string.IsNullOrWhiteSpace(mcpOptions.ApiKeyUserEmail))
        {
            user = await _userManager.FindByEmailAsync(mcpOptions.ApiKeyUserEmail.Trim());
        }

        if (user == null)
        {
            var admins = await _userManager.GetUsersInRoleAsync(DbSeeder.AdminRole);
            user = admins.FirstOrDefault();
        }

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user?.Id ?? "mcp-api-key"),
            new(ClaimTypes.Email, user?.Email ?? mcpOptions.ApiKeyUserEmail ?? "mcp@eazyhost.local"),
            new(ClaimTypes.Name, user?.FullName ?? "MCP Service Admin"),
            new(ClaimTypes.Role, DbSeeder.AdminRole),
            new(McpClaimTypes.Scope, McpApiKeyScope.FullAdmin.ToString()),
            new("auth_method", "mcp_static_key")
        };

        if (user != null)
        {
            var roles = await _userManager.GetRolesAsync(user);
            foreach (var role in roles.Where(r => !string.Equals(r, DbSeeder.AdminRole, StringComparison.OrdinalIgnoreCase)))
            {
                claims.Add(new Claim(ClaimTypes.Role, role));
            }
        }

        var identity = new ClaimsIdentity(claims, Scheme.Name);
        var principal = new ClaimsPrincipal(identity);
        return AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name));
    }
}
