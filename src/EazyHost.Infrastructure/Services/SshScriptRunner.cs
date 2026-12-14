using System.Net.Sockets;
using System.Text;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using Microsoft.Extensions.Logging;
using Renci.SshNet;

namespace EazyHost.Infrastructure.Services;

public sealed class SshScriptRunner : ISshScriptRunner
{
    private const int MaxLogChars = 128_000;
    private readonly ILogger<SshScriptRunner> _logger;

    public SshScriptRunner(ILogger<SshScriptRunner> logger)
    {
        _logger = logger;
    }

    public async Task<bool> WaitForSshReadyAsync(
        string host,
        int port,
        string username,
        SshExecutionCredentials creds,
        TimeSpan maxWait,
        CancellationToken ct = default)
    {
        var deadline = DateTime.UtcNow.Add(maxWait);

        while (DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
        {
            if (await IsPortOpenAsync(host, port, TimeSpan.FromSeconds(4), ct))
            {
                try
                {
                    using var client = CreateClient(host, port, username, creds, TimeSpan.FromSeconds(10));
                    await client.ConnectAsync(ct);
                    if (client.IsConnected)
                    {
                        await WaitForCloudInitAsync(client, deadline, ct);
                        client.Disconnect();
                        return true;
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "SSH not ready yet on {Host}:{Port}", host, port);
                }
            }

            await Task.Delay(TimeSpan.FromSeconds(5), ct);
        }

        return false;
    }

    public async Task<string?> DetectDistroAsync(
        string host,
        int port,
        string username,
        SshExecutionCredentials creds,
        CancellationToken ct = default)
    {
        try
        {
            using var client = CreateClient(host, port, username, creds, TimeSpan.FromSeconds(15));
            await client.ConnectAsync(ct);
            using var cmd = client.CreateCommand("cat /etc/os-release 2>/dev/null || true");
            cmd.CommandTimeout = TimeSpan.FromSeconds(15);
            var output = await Task.Run(() => cmd.Execute(), ct);
            client.Disconnect();
            return ParseOsReleaseDistro(output);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not detect Linux distro via /etc/os-release on {Host}:{Port}", host, port);
            return null;
        }
    }

    public async Task<SshScriptRunResult> ExecuteScriptAsync(
        string host,
        int port,
        string username,
        SshExecutionCredentials creds,
        string scriptBody,
        int timeoutSeconds,
        CancellationToken ct = default)
    {
        var normalizedScript = (scriptBody ?? string.Empty).Replace("\r\n", "\n").Replace("\r", "\n");
        var scriptB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(normalizedScript));
        var passB64 = !string.IsNullOrEmpty(creds.Password)
            ? Convert.ToBase64String(Encoding.UTF8.GetBytes(creds.Password))
            : string.Empty;

        var wrapper = BuildExecutionWrapper(scriptB64, passB64);

        try
        {
            using var client = CreateClient(host, port, username, creds, TimeSpan.FromSeconds(20));
            await client.ConnectAsync(ct);

            using var cmd = client.CreateCommand(wrapper);
            cmd.CommandTimeout = TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 30, 3600));

            var output = await Task.Run(() =>
            {
                var stdout = cmd.Execute();
                var stderr = cmd.Error;
                if (string.IsNullOrEmpty(stderr)) return stdout ?? string.Empty;
                if (string.IsNullOrEmpty(stdout)) return stderr;
                return $"{stdout}\n{stderr}";
            }, ct);

            var exitCode = cmd.ExitStatus ?? -1;
            client.Disconnect();

