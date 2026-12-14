using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace EazyHost.Infrastructure.Services;

public sealed partial class VmScriptService : IVmScriptService
{
    private static readonly string[] SupportedDistros = ["ubuntu", "debian", "almalinux", "rocky", "default"];
    private readonly EazyHostDbContext _db;
    private readonly ISecretProtector _protector;

    public VmScriptService(EazyHostDbContext db, ISecretProtector protector)
    {
        _db = db;
        _protector = protector;
    }

    public Task<List<VmProvisioningScript>> GetScriptsAsync(bool activeOnly = false, CancellationToken ct = default)
    {
        var query = _db.VmProvisioningScripts
            .Include(s => s.Variants)
            .AsQueryable();

        if (activeOnly) query = query.Where(s => s.IsActive);

        return query
            .OrderBy(s => s.SortOrder)
            .ThenBy(s => s.Name)
            .ToListAsync(ct);
    }

    public Task<VmProvisioningScript?> GetScriptAsync(Guid id, CancellationToken ct = default) =>
        _db.VmProvisioningScripts
            .Include(s => s.Variants)
            .FirstOrDefaultAsync(s => s.Id == id, ct);

    public async Task<ServiceResult<VmProvisioningScript>> SaveScriptAsync(SaveVmScriptRequest request, CancellationToken ct = default)
    {
        var name = request.Name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name))
            return ServiceResult<VmProvisioningScript>.Fail("Script name is required.");

        var slug = NormalizeSlug(string.IsNullOrWhiteSpace(request.Slug) ? name : request.Slug);
        if (string.IsNullOrWhiteSpace(slug))
            return ServiceResult<VmProvisioningScript>.Fail("Script slug is required.");

        var hasAnyVariant = request.Variants.Any(kv => !string.IsNullOrWhiteSpace(kv.Value));
        if (!hasAnyVariant)
            return ServiceResult<VmProvisioningScript>.Fail("At least one distro script variant is required.");

        VmProvisioningScript script;
        if (request.Id.HasValue && request.Id.Value != Guid.Empty)
        {
            var existing = await _db.VmProvisioningScripts
                .Include(s => s.Variants)
                .FirstOrDefaultAsync(s => s.Id == request.Id.Value, ct);
            if (existing == null)
                return ServiceResult<VmProvisioningScript>.Fail("Script not found.");

            var slugConflict = await _db.VmProvisioningScripts
                .AnyAsync(s => s.Id != existing.Id && s.Slug == slug, ct);
            if (slugConflict)
                return ServiceResult<VmProvisioningScript>.Fail($"Slug '{slug}' is already in use.");

            script = existing;
        }
        else
        {
            var slugConflict = await _db.VmProvisioningScripts.AnyAsync(s => s.Slug == slug, ct);
            if (slugConflict)
                return ServiceResult<VmProvisioningScript>.Fail($"Slug '{slug}' is already in use.");

            script = new VmProvisioningScript { CreatedAt = DateTime.UtcNow };
            _db.VmProvisioningScripts.Add(script);
        }

        script.Name = name;
        script.Slug = slug;
        script.Category = string.IsNullOrWhiteSpace(request.Category) ? "Runtime" : request.Category.Trim();
        script.Description = request.Description?.Trim() ?? string.Empty;
        script.IconKey = string.IsNullOrWhiteSpace(request.IconKey) ? "terminal" : request.IconKey.Trim();
        script.TimeoutSeconds = Math.Clamp(request.TimeoutSeconds <= 0 ? 600 : request.TimeoutSeconds, 30, 3600);
        script.PostActionType = request.PostActionType;
        script.IsActive = request.IsActive;
        script.SortOrder = request.SortOrder;
        script.UpdatedAt = DateTime.UtcNow;

        var cleanVars = (request.Variables ?? new())
            .Where(v => !string.IsNullOrWhiteSpace(v.Key))
            .Select(v => new VmScriptVariableDefinition
            {
                Key = v.Key.Trim().ToUpperInvariant(),
                Label = string.IsNullOrWhiteSpace(v.Label) ? v.Key.Trim() : v.Label.Trim(),
                Description = v.Description?.Trim(),
                DefaultValue = v.DefaultValue ?? string.Empty,
                IsSecret = v.IsSecret
            })
            .GroupBy(v => v.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();
        script.VariablesJson = JsonSerializer.Serialize(cleanVars);

        SyncVariants(script, request.Variants);
        await _db.SaveChangesAsync(ct);
        return ServiceResult<VmProvisioningScript>.Ok(script);
    }

    public async Task<ServiceResult> ToggleScriptAsync(Guid id, CancellationToken ct = default)
    {
        var script = await _db.VmProvisioningScripts.FirstOrDefaultAsync(s => s.Id == id, ct);
        if (script == null) return ServiceResult.Fail("Script not found.");
        script.IsActive = !script.IsActive;
        script.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> DeleteScriptAsync(Guid id, CancellationToken ct = default)
    {
        var script = await _db.VmProvisioningScripts.FirstOrDefaultAsync(s => s.Id == id, ct);
        if (script == null) return ServiceResult.Fail("Script not found.");
        _db.VmProvisioningScripts.Remove(script);
        await _db.SaveChangesAsync(ct);
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> ResetSystemScriptAsync(Guid id, CancellationToken ct = default)
    {
        var script = await _db.VmProvisioningScripts
            .Include(s => s.Variants)
            .FirstOrDefaultAsync(s => s.Id == id, ct);
        if (script == null) return ServiceResult.Fail("Script not found.");

        var builtIn = VmProvisioningScriptSeeder.GetBuiltInDefinitions()
            .FirstOrDefault(d => d.Slug.Equals(script.Slug, StringComparison.OrdinalIgnoreCase));
        if (builtIn == null)
            return ServiceResult.Fail("This script is not a built-in system script.");

        script.Name = builtIn.Name;
        script.Category = builtIn.Category;
        script.Description = builtIn.Description;
        script.IconKey = builtIn.IconKey;
        script.TimeoutSeconds = builtIn.TimeoutSeconds;
        script.PostActionType = builtIn.PostActionType;
        script.VariablesJson = JsonSerializer.Serialize(builtIn.Variables);
        script.UpdatedAt = DateTime.UtcNow;

        SyncVariants(script, builtIn.Variants);
        await _db.SaveChangesAsync(ct);
        return ServiceResult.Ok();
    }

    public Task<List<VmScriptExecution>> GetExecutionsAsync(Guid vmId, int take = 30, CancellationToken ct = default) =>
        _db.VmScriptExecutions
            .Where(e => e.VirtualMachineId == vmId)
            .OrderByDescending(e => e.CreatedAt)
            .Take(take)
            .ToListAsync(ct);

    public async Task<ServiceResult<VmScriptExecution>> QueueOnDemandExecutionAsync(
        string userId,
        Guid vmId,
        RunVmScriptRequest request,
        bool isAdmin = false,
        CancellationToken ct = default)
    {
        var vm = await _db.VirtualMachines
            .Include(v => v.AssignedIp)
            .Include(v => v.OsTemplate)
            .Include(v => v.Shares)
            .Include(v => v.Project).ThenInclude(p => p!.Members)
            .FirstOrDefaultAsync(v => v.Id == vmId && v.Status != VmStatus.Deleted, ct);
        if (vm == null) return ServiceResult<VmScriptExecution>.Fail("Virtual machine not found.");

        if (!CanRunScriptsOnVm(vm, userId, isAdmin))
            return ServiceResult<VmScriptExecution>.Fail("Only the VM owner, Co-Admin, Project Admin, or System Admin can run scripts on this VM.");

        if (IsWindowsTemplate(vm.OsTemplate?.Name))
            return ServiceResult<VmScriptExecution>.Fail("Linux provisioning scripts cannot run on Windows VMs.");

        if (vm.Status != VmStatus.Running)
            return ServiceResult<VmScriptExecution>.Fail("Virtual machine must be Running to execute SSH scripts.");

        var targetHost = vm.AssignedIp?.Address;
        if (string.IsNullOrWhiteSpace(targetHost))
            return ServiceResult<VmScriptExecution>.Fail("This VM has no assigned IP address for SSH.");

        if (string.IsNullOrWhiteSpace(request.SshPassword) && string.IsNullOrWhiteSpace(request.SshPrivateKey))
            return ServiceResult<VmScriptExecution>.Fail("Provide an SSH password or private key to authenticate.");

        var script = await _db.VmProvisioningScripts
            .Include(s => s.Variants)
            .FirstOrDefaultAsync(s => s.Id == request.ScriptId && s.IsActive, ct);
        if (script == null)
            return ServiceResult<VmScriptExecution>.Fail("Selected provisioning script was not found or is disabled.");

        var execution = BuildExecution(
            vm,
            script,
            VmScriptTriggerSource.OnDemand,
            userId,
            targetHost,
            request.SshPort is > 0 and <= 65535 ? request.SshPort : 22,
            string.IsNullOrWhiteSpace(request.SshUsername) ? vm.RootUsername : request.SshUsername.Trim(),
            request.SshPassword,
            request.SshPrivateKey,
            request.SshPrivateKeyPassphrase,
            request.Variables);

        _db.VmScriptExecutions.Add(execution);
        await _db.SaveChangesAsync(ct);
        return ServiceResult<VmScriptExecution>.Ok(execution);
    }

    public async Task QueueDeployExecutionsAsync(
        VirtualMachine vm,
        string triggeredByUserId,
        string rootPassword,
        List<VmDeployScriptSelection> selections,
        CancellationToken ct = default)
    {
        if (selections == null || selections.Count == 0) return;
        if (IsWindowsTemplate(vm.OsTemplate?.Name)) return;

        var targetHost = vm.AssignedIp?.Address;
        if (string.IsNullOrWhiteSpace(targetHost) || string.IsNullOrWhiteSpace(rootPassword)) return;

        var ids = selections.Select(s => s.ScriptId).Distinct().ToList();
        var scripts = await _db.VmProvisioningScripts
            .Include(s => s.Variants)
            .Where(s => ids.Contains(s.Id) && s.IsActive)
            .ToDictionaryAsync(s => s.Id, ct);

        foreach (var sel in selections)
        {
            if (!scripts.TryGetValue(sel.ScriptId, out var script)) continue;
            var execution = BuildExecution(
                vm,
                script,
                VmScriptTriggerSource.Deploy,
                triggeredByUserId,
                targetHost,
                22,
                vm.RootUsername,
                rootPassword,
                null,
                null,
                sel.Variables);
            _db.VmScriptExecutions.Add(execution);
        }

        await _db.SaveChangesAsync(ct);
    }

    private VmScriptExecution BuildExecution(
        VirtualMachine vm,
        VmProvisioningScript script,
        VmScriptTriggerSource source,
        string triggeredByUserId,
        string targetHost,
        int sshPort,
        string sshUsername,
        string? password,
        string? privateKey,
        string? privateKeyPassphrase,
        Dictionary<string, string>? overrides)
    {
        var defs = ParseVariables(script.VariablesJson);
        var publicVars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var secretVars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var def in defs)
        {
            var val = overrides != null && overrides.TryGetValue(def.Key, out var supplied) && !string.IsNullOrWhiteSpace(supplied)
                ? supplied.Trim()
                : def.DefaultValue ?? string.Empty;

            if (def.IsSecret && string.IsNullOrWhiteSpace(val) && def.Key.Equals("DOCKER_AGENT_API_KEY", StringComparison.OrdinalIgnoreCase))
                val = GenerateApiKey();

            if (def.IsSecret)
                secretVars[def.Key] = val;
            else
                publicVars[def.Key] = val;
        }

        var creds = new SshExecutionCredentials
        {
            Password = password,
            PrivateKey = privateKey,
            PrivateKeyPassphrase = privateKeyPassphrase,
            SecretVariables = secretVars.Count > 0 ? secretVars : null
        };

        return new VmScriptExecution
        {
            VirtualMachineId = vm.Id,
            ScriptId = script.Id,
            ScriptNameSnapshot = script.Name,
            TriggerSource = source,
            Status = VmScriptExecutionStatus.Queued,
            TargetHost = targetHost,
            SshPort = sshPort,
            SshUsername = sshUsername,
            EncryptedCredentialsJson = _protector.Protect(JsonSerializer.Serialize(creds)),
            VariablesJson = JsonSerializer.Serialize(publicVars),
            TriggeredByUserId = triggeredByUserId,
            CreatedAt = DateTime.UtcNow
        };
    }

    private void SyncVariants(VmProvisioningScript script, Dictionary<string, string> variants)
    {
        var normalized = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, body) in variants)
        {
            var distro = key.Trim().ToLowerInvariant();
            if (!SupportedDistros.Contains(distro)) continue;
            if (!string.IsNullOrWhiteSpace(body))
                normalized[distro] = body.Replace("\r\n", "\n");
        }

        foreach (var existing in script.Variants.ToList())
        {
            if (normalized.TryGetValue(existing.DistroKey, out var body))
            {
                existing.ScriptBody = body;
                existing.UpdatedAt = DateTime.UtcNow;
                normalized.Remove(existing.DistroKey);
            }
            else
            {
                _db.VmProvisioningScriptVariants.Remove(existing);
            }
        }

        foreach (var (distro, body) in normalized)
        {
            script.Variants.Add(new VmProvisioningScriptVariant
            {
                DistroKey = distro,
                ScriptBody = body,
                UpdatedAt = DateTime.UtcNow
            });
        }
    }

    private static bool CanRunScriptsOnVm(VirtualMachine vm, string userId, bool isAdmin)
    {
        if (isAdmin || vm.UserId == userId) return true;
        var projectRole = vm.Project?.Members.FirstOrDefault(m => m.UserId == userId)?.Role;
        if (projectRole is ProjectRole.Owner or ProjectRole.Admin) return true;
        return vm.Shares.Any(s => s.SharedWithUserId == userId && s.Permission == VmSharePermission.CoAdmin);
    }

    public static bool IsWindowsTemplate(string? osName) =>
        (osName ?? string.Empty).Contains("windows", StringComparison.OrdinalIgnoreCase);

    public static List<VmScriptVariableDefinition> ParseVariables(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new();
        try
        {
            return JsonSerializer.Deserialize<List<VmScriptVariableDefinition>>(json) ?? new();
        }
        catch
        {
            return new();
        }
    }

    private static string GenerateApiKey()
    {
        var bytes = RandomNumberGenerator.GetBytes(24);
        return Convert.ToBase64String(bytes).Replace("+", "-").Replace("/", "_").TrimEnd('=');
    }

    private static string NormalizeSlug(string input)
    {
        var lower = input.Trim().ToLowerInvariant();
        lower = SlugInvalidCharsRegex().Replace(lower, "-");
        return lower.Trim('-');
    }

    [GeneratedRegex(@"[^a-z0-9\-]+")]
    private static partial Regex SlugInvalidCharsRegex();
}
