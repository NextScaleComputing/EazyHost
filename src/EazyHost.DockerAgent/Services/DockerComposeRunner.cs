using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using EazyHost.Core.Models;

namespace EazyHost.DockerAgent.Services;

public sealed partial class DockerComposeRunner
{
    private readonly string _defaultStacksBasePath;
    private readonly TimeSpan _commandTimeout;
    private readonly ILogger<DockerComposeRunner> _logger;

    [GeneratedRegex("^[a-z0-9][a-z0-9_-]{0,62}$", RegexOptions.Compiled)]
    private static partial Regex ValidSlugRegex();

    [GeneratedRegex(@"(?:(?:\d{1,3}\.){3}\d{1,3}|\[::\]|::|0\.0\.0\.0):(\d+)->", RegexOptions.Compiled)]
    private static partial Regex HostPortRegex();

    public DockerComposeRunner(IConfiguration config, ILogger<DockerComposeRunner> logger)
    {
        _defaultStacksBasePath = config["DockerAgent:StacksBasePath"] ?? "/opt/eazyhost/stacks";
        var timeoutSec = config.GetValue("DockerAgent:CommandTimeoutSeconds", 300);
        _commandTimeout = TimeSpan.FromSeconds(Math.Clamp(timeoutSec, 30, 1800));
        _logger = logger;
    }

    public async Task<DockerAgentHostStatus> GetHostStatusAsync(CancellationToken ct = default)
    {
        var status = new DockerAgentHostStatus { StacksBasePath = _defaultStacksBasePath };
        var infoRes = await RunProcessAsync("docker", ["info", "--format", "{{json .}}"], null, null, null, ct);
        if (infoRes.ExitCode != 0)
        {
            status.IsOnline = false;
            status.ErrorMessage = string.IsNullOrWhiteSpace(infoRes.Stderr) ? infoRes.Stdout : infoRes.Stderr;
            return status;
        }

        PopulateDockerInfo(status, infoRes.Stdout);
        var composeRes = await RunProcessAsync("docker", ["compose", "version", "--short"], null, null, null, ct);
        status.ComposeVersion = composeRes.ExitCode == 0 ? composeRes.Stdout.Trim() : "unknown";
        status.BoundPorts = await GetAllBoundPortsAsync(ct);
        status.DiskFreeBytes = GetDiskFreeBytes(_defaultStacksBasePath);
        status.IsOnline = true;
        return status;
    }

    public async Task<List<DockerAgentStackInfo>> ListStacksAsync(CancellationToken ct = default)
    {
        var basePath = ResolveBasePath(null);
        if (!Directory.Exists(basePath)) return new List<DockerAgentStackInfo>();

        var result = new List<DockerAgentStackInfo>();
        foreach (var dir in Directory.EnumerateDirectories(basePath))
        {
            var slug = Path.GetFileName(dir);
            if (!ValidSlugRegex().IsMatch(slug) || !File.Exists(Path.Combine(dir, "docker-compose.yml")))
                continue;

            var info = await GetStackAsync(slug, basePath, ct);
            if (info != null) result.Add(info);
        }

        return result.OrderBy(s => s.Slug).ToList();
    }

    public async Task<DockerAgentStackInfo?> GetStackAsync(string slug, string? stacksBasePath = null, CancellationToken ct = default)
    {
        var stackDir = ResolveStackDirectory(slug, stacksBasePath);
        var composeFile = Path.Combine(stackDir, "docker-compose.yml");
        if (!File.Exists(composeFile)) return null;

        var ps = await RunProcessAsync("docker", ["compose", "-p", slug, "-f", composeFile, "ps", "--all", "--format", "json"], stackDir, null, null, ct);
        var containers = ps.ExitCode == 0 ? ParseComposeContainers(ps.Stdout) : new List<DockerAgentContainerInfo>();
        return BuildStackInfo(slug, containers);
    }

