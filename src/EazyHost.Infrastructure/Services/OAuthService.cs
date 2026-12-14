using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace EazyHost.Infrastructure.Services;

public partial class OAuthService : IOAuthService
{
    private static readonly TimeSpan StateLifetime = TimeSpan.FromMinutes(10);

    private readonly EazyHostDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IMemoryCache _cache;
    private readonly ISecretProtector _protector;
    private readonly ISystemLogWriter _logWriter;

    public OAuthService(
        EazyHostDbContext db,
        UserManager<ApplicationUser> userManager,
        IHttpClientFactory httpClientFactory,
        IMemoryCache cache,
        ISecretProtector protector,
        ISystemLogWriter logWriter)
    {
        _db = db;
        _userManager = userManager;
        _httpClientFactory = httpClientFactory;
        _cache = cache;
        _protector = protector;
        _logWriter = logWriter;
    }

    public Task<List<OAuthServer>> GetAllAsync(CancellationToken ct = default) =>
        _db.OAuthServers
            .OrderBy(s => s.DisplayOrder)
            .ThenBy(s => s.Name)
            .ToListAsync(ct);

    public Task<List<OAuthServer>> GetActiveAsync(CancellationToken ct = default) =>
        _db.OAuthServers
            .Where(s => s.IsActive)
            .OrderBy(s => s.DisplayOrder)
            .ThenBy(s => s.Name)
            .ToListAsync(ct);

    public Task<OAuthServer?> GetByIdAsync(Guid id, CancellationToken ct = default) =>
        _db.OAuthServers.FirstOrDefaultAsync(s => s.Id == id, ct);

    public Task<OAuthServer?> GetBySlugAsync(string slug, CancellationToken ct = default)
    {
        var normalized = NormalizeSlug(slug);
        return _db.OAuthServers.FirstOrDefaultAsync(s => s.Slug == normalized, ct);
    }

    public async Task<(bool Succeeded, OAuthServer? Server, string? Error)> CreateAsync(
        OAuthServerFormModel model, CancellationToken ct = default)
    {
        var (valid, error) = await PrepareAndValidateAsync(model, isCreate: true, existingId: null, ct);
        if (!valid) return (false, null, error);

        var entity = new OAuthServer
        {
            ClientSecretEncrypted = _protector.Protect(model.ClientSecret!.Trim()),
            CreatedAt = DateTime.UtcNow
        };
        ApplyFormToEntity(entity, model);

        _db.OAuthServers.Add(entity);
        await _db.SaveChangesAsync(ct);
        WriteAudit("OAuth.Created", $"Added OAuth server '{entity.Name}' ({entity.ProviderType}).", entity.Id.ToString());
        return (true, entity, null);
    }

    public async Task<(bool Succeeded, OAuthServer? Server, string? Error)> UpdateAsync(
        Guid id, OAuthServerFormModel model, CancellationToken ct = default)
    {
        var entity = await _db.OAuthServers.FirstOrDefaultAsync(s => s.Id == id, ct);
        if (entity == null) return (false, null, "OAuth server not found.");

        var (valid, error) = await PrepareAndValidateAsync(model, isCreate: false, existingId: id, ct);
        if (!valid) return (false, null, error);

        ApplyFormToEntity(entity, model);
        if (!string.IsNullOrWhiteSpace(model.ClientSecret))
            entity.ClientSecretEncrypted = _protector.Protect(model.ClientSecret.Trim());

        await _db.SaveChangesAsync(ct);
        WriteAudit("OAuth.Updated", $"Updated OAuth server '{entity.Name}'.", entity.Id.ToString());
        return (true, entity, null);
    }

    public async Task<(bool Succeeded, string? Error)> ToggleActiveAsync(Guid id, CancellationToken ct = default)
    {
        var entity = await _db.OAuthServers.FirstOrDefaultAsync(s => s.Id == id, ct);
        if (entity == null) return (false, "OAuth server not found.");

        entity.IsActive = !entity.IsActive;
        entity.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        WriteAudit("OAuth.Toggled", $"{(entity.IsActive ? "Enabled" : "Disabled")} OAuth server '{entity.Name}'.", entity.Id.ToString());
        return (true, null);
    }

    public async Task<(bool Succeeded, string? Error)> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var entity = await _db.OAuthServers.FirstOrDefaultAsync(s => s.Id == id, ct);
        if (entity == null) return (false, "OAuth server not found.");

