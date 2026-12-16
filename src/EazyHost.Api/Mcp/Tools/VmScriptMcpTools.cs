using System.ComponentModel;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using EazyHost.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace EazyHost.Api.Mcp.Tools;

[McpServerToolType]
public sealed class VmScriptMcpTools
{
    private readonly EazyHostDbContext _db;
    private readonly IVmScriptService _scripts;
    private readonly IMcpUserContext _user;

    public VmScriptMcpTools(EazyHostDbContext db, IVmScriptService scripts, IMcpUserContext user)
    {
        _db = db;
        _scripts = scripts;
        _user = user;
    }

    [McpServerTool(Name = "list_vm_scripts", ReadOnly = true, Idempotent = true)]
    [Description("Lists reusable Linux VM provisioning scripts, their parameters, and supported distro variants.")]
    public async Task<string> ListVmScriptsAsync(
        [Description("For admins, include inactive scripts (default false).")] bool includeInactive = false,
        CancellationToken ct = default)
    {
        _user.RequireAuthenticated();
        var items = await _scripts.GetScriptsAsync(activeOnly: !(includeInactive && _user.IsAdmin), ct);

        return McpJson.Serialize(new
        {
            count = items.Count,
            scripts = items.Select(s => new
            {
                s.Id,
                s.Name,
                s.Slug,
                s.Category,
                s.Description,
                s.TimeoutSeconds,
                PostActionType = s.PostActionType.ToString(),
                s.IsActive,
                Variables = VmScriptService.ParseVariables(s.VariablesJson),
                SupportedDistros = s.Variants.Select(v => v.DistroKey).OrderBy(k => k).ToList()
            })
        });
    }

    [McpServerTool(Name = "list_vm_script_executions", ReadOnly = true, Idempotent = true)]
    [Description("Lists recent SSH provisioning script executions and output logs for a virtual machine.")]
    public async Task<string> ListVmScriptExecutionsAsync(
        [Description("The EazyHost VM GUID.")] Guid vmId,
        [Description("Maximum number of executions to return (1-100, default 20).")] int take = 20,
        CancellationToken ct = default)
    {
        _user.RequireAuthenticated();

        var hasAccess = await _db.VirtualMachines.AnyAsync(v => v.Id == vmId && (
            _user.IsAdmin ||
            v.UserId == _user.UserId ||
            v.Shares.Any(s => s.SharedWithUserId == _user.UserId) ||
            (v.ProjectId != null && v.Project!.Members.Any(m => m.UserId == _user.UserId))), ct);

        if (!hasAccess)
            throw new McpException($"VM '{vmId}' was not found or you do not have access.");

        var executions = await _scripts.GetExecutionsAsync(vmId, Math.Clamp(take, 1, 100), ct);
        return McpJson.Serialize(new
        {
            vmId,
            count = executions.Count,
            executions = executions.Select(e => new
            {
                e.Id,
                e.ScriptId,
                e.ScriptNameSnapshot,
                e.DetectedDistro,
                TriggerSource = e.TriggerSource.ToString(),
                Status = e.Status.ToString(),
                e.TargetHost,
                e.SshPort,
                e.SshUsername,
                e.ExitCode,
                e.ErrorMessage,
                e.OutputLog,
                e.CreatedAt,
                e.StartedAt,
                e.CompletedAt
            })
        });
    }

    [McpServerTool(Name = "run_vm_script", Destructive = true)]
    [Description("Queues an on-demand provisioning script execution on a Linux VM via SSH.")]
    public async Task<string> RunVmScriptAsync(
        [Description("The EazyHost VM GUID.")] Guid vmId,
        [Description("The provisioning script GUID from list_vm_scripts.")] Guid scriptId,
        [Description("Optional SSH username (defaults to VM root username).")] string? sshUsername = null,
        [Description("SSH port (default 22).")] int sshPort = 22,
        [Description("SSH password (provide either sshPassword or sshPrivateKey).")] string? sshPassword = null,
        [Description("SSH private key PEM content (optional alternative to sshPassword).")] string? sshPrivateKey = null,
        [Description("Optional passphrase for the SSH private key.")] string? sshPrivateKeyPassphrase = null,
        [Description("Optional script variable values as key/value pairs.")] Dictionary<string, string>? variables = null,
        CancellationToken ct = default)
    {
        _user.RequireWrite();

        var request = new RunVmScriptRequest
        {
            ScriptId = scriptId,
            SshUsername = sshUsername,
            SshPort = sshPort,
            SshPassword = sshPassword,
            SshPrivateKey = sshPrivateKey,
            SshPrivateKeyPassphrase = sshPrivateKeyPassphrase,
            Variables = variables
        };

        var res = await _scripts.QueueOnDemandExecutionAsync(_user.UserId, vmId, request, _user.IsAdmin, ct);
        if (!res.Success || res.Data == null)
            throw new McpException(res.Error ?? "Failed to queue VM script execution.");

        return McpJson.Serialize(new
        {
            executionId = res.Data.Id,
            vmId,
            scriptId,
            status = res.Data.Status.ToString(),
            message = "Provisioning script execution queued."
        });
    }
}