    public async Task<DockerAgentCommandResult> DeployStackAsync(DockerAgentDeployRequest req, CancellationToken ct = default)
    {
        var stackDir = ResolveStackDirectory(req.StackSlug, req.StacksBasePath);
        Directory.CreateDirectory(stackDir);
        Directory.CreateDirectory(Path.Combine(stackDir, "data"));

        var composeFile = Path.Combine(stackDir, "docker-compose.yml");
        var envFile = Path.Combine(stackDir, ".env");
        await File.WriteAllTextAsync(composeFile, req.ComposeYaml, new UTF8Encoding(false), ct);
        await WriteEnvFileAsync(envFile, req.EnvVars, req.ExtraEnvRaw, stackDir, ct);

        return await WithEphemeralRegistriesAsync(req.Registries, async dockerConfigDir =>
        {
            var log = new StringBuilder();
            if (req.PullImages)
            {
                var pullRes = await RunProcessAsync("docker", ["compose", "-p", req.StackSlug, "-f", composeFile, "pull"], stackDir, dockerConfigDir, null, ct);
                AppendOutput(log, "docker compose pull", pullRes);
                if (pullRes.ExitCode != 0)
                    return FailResult(pullRes.ExitCode, log.ToString(), pullRes.Stderr);
            }

            var upRes = await RunProcessAsync("docker", ["compose", "-p", req.StackSlug, "-f", composeFile, "up", "-d", "--remove-orphans"], stackDir, dockerConfigDir, null, ct);
            AppendOutput(log, "docker compose up -d", upRes);
            var stack = await GetStackAsync(req.StackSlug, req.StacksBasePath, ct);

            return new DockerAgentCommandResult
            {
                Success = upRes.ExitCode == 0,
                ExitCode = upRes.ExitCode,
                Output = log.ToString().Trim(),
                ErrorMessage = upRes.ExitCode == 0 ? null : upRes.Stderr.Trim(),
                Stack = stack
            };
        }, ct);
    }

    public async Task<DockerAgentCommandResult> ExecuteActionAsync(string slug, DockerAgentStackActionRequest req, CancellationToken ct = default)
    {
        var stackDir = ResolveStackDirectory(slug, req.StacksBasePath);
        var composeFile = Path.Combine(stackDir, "docker-compose.yml");
        if (!File.Exists(composeFile))
            return FailResult(1, string.Empty, $"Compose file not found for stack '{slug}'.");

        var action = (req.Action ?? "restart").Trim().ToLowerInvariant();
        return await WithEphemeralRegistriesAsync(req.Registries, async dockerConfigDir =>
        {
            var log = new StringBuilder();
            ProcessResult res;
            switch (action)
            {
                case "start":
                    res = await RunProcessAsync("docker", ["compose", "-p", slug, "-f", composeFile, "start"], stackDir, dockerConfigDir, null, ct);
                    AppendOutput(log, "docker compose start", res);
                    break;
                case "stop":
                    res = await RunProcessAsync("docker", ["compose", "-p", slug, "-f", composeFile, "stop"], stackDir, dockerConfigDir, null, ct);
                    AppendOutput(log, "docker compose stop", res);
                    break;
                case "restart":
                    res = await RunProcessAsync("docker", ["compose", "-p", slug, "-f", composeFile, "restart"], stackDir, dockerConfigDir, null, ct);
                    AppendOutput(log, "docker compose restart", res);
                    break;
                case "pull-redeploy":
                case "upgrade":
                    var pullRes = await RunProcessAsync("docker", ["compose", "-p", slug, "-f", composeFile, "pull"], stackDir, dockerConfigDir, null, ct);
                    AppendOutput(log, "docker compose pull", pullRes);
                    if (pullRes.ExitCode != 0)
                        return FailResult(pullRes.ExitCode, log.ToString(), pullRes.Stderr);
                    res = await RunProcessAsync("docker", ["compose", "-p", slug, "-f", composeFile, "up", "-d", "--remove-orphans"], stackDir, dockerConfigDir, null, ct);
                    AppendOutput(log, "docker compose up -d", res);
                    break;
                default:
                    throw new ArgumentException($"Unsupported stack action '{action}'.");
            }

            var stack = await GetStackAsync(slug, req.StacksBasePath, ct);
            return new DockerAgentCommandResult
            {
                Success = res.ExitCode == 0,
                ExitCode = res.ExitCode,
                Output = log.ToString().Trim(),
                ErrorMessage = res.ExitCode == 0 ? null : res.Stderr.Trim(),
                Stack = stack
            };
        }, ct);
    }

    public async Task<DockerAgentLogsResponse> GetLogsAsync(string slug, string? service, int tail, string? stacksBasePath, CancellationToken ct = default)
    {
        var stackDir = ResolveStackDirectory(slug, stacksBasePath);
        var composeFile = Path.Combine(stackDir, "docker-compose.yml");
        if (!File.Exists(composeFile))
            return new DockerAgentLogsResponse { Slug = slug, Service = service, Logs = $"Stack '{slug}' compose file not found." };

        var args = new List<string> { "compose", "-p", slug, "-f", composeFile, "logs", "--no-color", "--tail", Math.Clamp(tail, 10, 2000).ToString() };
        if (!string.IsNullOrWhiteSpace(service)) args.Add(service.Trim());

        var res = await RunProcessAsync("docker", args, stackDir, null, null, ct);
        var combined = string.IsNullOrWhiteSpace(res.Stderr) ? res.Stdout : $"{res.Stdout}\n{res.Stderr}".Trim();
        return new DockerAgentLogsResponse { Slug = slug, Service = service, Logs = combined };
    }