            var trimmedLog = TruncateLog(output);
            return new SshScriptRunResult
            {
                Success = exitCode == 0,
                ExitCode = exitCode,
                OutputLog = trimmedLog,
                ErrorMessage = exitCode == 0 ? null : $"Script exited with code {exitCode}."
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "SSH script execution failed on {Host}:{Port}", host, port);
            return new SshScriptRunResult
            {
                Success = false,
                ExitCode = -1,
                OutputLog = ex.Message,
                ErrorMessage = ex.Message
            };
        }
    }

    private static string BuildExecutionWrapper(string scriptB64, string passB64)
    {
        var sb = new StringBuilder();
        sb.Append("bash -c '");
        sb.Append("set -e; ");
        sb.Append("SCRIPT_FILE=$(mktemp /tmp/eazyhost-script-XXXXXX.sh); ");
        sb.Append("ASKPASS_FILE=\"\"; ");
        sb.Append("cleanup() { rm -f \"$SCRIPT_FILE\" ${ASKPASS_FILE:+\"$ASKPASS_FILE\"}; }; ");
        sb.Append("trap cleanup EXIT; ");
        sb.Append($"printf \"%s\" \"{scriptB64}\" | base64 -d > \"$SCRIPT_FILE\"; ");
        sb.Append("chmod 700 \"$SCRIPT_FILE\"; ");

        if (!string.IsNullOrEmpty(passB64))
        {
            sb.Append("if [ \"$(id -u)\" -ne 0 ] && ! sudo -n true 2>/dev/null; then ");
            sb.Append("ASKPASS_FILE=$(mktemp /tmp/.eh-askpass-XXXXXX); ");
            sb.Append("chmod 700 \"$ASKPASS_FILE\"; ");
            sb.Append($"printf \"#!/bin/sh\\nprintf \\x27%s\\x27 \\x27{passB64}\\x27 | base64 -d\\nprintf \\x27\\\\n\\x27\\n\" > \"$ASKPASS_FILE\"; ");
            sb.Append("export SUDO_ASKPASS=\"$ASKPASS_FILE\"; ");
            sb.Append("sudo() { command sudo -A \"$@\"; }; export -f sudo; ");
            sb.Append("fi; ");
        }

        sb.Append("bash \"$SCRIPT_FILE\" 2>&1");
        sb.Append("'");
        return sb.ToString();
    }

    private static async Task WaitForCloudInitAsync(SshClient client, DateTime deadline, CancellationToken ct)
    {
        var remaining = deadline - DateTime.UtcNow;
        if (remaining < TimeSpan.FromSeconds(10)) return;

        try
        {
            var waitSec = (int)Math.Min(180, remaining.TotalSeconds);
            using var cmd = client.CreateCommand($"if command -v cloud-init >/dev/null 2>&1; then timeout {waitSec} cloud-init status --wait >/dev/null 2>&1 || true; fi");
            cmd.CommandTimeout = TimeSpan.FromSeconds(waitSec + 15);
            await Task.Run(() => cmd.Execute(), ct);
        }
        catch
        {
            // Proceed even if cloud-init is absent or times out
        }
    }

    private static SshClient CreateClient(string host, int port, string username, SshExecutionCredentials creds, TimeSpan timeout)
    {
        var authMethods = new List<AuthenticationMethod>();

        if (!string.IsNullOrWhiteSpace(creds.PrivateKey))
        {
            var keyBytes = Encoding.UTF8.GetBytes(creds.PrivateKey);
            var keyStream = new MemoryStream(keyBytes);
            var keyFile = string.IsNullOrEmpty(creds.PrivateKeyPassphrase)
                ? new PrivateKeyFile(keyStream)
                : new PrivateKeyFile(keyStream, creds.PrivateKeyPassphrase);
            authMethods.Add(new PrivateKeyAuthenticationMethod(username, keyFile));
        }

        if (!string.IsNullOrEmpty(creds.Password))
        {
            authMethods.Add(new PasswordAuthenticationMethod(username, creds.Password));
            var kbd = new KeyboardInteractiveAuthenticationMethod(username);
            kbd.AuthenticationPrompt += (_, e) =>
            {
                foreach (var prompt in e.Prompts)
                    prompt.Response = creds.Password;
            };
            authMethods.Add(kbd);
        }

        if (!authMethods.Any())
            throw new InvalidOperationException("No SSH password or private key was provided.");

        var conn = new ConnectionInfo(host, port, username, authMethods.ToArray())
        {
            Timeout = timeout
        };
        return new SshClient(conn);
    }

    private static async Task<bool> IsPortOpenAsync(string host, int port, TimeSpan timeout, CancellationToken ct)
    {
        try
        {
            using var tcp = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);
            await tcp.ConnectAsync(host, port, cts.Token);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static string? ParseOsReleaseDistro(string? osRelease)
    {
        if (string.IsNullOrWhiteSpace(osRelease)) return null;
        string? id = null;
        string? idLike = null;

        foreach (var rawLine in osRelease.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.StartsWith("ID=", StringComparison.OrdinalIgnoreCase))
                id = line[3..].Trim().Trim('"', '\'').ToLowerInvariant();
            else if (line.StartsWith("ID_LIKE=", StringComparison.OrdinalIgnoreCase))
                idLike = line[8..].Trim().Trim('"', '\'').ToLowerInvariant();
        }

        if (id is "ubuntu") return "ubuntu";
        if (id is "debian") return "debian";
        if (id is "almalinux" or "alma") return "almalinux";
        if (id is "rocky" or "rockylinux") return "rocky";
        if (id is "centos" or "rhel") return "almalinux";
        if (idLike?.Contains("ubuntu") == true) return "ubuntu";
        if (idLike?.Contains("debian") == true) return "debian";
        if (idLike?.Contains("rhel") == true || idLike?.Contains("centos") == true || idLike?.Contains("fedora") == true) return "almalinux";
        return id;
    }

    private static string TruncateLog(string? log)
    {
        if (string.IsNullOrEmpty(log)) return string.Empty;
        if (log.Length <= MaxLogChars) return log;
        return "... [truncated] ...\n" + log[^MaxLogChars..];
    }
}