        _db.OAuthServers.Remove(entity);
        await _db.SaveChangesAsync(ct);
        WriteAudit("OAuth.Deleted", $"Deleted OAuth server '{entity.Name}'.", entity.Id.ToString());
        return (true, null);
    }

    public async Task<OAuthDiscoveryResult> DiscoverAsync(string discoveryUrl, CancellationToken ct = default)
    {
        if (!Uri.TryCreate(discoveryUrl.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            return new OAuthDiscoveryResult(false, null, null, null, "Discovery URL must be a valid HTTP(S) URL.");

        var url = uri.ToString();
        if (!url.Contains("/.well-known/", StringComparison.OrdinalIgnoreCase))
            url = url.TrimEnd('/') + "/.well-known/openid-configuration";

        try
        {
            var client = _httpClientFactory.CreateClient("OAuth");
            using var response = await client.GetAsync(url, ct);
            if (!response.IsSuccessStatusCode)
                return new OAuthDiscoveryResult(false, null, null, null, $"Discovery request failed ({(int)response.StatusCode}).");

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var root = doc.RootElement;
            return new OAuthDiscoveryResult(
                true,
                GetJsonString(root, "authorization_endpoint"),
                GetJsonString(root, "token_endpoint"),
                GetJsonString(root, "userinfo_endpoint"),
                null);
        }
        catch (Exception ex)
        {
            return new OAuthDiscoveryResult(false, null, null, null, $"Discovery failed: {ex.Message}");
        }
    }

    public async Task<OAuthAuthorizationRequestResult> BuildAuthorizationUrlAsync(
        string slug, string callbackUrl, string? returnUrl, CancellationToken ct = default)
    {
        var server = await GetBySlugAsync(slug, ct);
        if (server == null || !server.IsActive)
            return new OAuthAuthorizationRequestResult(false, null, "OAuth provider is unavailable or disabled.");

        var state = GenerateRandomBase64Url(32);
        var codeVerifier = server.UsePkce ? GenerateRandomBase64Url(32) : null;
        _cache.Set(StateCacheKey(state), new OAuthStatePayload(server.Id, server.Slug, codeVerifier, returnUrl), StateLifetime);

        var query = new Dictionary<string, string>
        {
            ["client_id"] = server.ClientId,
            ["redirect_uri"] = callbackUrl,
            ["response_type"] = "code",
            ["scope"] = server.Scopes,
            ["state"] = state
        };

        if (codeVerifier != null)
        {
            query["code_challenge"] = ComputePkceChallenge(codeVerifier);
            query["code_challenge_method"] = "S256";
        }

        var separator = server.AuthorizationEndpoint.Contains('?') ? "&" : "?";
        var qs = string.Join("&", query.Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}"));
        return new OAuthAuthorizationRequestResult(true, $"{server.AuthorizationEndpoint}{separator}{qs}", null);
    }

    public async Task<OAuthCallbackResult> HandleCallbackAsync(
        string slug, string code, string state, string callbackUrl, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(state))
            return FailCallback("Missing authorization code or state.");

        if (!_cache.TryGetValue<OAuthStatePayload>(StateCacheKey(state), out var payload) || payload == null)
            return FailCallback("OAuth session expired or invalid state. Please try signing in again.");

        _cache.Remove(StateCacheKey(state));
        if (!string.Equals(payload.Slug, NormalizeSlug(slug), StringComparison.OrdinalIgnoreCase))
            return FailCallback("OAuth state mismatch.");

        var server = await _db.OAuthServers.FirstOrDefaultAsync(s => s.Id == payload.ServerId && s.IsActive, ct);
        if (server == null)
            return FailCallback("OAuth provider is no longer active.");

        var tokenResult = await ExchangeCodeAsync(server, code, callbackUrl, payload.CodeVerifier, ct);
        if (!tokenResult.Succeeded)
            return FailCallback(tokenResult.Error ?? "Token exchange failed.");

        var claims = await ExtractUserClaimsAsync(server, tokenResult.AccessToken, tokenResult.IdToken, ct);
        if (string.IsNullOrWhiteSpace(claims.Email) || string.IsNullOrWhiteSpace(claims.Subject))
            return FailCallback("OAuth provider did not return an email address or user identifier.");

        if (!IsDomainAllowed(server.AllowedDomains, claims.Email))
            return FailCallback($"Email domain for '{claims.Email}' is not permitted for {server.Name}.");

        return await ResolveOrProvisionUserAsync(server, claims, payload.ReturnUrl);
    }

    private async Task<(bool Valid, string? Error)> PrepareAndValidateAsync(
        OAuthServerFormModel model, bool isCreate, Guid? existingId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(model.Name))
            return (false, "Display name is required.");
        if (string.IsNullOrWhiteSpace(model.ClientId))
            return (false, "Client ID is required.");
        if (isCreate && string.IsNullOrWhiteSpace(model.ClientSecret))
            return (false, "Client Secret is required.");

        model.Slug = NormalizeSlug(string.IsNullOrWhiteSpace(model.Slug) ? model.Name : model.Slug);
        if (string.IsNullOrWhiteSpace(model.Slug))
            return (false, "A valid URL slug is required.");

        var slugTaken = await _db.OAuthServers.AnyAsync(s => s.Slug == model.Slug && s.Id != existingId, ct);
        if (slugTaken)
            return (false, $"Slug '{model.Slug}' is already in use by another OAuth server.");

        ApplyProviderPresets(model);
        if (!string.IsNullOrWhiteSpace(model.DiscoveryUrl)
            && (string.IsNullOrWhiteSpace(model.AuthorizationEndpoint) || string.IsNullOrWhiteSpace(model.TokenEndpoint)))
        {
            var discovered = await DiscoverAsync(model.DiscoveryUrl, ct);
            if (!discovered.Succeeded) return (false, discovered.ErrorMessage);
            model.AuthorizationEndpoint ??= discovered.AuthorizationEndpoint;
            model.TokenEndpoint ??= discovered.TokenEndpoint;
            model.UserInfoEndpoint ??= discovered.UserInfoEndpoint;
        }

        if (string.IsNullOrWhiteSpace(model.AuthorizationEndpoint) || string.IsNullOrWhiteSpace(model.TokenEndpoint))
            return (false, "Authorization Endpoint and Token Endpoint are required.");

        return (true, null);
    }

    private static void ApplyProviderPresets(OAuthServerFormModel model)
    {
        if (model.ProviderType == OAuthProviderType.Microsoft365)
        {
            var tenant = string.IsNullOrWhiteSpace(model.TenantId) ? "common" : model.TenantId.Trim();
            model.TenantId = tenant;
            model.DiscoveryUrl = EmptyToNull(model.DiscoveryUrl) ?? $"https://login.microsoftonline.com/{tenant}/v2.0/.well-known/openid-configuration";
            model.AuthorizationEndpoint = EmptyToNull(model.AuthorizationEndpoint) ?? $"https://login.microsoftonline.com/{tenant}/oauth2/v2.0/authorize";
            model.TokenEndpoint = EmptyToNull(model.TokenEndpoint) ?? $"https://login.microsoftonline.com/{tenant}/oauth2/v2.0/token";
            model.UserInfoEndpoint = EmptyToNull(model.UserInfoEndpoint) ?? "https://graph.microsoft.com/oidc/userinfo";
        }
        else if (model.ProviderType == OAuthProviderType.Google)
        {
            model.DiscoveryUrl = EmptyToNull(model.DiscoveryUrl) ?? "https://accounts.google.com/.well-known/openid-configuration";
            model.AuthorizationEndpoint = EmptyToNull(model.AuthorizationEndpoint) ?? "https://accounts.google.com/o/oauth2/v2/auth";
            model.TokenEndpoint = EmptyToNull(model.TokenEndpoint) ?? "https://oauth2.googleapis.com/token";
            model.UserInfoEndpoint = EmptyToNull(model.UserInfoEndpoint) ?? "https://openidconnect.googleapis.com/v1/userinfo";
        }
    }

    private static void ApplyFormToEntity(OAuthServer entity, OAuthServerFormModel model)
    {
        entity.Name = model.Name.Trim();
        entity.Slug = model.Slug!.Trim();
        entity.ProviderType = model.ProviderType;
        entity.TenantId = EmptyToNull(model.TenantId);
        entity.ClientId = model.ClientId.Trim();
        entity.DiscoveryUrl = EmptyToNull(model.DiscoveryUrl);
        entity.AuthorizationEndpoint = model.AuthorizationEndpoint!.Trim();
        entity.TokenEndpoint = model.TokenEndpoint!.Trim();
        entity.UserInfoEndpoint = EmptyToNull(model.UserInfoEndpoint);
        entity.Scopes = EmptyToNull(model.Scopes) ?? "openid profile email";
        entity.UsePkce = model.UsePkce;
        entity.EmailClaim = EmptyToNull(model.EmailClaim) ?? "email";
        entity.NameClaim = EmptyToNull(model.NameClaim) ?? "name";
        entity.SubjectClaim = EmptyToNull(model.SubjectClaim) ?? "sub";
        entity.AutoCreateUsers = model.AutoCreateUsers;
        entity.DefaultRole = model.DefaultRole == DbSeeder.AdminRole ? DbSeeder.AdminRole : DbSeeder.CustomerRole;
        entity.AllowedDomains = EmptyToNull(model.AllowedDomains);
        entity.DisplayOrder = model.DisplayOrder;
        entity.IsActive = model.IsActive;
        entity.UpdatedAt = DateTime.UtcNow;
    }

    private async Task<(bool Succeeded, string? AccessToken, string? IdToken, string? Error)> ExchangeCodeAsync(
        OAuthServer server, string code, string callbackUrl, string? codeVerifier, CancellationToken ct)
    {
        string clientSecret;
        try
        {
            clientSecret = _protector.Unprotect(server.ClientSecretEncrypted);
        }
        catch
        {
            return (false, null, null, "Unable to decrypt OAuth client secret. Please re-save the secret in Admin Setup.");
        }

        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = callbackUrl,
            ["client_id"] = server.ClientId,
            ["client_secret"] = clientSecret
        };
        if (!string.IsNullOrWhiteSpace(codeVerifier))
            form["code_verifier"] = codeVerifier;

        var client = _httpClientFactory.CreateClient("OAuth");
        using var req = new HttpRequestMessage(HttpMethod.Post, server.TokenEndpoint)
        {
            Content = new FormUrlEncodedContent(form)
        };
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var response = await client.SendAsync(req, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            return (false, null, null, $"Token exchange failed ({(int)response.StatusCode}).");

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        return (true, GetJsonString(root, "access_token"), GetJsonString(root, "id_token"), null);
    }

    private async Task<(string? Subject, string? Email, string? Name)> ExtractUserClaimsAsync(
        OAuthServer server, string? accessToken, string? idToken, CancellationToken ct)
    {
        var claims = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(idToken))
            MergeJwtPayloadClaims(idToken, claims);

        if (!string.IsNullOrWhiteSpace(server.UserInfoEndpoint) && !string.IsNullOrWhiteSpace(accessToken))
            await MergeUserInfoClaimsAsync(server.UserInfoEndpoint, accessToken, claims, ct);

        var subject = FirstClaim(claims, server.SubjectClaim, "sub", "oid", "id");
        var email = FirstClaim(claims, server.EmailClaim, "email", "preferred_username", "upn");
        var name = FirstClaim(claims, server.NameClaim, "name", "given_name") ?? email;
        return (subject, email, name);
    }

    private static void MergeJwtPayloadClaims(string jwt, Dictionary<string, string> target)
    {
        var parts = jwt.Split('.');
        if (parts.Length < 2) return;

        try
        {
            var json = Encoding.UTF8.GetString(DecodeBase64Url(parts[1]));
            using var doc = JsonDocument.Parse(json);
            CopyJsonProperties(doc.RootElement, target);
        }
        catch
        {
            // Ignore malformed JWT payload and rely on UserInfoEndpoint if available
        }
    }

    private async Task MergeUserInfoClaimsAsync(
        string userInfoEndpoint, string accessToken, Dictionary<string, string> target, CancellationToken ct)
    {
        try
        {
            var client = _httpClientFactory.CreateClient("OAuth");
            using var req = new HttpRequestMessage(HttpMethod.Get, userInfoEndpoint);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            using var response = await client.SendAsync(req, ct);
            if (!response.IsSuccessStatusCode) return;

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            CopyJsonProperties(doc.RootElement, target);
        }
        catch
        {
            // Fallback to id_token claims already collected
        }
    }

    private async Task<OAuthCallbackResult> ResolveOrProvisionUserAsync(
        OAuthServer server, (string? Subject, string? Email, string? Name) claims, string? returnUrl)
    {
        var loginProvider = $"OAuth:{server.Id}";
        var user = await _userManager.FindByLoginAsync(loginProvider, claims.Subject!);

        if (user == null)
        {
            user = await _userManager.FindByEmailAsync(claims.Email!);
            if (user != null)
            {
                await _userManager.AddLoginAsync(user, new UserLoginInfo(loginProvider, claims.Subject!, server.Name));
            }
            else
            {
                if (!server.AutoCreateUsers)
                    return FailCallback($"No EazyHost account exists for '{claims.Email}'. Contact your administrator.");

                user = new ApplicationUser
                {
                    UserName = claims.Email!,
                    Email = claims.Email!,
                    FullName = claims.Name ?? claims.Email!,
                    EmailConfirmed = true,
                    CreatedAt = DateTime.UtcNow
                };

                var createResult = await _userManager.CreateAsync(user);
                if (!createResult.Succeeded)
                    return FailCallback(string.Join(" ", createResult.Errors.Select(e => e.Description)));

                var role = server.DefaultRole == DbSeeder.AdminRole ? DbSeeder.AdminRole : DbSeeder.CustomerRole;
                await _userManager.AddToRoleAsync(user, role);
                await _userManager.AddLoginAsync(user, new UserLoginInfo(loginProvider, claims.Subject!, server.Name));
                WriteAudit("OAuth.UserProvisioned", $"Auto-provisioned user '{user.Email}' via '{server.Name}' ({role}).", user.Id);
            }
        }

        WriteAudit("OAuth.SignIn", $"User '{user.Email}' signed in via '{server.Name}'.", user.Id);
        return new OAuthCallbackResult(true, user.Id, user.Email, returnUrl, null);
    }

    private static bool IsDomainAllowed(string? allowedDomains, string email)
    {
        if (string.IsNullOrWhiteSpace(allowedDomains)) return true;
        var atIndex = email.LastIndexOf('@');
        if (atIndex < 0 || atIndex == email.Length - 1) return false;

        var domain = email[(atIndex + 1)..].Trim();
        var allowed = allowedDomains.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return allowed.Any(d => string.Equals(d.TrimStart('@'), domain, StringComparison.OrdinalIgnoreCase));
    }

    private void WriteAudit(string action, string message, string? entityId)
    {
        _logWriter.Enqueue(new SystemLog
        {
            Level = "Information",
            Category = "Auth",
            Action = action,
            Message = message,
            EntityType = "OAuthServer",
            EntityId = entityId,
            Source = "Web"
        });
    }

    private static OAuthCallbackResult FailCallback(string error) =>
        new(false, null, null, null, error);

    private static string StateCacheKey(string state) => $"oauth_state:{state}";

    private static string? EmptyToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? GetJsonString(JsonElement root, string prop) =>
        root.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

    private static void CopyJsonProperties(JsonElement root, Dictionary<string, string> target)
    {
        if (root.ValueKind != JsonValueKind.Object) return;
        foreach (var prop in root.EnumerateObject())
        {
            var value = prop.Value.ValueKind == JsonValueKind.String ? prop.Value.GetString() : prop.Value.ToString();
            if (!string.IsNullOrWhiteSpace(value))
                target[prop.Name] = value;
        }
    }

    private static string? FirstClaim(Dictionary<string, string> claims, params string[] keys)
    {
        foreach (var key in keys)
        {
            if (!string.IsNullOrWhiteSpace(key) && claims.TryGetValue(key, out var val) && !string.IsNullOrWhiteSpace(val))
                return val;
        }
        return null;
    }

    private static string GenerateRandomBase64Url(int byteCount) =>
        ToBase64Url(RandomNumberGenerator.GetBytes(byteCount));

    private static string ComputePkceChallenge(string verifier) =>
        ToBase64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    private static string ToBase64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] DecodeBase64Url(string input)
    {
        var padded = input.Replace('-', '+').Replace('_', '/');
        padded = (padded.Length % 4) switch
        {
            2 => padded + "==",
            3 => padded + "=",
            _ => padded
        };
        return Convert.FromBase64String(padded);
    }

    private static string NormalizeSlug(string input)
    {
        var lowered = SlugInvalidRegex().Replace(input.Trim().ToLowerInvariant(), "-");
        return SlugMultiDashRegex().Replace(lowered, "-").Trim('-');
    }

    [GeneratedRegex("[^a-z0-9-]+")]
    private static partial Regex SlugInvalidRegex();

    [GeneratedRegex("-{2,}")]
    private static partial Regex SlugMultiDashRegex();

    private sealed record OAuthStatePayload(Guid ServerId, string Slug, string? CodeVerifier, string? ReturnUrl);
}