    public async Task<DockerAgentCommandResult> DeleteStackAsync(string slug, bool removeVolumes, string? stacksBasePath, CancellationToken ct = default)
    {
        var stackDir = ResolveStackDirectory(slug, stacksBasePath);
        var composeFile = Path.Combine(stackDir, "docker-compose.yml");
        var log = new StringBuilder();

        if (File.Exists(composeFile))
        {
            var args = new List<string> { "compose", "-p", slug, "-f", composeFile, "down", "--remove-orphans" };
            if (removeVolumes) args.Add("-v");

            var downRes = await RunProcessAsync("docker", args, stackDir, null, null, ct);
            AppendOutput(log, "docker compose down", downRes);
            if (downRes.ExitCode != 0)
                return FailResult(downRes.ExitCode, log.ToString(), downRes.Stderr);
        }

        if (Directory.Exists(stackDir))
        {
            try
            {
                if (removeVolumes)
                {
                    Directory.Delete(stackDir, recursive: true);
                }
                else
                {
                    if (File.Exists(composeFile)) File.Delete(composeFile);
                    var envFile = Path.Combine(stackDir, ".env");
                    if (File.Exists(envFile)) File.Delete(envFile);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not clean up stack directory {Dir}", stackDir);
            }
        }

        return new DockerAgentCommandResult { Success = true, ExitCode = 0, Output = log.ToString().Trim() };
    }

    private string ResolveBasePath(string? overridePath) =>
        string.IsNullOrWhiteSpace(overridePath) ? _defaultStacksBasePath : overridePath.Trim();

    private string ResolveStackDirectory(string slug, string? stacksBasePath)
    {
        if (string.IsNullOrWhiteSpace(slug) || !ValidSlugRegex().IsMatch(slug))
            throw new ArgumentException($"Invalid stack slug '{slug}'. Use lowercase alphanumeric, '-' or '_'.");

        var baseFull = Path.GetFullPath(ResolveBasePath(stacksBasePath));
        var targetFull = Path.GetFullPath(Path.Combine(baseFull, slug));
        if (!targetFull.StartsWith(baseFull, StringComparison.Ordinal))
            throw new ArgumentException("Stack path escapes base stacks directory.");

        return targetFull;
    }

    private static async Task WriteEnvFileAsync(string envFile, Dictionary<string, string> envVars, string? extraEnvRaw, string stackDir, CancellationToken ct)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"STACK_DATA_DIR={Path.Combine(stackDir, "data")}");

