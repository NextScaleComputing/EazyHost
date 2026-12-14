using System.Text.Json;
using System.Text.RegularExpressions;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using EazyHost.Infrastructure.Data;
using EazyHost.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace EazyHost.Infrastructure.Workers;

public sealed partial class VmScriptWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<VmScriptWorker> _logger;

    public VmScriptWorker(IServiceScopeFactory scopeFactory, ILogger<VmScriptWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("EazyHost VmScriptWorker started.");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessNextExecutionAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error in VmScriptWorker loop.");
            }

            await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
        }
    }

    private async Task ProcessNextExecutionAsync(CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<EazyHostDbContext>();
        var ssh = scope.ServiceProvider.GetRequiredService<ISshScriptRunner>();
        var protector = scope.ServiceProvider.GetRequiredService<ISecretProtector>();

        var execution = await db.VmScriptExecutions
            .Include(e => e.VirtualMachine).ThenInclude(v => v.ProxmoxNode)
            .Include(e => e.VirtualMachine).ThenInclude(v => v.OsTemplate)
            .Include(e => e.VirtualMachine).ThenInclude(v => v.AssignedIp)
            .Include(e => e.Script).ThenInclude(s => s!.Variants)
            .Where(e => e.Status == VmScriptExecutionStatus.Queued &&
                        (e.VirtualMachine.Status == VmStatus.Running ||
                         e.VirtualMachine.Status == VmStatus.Error ||
                         e.VirtualMachine.Status == VmStatus.Deleted))
            .OrderBy(e => e.CreatedAt)
            .FirstOrDefaultAsync(ct);

        if (execution == null) return;

        if (execution.VirtualMachine.Status is VmStatus.Error or VmStatus.Deleted)
        {
            execution.Status = VmScriptExecutionStatus.Failed;
            execution.ErrorMessage = $"Skipped because VM status is {execution.VirtualMachine.Status}.";
            execution.EncryptedCredentialsJson = null;
            execution.CompletedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            return;
        }

        execution.Status = VmScriptExecutionStatus.WaitingForSsh;
        execution.StartedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        try
        {
            var creds = DecryptCredentials(protector, execution.EncryptedCredentialsJson);
            if (creds == null)
                throw new InvalidOperationException("SSH credentials could not be decrypted.");

            if (execution.Script == null)
                throw new InvalidOperationException("Referenced provisioning script no longer exists.");

            var maxWait = execution.TriggerSource == VmScriptTriggerSource.Deploy
                ? TimeSpan.FromMinutes(5)
                : TimeSpan.FromSeconds(45);

            var ready = await ssh.WaitForSshReadyAsync(execution.TargetHost, execution.SshPort, execution.SshUsername, creds, maxWait, ct);
            if (!ready)
                throw new TimeoutException($"Timed out waiting for SSH on {execution.TargetHost}:{execution.SshPort}.");

            var detected = await ssh.DetectDistroAsync(execution.TargetHost, execution.SshPort, execution.SshUsername, creds, ct);
            var templateHint = DetectTemplateDistro(execution.VirtualMachine.OsTemplate?.Name);
            var (chosenDistro, scriptBody) = SelectVariant(execution.Script.Variants, detected, templateHint);

            execution.DetectedDistro = detected ?? chosenDistro;
            execution.Status = VmScriptExecutionStatus.Running;
            await db.SaveChangesAsync(ct);

            var variables = MergeVariables(execution, creds);
            var rendered = RenderTemplate(scriptBody, variables);

            var result = await ssh.ExecuteScriptAsync(
                execution.TargetHost,
                execution.SshPort,
                execution.SshUsername,
                creds,
                rendered,
                execution.Script.TimeoutSeconds,
                ct);

            execution.ExitCode = result.ExitCode;
            execution.OutputLog = RedactSecrets(result.OutputLog, creds);

            if (result.Success)
            {
                if (execution.Script.PostActionType == VmScriptPostActionType.RegisterDockerHost)
                {
                    var note = await RegisterDockerHostNodeAsync(db, execution.VirtualMachine, execution.TargetHost, variables, ct);
                    execution.OutputLog = string.IsNullOrWhiteSpace(execution.OutputLog)
                        ? note
                        : $"{execution.OutputLog}\n\n{note}";
                }

                execution.Status = VmScriptExecutionStatus.Completed;
                execution.ErrorMessage = null;
            }
            else
            {
                execution.Status = VmScriptExecutionStatus.Failed;
                execution.ErrorMessage = result.ErrorMessage ?? $"Script failed with exit code {result.ExitCode}.";
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "VmScriptExecution {ExecutionId} failed for VM {VmId}", execution.Id, execution.VirtualMachineId);
            execution.Status = VmScriptExecutionStatus.Failed;
            execution.ErrorMessage = ex.Message;
            if (string.IsNullOrWhiteSpace(execution.OutputLog))
                execution.OutputLog = ex.Message;
        }
        finally
        {
            execution.EncryptedCredentialsJson = null;
            execution.CompletedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
        }
    }

    private static async Task<string> RegisterDockerHostNodeAsync(
        EazyHostDbContext db,
        VirtualMachine vm,
        string targetHost,
        Dictionary<string, string> variables,
        CancellationToken ct)
    {
        var port = variables.TryGetValue("DOCKER_AGENT_PORT", out var pStr) && int.TryParse(pStr, out var parsed) ? parsed : 8543;
        var apiKey = variables.TryGetValue("DOCKER_AGENT_API_KEY", out var key) ? key : string.Empty;
        var stacksPath = variables.TryGetValue("DOCKER_STACKS_PATH", out var sp) && !string.IsNullOrWhiteSpace(sp) ? sp : "/opt/eazyhost/stacks";
        var agentUrl = $"http://{targetHost}:{port}";

        var existing = await db.ProxmoxNodes.FirstOrDefaultAsync(n =>
            n.HypervisorType == HypervisorType.DockerHost && n.Host == targetHost, ct);

        if (existing == null)
        {
            var node = new ProxmoxNode
            {
                ProxmoxClusterId = vm.ProxmoxNode.ProxmoxClusterId,
                HypervisorType = HypervisorType.DockerHost,
                Name = $"{vm.Hostname} (Docker)",
                Host = targetHost,
                Port = port,
                NodeName = vm.Hostname.Length > 64 ? vm.Hostname[..64] : vm.Hostname,
                ApiTokenSecret = apiKey,
                DockerAgentUrl = agentUrl,
                DockerStacksPath = stacksPath,
                DockerPortRangeStart = 10000,
                DockerPortRangeEnd = 19999,
                DockerProxyNetwork = "proxy",
                IgnoreSslErrors = true,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };
            db.ProxmoxNodes.Add(node);
            await db.SaveChangesAsync(ct);
            return $"[EazyHost] Registered Docker Host node '{node.Name}' ({agentUrl}).";
        }

        existing.Port = port;
        existing.DockerAgentUrl = agentUrl;
        existing.DockerStacksPath = stacksPath;
        if (!string.IsNullOrWhiteSpace(apiKey)) existing.ApiTokenSecret = apiKey;
        existing.IsActive = true;
        await db.SaveChangesAsync(ct);
        return $"[EazyHost] Updated existing Docker Host node '{existing.Name}' ({agentUrl}).";
    }

    private static SshExecutionCredentials? DecryptCredentials(ISecretProtector protector, string? encrypted)
    {
        if (string.IsNullOrWhiteSpace(encrypted)) return null;
        var raw = protector.Unprotect(encrypted);
        if (string.IsNullOrWhiteSpace(raw)) return null;
        return JsonSerializer.Deserialize<SshExecutionCredentials>(raw);
    }

    private static Dictionary<string, string> MergeVariables(VmScriptExecution execution, SshExecutionCredentials creds)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["SSH_USER"] = execution.SshUsername,
            ["VM_HOSTNAME"] = execution.VirtualMachine.Hostname,
            ["VM_IP"] = execution.TargetHost
        };

        if (!string.IsNullOrWhiteSpace(execution.VariablesJson))
        {
            var pub = JsonSerializer.Deserialize<Dictionary<string, string>>(execution.VariablesJson);
            if (pub != null)
                foreach (var (k, v) in pub) map[k] = v;
        }

        if (creds.SecretVariables != null)
            foreach (var (k, v) in creds.SecretVariables) map[k] = v;

        return map;
    }

    private static string RenderTemplate(string template, Dictionary<string, string> variables) =>
        TokenRegex().Replace(template, m =>
        {
            var key = m.Groups[1].Value;
            return variables.TryGetValue(key, out var val) ? val : m.Value;
        });

    private static string RedactSecrets(string log, SshExecutionCredentials creds)
    {
        if (string.IsNullOrEmpty(log)) return string.Empty;
        var output = log;
        if (!string.IsNullOrEmpty(creds.Password))
            output = output.Replace(creds.Password, "***REDACTED***", StringComparison.Ordinal);
        if (creds.SecretVariables != null)
        {
            foreach (var secret in creds.SecretVariables.Values.Where(v => !string.IsNullOrEmpty(v) && v.Length >= 6))
                output = output.Replace(secret, "***REDACTED***", StringComparison.Ordinal);
        }
        return output;
    }

    private static (string Distro, string Body) SelectVariant(
        ICollection<VmProvisioningScriptVariant> variants,
        string? detected,
        string? templateHint)
    {
        VmProvisioningScriptVariant? pick = null;
        if (!string.IsNullOrWhiteSpace(detected))
            pick = variants.FirstOrDefault(v => v.DistroKey.Equals(detected, StringComparison.OrdinalIgnoreCase));
        if (pick == null && !string.IsNullOrWhiteSpace(templateHint))
            pick = variants.FirstOrDefault(v => v.DistroKey.Equals(templateHint, StringComparison.OrdinalIgnoreCase));
        pick ??= variants.FirstOrDefault(v => v.DistroKey.Equals("default", StringComparison.OrdinalIgnoreCase));
        pick ??= variants.FirstOrDefault();

        if (pick == null)
            throw new InvalidOperationException("No executable script variant is configured for this script.");

        return (pick.DistroKey, pick.ScriptBody);
    }

    private static string? DetectTemplateDistro(string? osName)
    {
        var n = (osName ?? string.Empty).ToLowerInvariant();
        if (n.Contains("ubuntu")) return "ubuntu";
        if (n.Contains("debian")) return "debian";
        if (n.Contains("alma")) return "almalinux";
        if (n.Contains("rocky")) return "rocky";
        return null;
    }

    [GeneratedRegex(@"\{\{([A-Za-z0-9_]+)\}\}")]
    private static partial Regex TokenRegex();
}
