using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using EazyHost.Core.Entities;
using EazyHost.Core.Enums;
using EazyHost.Core.Interfaces;
using EazyHost.Core.Models;
using Microsoft.Extensions.Logging;
using Renci.SshNet;

namespace EazyHost.Infrastructure.Services;

public sealed class ProxmoxSshMigrationRunner
{
    private static readonly Regex ImportPercentRegex = new(@"\((\d+(?:\.\d+)?)%\)", RegexOptions.Compiled);
    private static readonly Regex ImportedVolIdRegex = new(@"Successfully imported disk as 'unused\d+:([^']+)'", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private readonly ILogger<ProxmoxSshMigrationRunner> _logger;

    public ProxmoxSshMigrationRunner(ILogger<ProxmoxSshMigrationRunner> logger)
    {
        _logger = logger;
    }

    public SshClient CreateClient(ProxmoxSshConnectionInfo info)
    {
        var authMethods = new List<AuthenticationMethod>();
        if (!string.IsNullOrWhiteSpace(info.PrivateKey))
        {
            var keyBytes = Encoding.UTF8.GetBytes(info.PrivateKey.Trim() + "\n");
            var keyFile = string.IsNullOrEmpty(info.Password)
                ? new PrivateKeyFile(new MemoryStream(keyBytes))
                : new PrivateKeyFile(new MemoryStream(keyBytes), info.Password);
            authMethods.Add(new PrivateKeyAuthenticationMethod(info.Username, keyFile));
        }

        if (!string.IsNullOrWhiteSpace(info.Password))
            authMethods.Add(new PasswordAuthenticationMethod(info.Username, info.Password));

        if (authMethods.Count == 0)
            throw new InvalidOperationException("No SSH password or private key is configured for the target Proxmox node.");

        var conn = new ConnectionInfo(info.Host, info.Port > 0 ? info.Port : 22, info.Username, authMethods.ToArray())
        {
            Timeout = TimeSpan.FromSeconds(25)
        };

        var client = new SshClient(conn);
        client.KeepAliveInterval = TimeSpan.FromSeconds(20);
        return client;
    }

    public async Task<ProxmoxSshTestResult> TestConnectionAsync(ProxmoxSshConnectionInfo ssh, string stagingPath, CancellationToken ct)
    {
        var safePath = NormalizeStagingPath(stagingPath);
        try
        {
            using var client = CreateClient(ssh);
            await client.ConnectAsync(ct);

            var pveVer = (await RunCommandAsync(client, "pveversion 2>/dev/null | head -n 1", 15, ct)).Output.Trim();
            var hasCurl = (await RunCommandAsync(client, "command -v curl >/dev/null 2>&1 && echo 1 || echo 0", 10, ct)).Output.Trim() == "1";
            var hasQm = (await RunCommandAsync(client, "command -v qm >/dev/null 2>&1 && echo 1 || echo 0", 10, ct)).Output.Trim() == "1";
            var freeBytes = await EnsureStagingDirectoryAndGetFreeBytesAsync(client, safePath, ct);

            client.Disconnect();
            return new ProxmoxSshTestResult
            {
                Connected = true,
                ProxmoxVersion = pveVer,
                StagingPath = safePath,
                StagingFreeBytes = freeBytes,
                HasCurl = hasCurl,
                HasQm = hasQm
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Proxmox SSH test failed for {Host}:{Port}", ssh.Host, ssh.Port);
            return new ProxmoxSshTestResult
            {
                Connected = false,
                StagingPath = safePath,
                ErrorMessage = ex.Message
            };
        }
    }

    public async Task<long> EnsureStagingDirectoryAndGetFreeBytesAsync(SshClient client, string stagingPath, CancellationToken ct)
    {
        var q = ShEscape(NormalizeStagingPath(stagingPath));
        var res = await RunCommandAsync(client, $"mkdir -p '{q}' && df -PB1 '{q}' | awk 'NR==2 {{print $4}}'", 20, ct);
        if (res.ExitCode != 0)
            throw new InvalidOperationException($"Failed to prepare staging directory '{stagingPath}': {res.Error}");

        return long.TryParse(res.Output.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var bytes)
            ? bytes
            : 0;
    }

    public async Task DownloadDiskFromHyperVAsync(
        SshClient client,
        string downloadUrl,
        string? apiKey,
        bool ignoreSslErrors,
        string destinationFile,
        long expectedBytes,
        Func<long, double, Task> onProgress,
        Func<Task<bool>> isCancelRequested,
        CancellationToken ct)
    {
        var dstEsc = ShEscape(destinationFile);
        var urlEsc = ShEscape(downloadUrl);
        var cfgPath = $"{destinationFile}.curlcfg";
        var cfgEsc = ShEscape(cfgPath);
        var pidPath = $"{destinationFile}.pid";
        var pidEsc = ShEscape(pidPath);
        var errPath = $"{destinationFile}.err";
        var errEsc = ShEscape(errPath);
        var sslFlag = ignoreSslErrors ? "-k" : string.Empty;

        var cfgBuilder = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(apiKey))
            cfgBuilder.AppendLine($"header = \"X-Api-Key: {apiKey.Replace("\"", "\\\"")}\"");
        var cfgB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(cfgBuilder.ToString()));

        var setupRes = await RunCommandAsync(
            client,
            $"umask 077 && printf '%s' '{cfgB64}' | base64 -d > '{cfgEsc}' && chmod 600 '{cfgEsc}'",
            15,
            ct);
        if (setupRes.ExitCode != 0)
            throw new InvalidOperationException($"Failed to prepare secure curl config: {setupRes.Error}");

        var curlCmdText = $"curl -fSsL {sslFlag} --connect-timeout 30 --retry 2 -K '{cfgEsc}' -o '{dstEsc}' '{urlEsc}' 2>'{errEsc}' & CPID=$!; echo $CPID > '{pidEsc}'; wait $CPID";
        using var dlCmd = client.CreateCommand(curlCmdText);
        dlCmd.CommandTimeout = TimeSpan.FromHours(12);

        var sw = Stopwatch.StartNew();
        long prevBytes = 0;
        var prevSampleTime = TimeSpan.Zero;

        try
        {
            var asyncResult = dlCmd.BeginExecute();

            while (!asyncResult.IsCompleted)
            {
                await Task.Delay(TimeSpan.FromSeconds(2), ct);

                if (await isCancelRequested())
                {
                    await KillCurlAndCleanAsync(client, pidEsc, dstEsc, cfgEsc, errEsc);
                    throw new OperationCanceledException("Migration job was cancelled during disk transfer.");
                }

                var stat = await RunCommandAsync(client, $"stat -c%s '{dstEsc}' 2>/dev/null || echo 0", 10, ct);
                if (long.TryParse(stat.Output.Trim(), out var currentBytes))
                {
                    var elapsed = sw.Elapsed;
                    var deltaSec = Math.Max(0.2, (elapsed - prevSampleTime).TotalSeconds);
                    var deltaBytes = Math.Max(0, currentBytes - prevBytes);
                    var mbps = (deltaBytes / (1024.0 * 1024.0)) / deltaSec;
                    prevBytes = currentBytes;
                    prevSampleTime = elapsed;
                    await onProgress(currentBytes, Math.Round(mbps, 1));
                }
            }

            dlCmd.EndExecute(asyncResult);
            if ((dlCmd.ExitStatus ?? -1) != 0)
            {
                var errTxt = (await RunCommandAsync(client, $"cat '{errEsc}' 2>/dev/null || true", 10, CancellationToken.None)).Output.Trim();
                throw new InvalidOperationException($"Disk download from Hyper-V Agent failed (exit {dlCmd.ExitStatus}): {errTxt}");
            }

            await onProgress(expectedBytes > 0 ? expectedBytes : prevBytes, 0);
        }
        finally
        {
            try
            {
                await RunCommandAsync(client, $"rm -f '{cfgEsc}' '{pidEsc}' '{errEsc}'", 10, CancellationToken.None);
            }
            catch { }
        }
    }

    public async Task CreateTargetVmShellAsync(
        SshClient client,
        int vmId,
        VmMigrationJob job,
        HyperVVmInspection inspection,
        CancellationToken ct)
    {
        var isGen2 = job.SourceGeneration >= 2;
        var isWindows = job.GuestProfile == VmMigrationGuestProfile.WindowsSafe;
        var osType = isWindows ? (isGen2 ? "win11" : "win10") : "l26";
        var machine = isGen2 ? "q35" : "pc";
        var bios = isGen2 ? "ovmf" : "seabios";
        var nicModel = isWindows ? "e1000" : "virtio";

        var firstNic = inspection.Nics.FirstOrDefault();
        var macPart = job.PreserveMacAddress && !string.IsNullOrWhiteSpace(firstNic?.MacAddress)
            ? $"={firstNic.MacAddress}"
            : string.Empty;
        var vlanPart = job.TargetVlanTag is > 0 and <= 4094
            ? $",tag={job.TargetVlanTag.Value}"
            : string.Empty;
        var net0 = $"{nicModel}{macPart},bridge={job.TargetBridge}{vlanPart}";

        var args = new List<string>
        {
            $"qm create {vmId}",
            $"--name '{ShEscape(job.TargetVmName)}'",
            $"--cores {Math.Max(1, job.ResolvedCpuCores)}",
            $"--memory {Math.Max(512, job.ResolvedMemoryMb)}",
            "--cpu host",
            $"--ostype {osType}",
            $"--machine {machine}",
            $"--bios {bios}",
            "--scsihw virtio-scsi-single",
            $"--net0 '{ShEscape(net0)}'",
            "--agent enabled=1",
            $"--description '{ShEscape($"Copied from Hyper-V VM '{job.SourceVmName}' via EazyHost")}'"
        };

        if (isGen2)
        {
            var preEnrolled = job.SourceSecureBoot ? "1" : "0";
            args.Add($"--efidisk0 '{ShEscape(job.TargetStorage)}:1,efitype=4m,pre-enrolled-keys={preEnrolled}'");
            if (job.SourceTpmEnabled)
                args.Add($"--tpmstate0 '{ShEscape(job.TargetStorage)}:1,version=v2.0'");
        }

        var cmdLine = string.Join(" ", args);
        var res = await RunCommandAsync(client, cmdLine, 120, ct);
        if (res.ExitCode != 0)
            throw new InvalidOperationException($"Proxmox 'qm create {vmId}' failed: {res.Error} {res.Output}".Trim());
    }

    public async Task<string> ImportAndAttachDiskAsync(
        SshClient client,
        int vmId,
        int diskIndex,
        string stagedFilePath,
        string targetStorage,
        VmMigrationGuestProfile profile,
        Func<int, Task> onImportPercent,
        Func<Task<bool>> isCancelRequested,
        CancellationToken ct)
    {
        var fileEsc = ShEscape(stagedFilePath);
        var storEsc = ShEscape(targetStorage);
        var logFile = $"{stagedFilePath}.import.log";
        var logEsc = ShEscape(logFile);
        var pidFile = $"{stagedFilePath}.import.pid";
        var pidEsc = ShEscape(pidFile);

        var importCmdLine =
            $"(if qm help disk import >/dev/null 2>&1; then qm disk import {vmId} '{fileEsc}' '{storEsc}'; else qm importdisk {vmId} '{fileEsc}' '{storEsc}'; fi) >'{logEsc}' 2>&1 & IPID=$!; echo $IPID > '{pidEsc}'; wait $IPID";

        using var importCmd = client.CreateCommand(importCmdLine);
        importCmd.CommandTimeout = TimeSpan.FromHours(12);

        try
        {
            var asyncResult = importCmd.BeginExecute();
            var lastPct = -1;

            while (!asyncResult.IsCompleted)
            {
                await Task.Delay(TimeSpan.FromSeconds(2), ct);

                if (await isCancelRequested())
                {
                    await RunCommandAsync(client, $"if [ -f '{pidEsc}' ]; then kill -TERM $(cat '{pidEsc}') 2>/dev/null || true; fi", 10, CancellationToken.None);
                    throw new OperationCanceledException("Migration job was cancelled during Proxmox disk import.");
                }

                var tail = (await RunCommandAsync(client, $"tail -n 5 '{logEsc}' 2>/dev/null || true", 10, ct)).Output;
                var matches = ImportPercentRegex.Matches(tail);
                if (matches.Count > 0 &&
                    double.TryParse(matches[^1].Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var pctVal))
                {
                    var pct = Math.Clamp((int)Math.Round(pctVal), 0, 100);
                    if (pct != lastPct)
                    {
                        lastPct = pct;
                        await onImportPercent(pct);
                    }
                }
            }

            importCmd.EndExecute(asyncResult);
            var fullLog = (await RunCommandAsync(client, $"cat '{logEsc}' 2>/dev/null || true", 15, CancellationToken.None)).Output;

            if ((importCmd.ExitStatus ?? -1) != 0)
                throw new InvalidOperationException($"Proxmox disk import failed (exit {importCmd.ExitStatus}): {TrimTail(fullLog, 1000)}");

            await onImportPercent(100);

            var volId = ParseImportedVolumeId(fullLog);
            if (string.IsNullOrWhiteSpace(volId))
                volId = await FindLatestUnusedVolumeAsync(client, vmId, ct);

            if (string.IsNullOrWhiteSpace(volId))
                throw new InvalidOperationException($"Disk import finished but could not identify imported volume in VM {vmId} config.");

            var slot = ResolveDiskSlot(profile, diskIndex);
            var diskSpec = profile == VmMigrationGuestProfile.LinuxVirtIo
                ? $"{volId},discard=on"
                : volId;

            var attachCmd = diskIndex == 0
                ? $"qm set {vmId} --{slot} '{ShEscape(diskSpec)}' --boot 'order={slot}'"
                : $"qm set {vmId} --{slot} '{ShEscape(diskSpec)}'";

            var attachRes = await RunCommandAsync(client, attachCmd, 60, ct);
            if (attachRes.ExitCode != 0)
                throw new InvalidOperationException($"Failed to attach imported disk to {slot}: {attachRes.Error} {attachRes.Output}".Trim());

            return slot;
        }
        finally
        {
            try
            {
                await RunCommandAsync(client, $"rm -f '{logEsc}' '{pidEsc}'", 10, CancellationToken.None);
            }
            catch { }
        }
    }

    public async Task DeleteFileAsync(SshClient client, string remotePath)
    {
        if (string.IsNullOrWhiteSpace(remotePath)) return;
        try
        {
            await RunCommandAsync(client, $"rm -f '{ShEscape(remotePath)}'", 15, CancellationToken.None);
        }
        catch { }
    }

    public async Task DestroyPartialVmAsync(SshClient client, int vmId)
    {
        try
        {
            await RunCommandAsync(
                client,
                $"qm stop {vmId} --skiplock 1 >/dev/null 2>&1 || true; qm destroy {vmId} --purge 1 --destroy-unreferenced-disks 1 >/dev/null 2>&1 || true",
                60,
                CancellationToken.None);
        }
        catch { }
    }

    private static string ResolveDiskSlot(VmMigrationGuestProfile profile, int diskIndex)
    {
        if (profile == VmMigrationGuestProfile.WindowsSafe && diskIndex <= 5)
            return $"sata{diskIndex}";
        return $"scsi{diskIndex}";
    }

    private static string? ParseImportedVolumeId(string importLog)
    {
        var match = ImportedVolIdRegex.Match(importLog);
        return match.Success ? match.Groups[1].Value.Trim() : null;
    }

    private static async Task<string?> FindLatestUnusedVolumeAsync(SshClient client, int vmId, CancellationToken ct)
    {
        var cfg = (await RunCommandAsync(client, $"qm config {vmId}", 15, ct)).Output;
        string? latest = null;
        foreach (var line in cfg.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("unused", StringComparison.OrdinalIgnoreCase))
            {
                var idx = trimmed.IndexOf(':');
                if (idx > 0 && idx + 1 < trimmed.Length)
                    latest = trimmed[(idx + 1)..].Trim();
            }
        }
        return latest;
    }

    private static async Task KillCurlAndCleanAsync(SshClient client, string pidEsc, string dstEsc, string cfgEsc, string errEsc)
    {
        try
        {
            await RunCommandAsync(
                client,
                $"if [ -f '{pidEsc}' ]; then kill -TERM $(cat '{pidEsc}') 2>/dev/null || true; sleep 1; kill -KILL $(cat '{pidEsc}') 2>/dev/null || true; fi; rm -f '{dstEsc}' '{cfgEsc}' '{pidEsc}' '{errEsc}'",
                15,
                CancellationToken.None);
        }
        catch { }
    }

    private static async Task<(int ExitCode, string Output, string Error)> RunCommandAsync(
        SshClient client,
        string commandText,
        int timeoutSeconds,
        CancellationToken ct)
    {
        using var cmd = client.CreateCommand(commandText);
        cmd.CommandTimeout = TimeSpan.FromSeconds(timeoutSeconds);
        var output = await Task.Run(() => cmd.Execute(), ct);
        return (cmd.ExitStatus ?? -1, output ?? string.Empty, cmd.Error ?? string.Empty);
    }

    public static string NormalizeStagingPath(string? stagingPath)
    {
        var p = string.IsNullOrWhiteSpace(stagingPath) ? "/var/lib/vz/import" : stagingPath.Trim();
        return p.TrimEnd('/');
    }

    private static string ShEscape(string input) => input.Replace("'", "'\\''");

    private static string TrimTail(string text, int maxChars) =>
        text.Length <= maxChars ? text : text[^maxChars..];
}