        foreach (var kv in envVars.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(kv.Key)) continue;
            var cleanVal = (kv.Value ?? string.Empty).Replace("\r", string.Empty).Replace("\n", "\\n");
            sb.AppendLine($"{kv.Key.Trim()}={cleanVal}");
        }

        if (!string.IsNullOrWhiteSpace(extraEnvRaw))
        {
            sb.AppendLine("# Extra overrides");
            sb.AppendLine(extraEnvRaw.Replace("\r\n", "\n").TrimEnd());
        }

        await File.WriteAllTextAsync(envFile, sb.ToString(), new UTF8Encoding(false), ct);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(envFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    private async Task<DockerAgentCommandResult> WithEphemeralRegistriesAsync(
        List<DockerAgentRegistryAuth>? registries,
        Func<string?, Task<DockerAgentCommandResult>> action,
        CancellationToken ct)
    {
        if (registries is null || registries.Count == 0)
            return await action(null);

        var tempConfigDir = Path.Combine(Path.GetTempPath(), $"eazyhost-docker-cfg-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempConfigDir);
        try
        {
            foreach (var reg in registries)
            {
                if (string.IsNullOrWhiteSpace(reg.ServerUrl) || string.IsNullOrWhiteSpace(reg.Username))
                    continue;

                var loginRes = await RunProcessAsync(
                    "docker",
                    ["login", reg.ServerUrl.Trim(), "-u", reg.Username.Trim(), "--password-stdin"],
                    null, tempConfigDir, reg.Password ?? string.Empty, ct);

                if (loginRes.ExitCode != 0)
                    return FailResult(loginRes.ExitCode, loginRes.Stdout, $"Registry login failed for {reg.ServerUrl}: {loginRes.Stderr}");
            }

            return await action(tempConfigDir);
        }
        finally
        {
            try { Directory.Delete(tempConfigDir, recursive: true); } catch { }
        }
    }

    private async Task<List<int>> GetAllBoundPortsAsync(CancellationToken ct)
    {
        var ps = await RunProcessAsync("docker", ["ps", "--format", "{{.Ports}}"], null, null, null, ct);
        var ports = new HashSet<int>();
        if (ps.ExitCode != 0) return new List<int>();

        foreach (Match match in HostPortRegex().Matches(ps.Stdout))
        {
            if (int.TryParse(match.Groups[1].Value, out var port))
                ports.Add(port);
        }

        return ports.OrderBy(p => p).ToList();
    }

    private static List<DockerAgentContainerInfo> ParseComposeContainers(string rawJson)
    {
        var list = new List<DockerAgentContainerInfo>();
        if (string.IsNullOrWhiteSpace(rawJson)) return list;

        var trimmed = rawJson.Trim();
        if (trimmed.StartsWith('['))
        {
            using var doc = JsonDocument.Parse(trimmed);
            foreach (var el in doc.RootElement.EnumerateArray())
                list.Add(MapContainerElement(el));
            return list;
        }

        foreach (var line in trimmed.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!line.StartsWith('{')) continue;
            using var doc = JsonDocument.Parse(line);
            list.Add(MapContainerElement(doc.RootElement));
        }

        return list;
    }

    private static DockerAgentContainerInfo MapContainerElement(JsonElement el) => new()
    {
        Id = ReadStr(el, "ID"),
        Name = ReadStr(el, "Name"),
        Service = ReadStr(el, "Service"),
        Image = ReadStr(el, "Image"),
        State = ReadStr(el, "State"),
        Health = ReadStr(el, "Health"),
        Status = ReadStr(el, "Status"),
        Ports = ReadStr(el, "Ports")
    };

    private static DockerAgentStackInfo BuildStackInfo(string slug, List<DockerAgentContainerInfo> containers)
    {
        var running = containers.Count(c => string.Equals(c.State, "running", StringComparison.OrdinalIgnoreCase));
        var boundPorts = new HashSet<int>();
        foreach (var c in containers)
        {
            foreach (Match m in HostPortRegex().Matches(c.Ports))
            {
                if (int.TryParse(m.Groups[1].Value, out var p)) boundPorts.Add(p);
            }
        }

        var status = containers.Count == 0
            ? "Stopped"
            : running == containers.Count ? "Running"
            : running > 0 ? "Partial" : "Stopped";

        return new DockerAgentStackInfo
        {
            Slug = slug,
            Status = status,
            RunningContainers = running,
            TotalContainers = containers.Count,
            BoundPorts = boundPorts.OrderBy(p => p).ToList(),
            Containers = containers
        };
    }

    private static void PopulateDockerInfo(DockerAgentHostStatus status, string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            status.DockerVersion = ReadStr(root, "ServerVersion");
            status.OperatingSystem = ReadStr(root, "OperatingSystem");
            status.Architecture = ReadStr(root, "Architecture");
            status.CpuCores = root.TryGetProperty("NCPU", out var c) && c.TryGetInt32(out var n) ? n : 0;
            status.MemoryTotalBytes = root.TryGetProperty("MemTotal", out var m) && m.TryGetInt64(out var mem) ? mem : 0;
        }
        catch { }
    }

    private static long GetDiskFreeBytes(string path)
    {
        try
        {
            var target = Directory.Exists(path) ? path : Path.GetPathRoot(Path.GetFullPath(path)) ?? "/";
            return new DriveInfo(target).AvailableFreeSpace;
        }
        catch
        {
            return 0;
        }
    }

    private async Task<ProcessResult> RunProcessAsync(
        string fileName,
        IEnumerable<string> args,
        string? workingDir,
        string? dockerConfigDir,
        string? stdinContent,
        CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = stdinContent != null,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        if (!string.IsNullOrWhiteSpace(workingDir)) psi.WorkingDirectory = workingDir;
        if (!string.IsNullOrWhiteSpace(dockerConfigDir)) psi.Environment["DOCKER_CONFIG"] = dockerConfigDir;
        foreach (var arg in args) psi.ArgumentList.Add(arg);

        using var proc = new Process { StartInfo = psi };
        proc.Start();

        if (stdinContent != null)
        {
            await proc.StandardInput.WriteAsync(stdinContent);
            proc.StandardInput.Close();
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(_commandTimeout);

        var stdoutTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
        var stderrTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);

        try
        {
            await proc.WaitForExitAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            return new ProcessResult(-1, string.Empty, "Docker command timed out or was cancelled.");
        }

        return new ProcessResult(proc.ExitCode, await stdoutTask, await stderrTask);
    }

    private static void AppendOutput(StringBuilder log, string step, ProcessResult res)
    {
        log.AppendLine($"$ {step}");
        if (!string.IsNullOrWhiteSpace(res.Stdout)) log.AppendLine(res.Stdout.TrimEnd());
        if (!string.IsNullOrWhiteSpace(res.Stderr)) log.AppendLine(res.Stderr.TrimEnd());
    }

    private static DockerAgentCommandResult FailResult(int code, string output, string? error) => new()
    {
        Success = false,
        ExitCode = code,
        Output = output.Trim(),
        ErrorMessage = string.IsNullOrWhiteSpace(error) ? "Docker command failed." : error.Trim()
    };

    private static string ReadStr(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : string.Empty;

    private readonly record struct ProcessResult(int ExitCode, string Stdout, string Stderr);
}

