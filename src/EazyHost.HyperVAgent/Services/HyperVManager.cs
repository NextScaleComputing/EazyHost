using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using EazyHost.Core.Enums;
using EazyHost.Core.Models;

namespace EazyHost.HyperVAgent.Services;

public class HyperVManager
{
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };
    private static readonly string CurrentAgentVersion =
        (Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
         ?? Assembly.GetEntryAssembly()?.GetName().Version?.ToString()
         ?? "1.1.0").Split('+')[0];
    private static readonly Regex LinuxNamePattern = new(
        @"(ubuntu|debian|centos|rocky|alma|rhel|fedora|linux|alpine|arch|kali|suse|opensuse|oracle|pfsense|opnsense|truenas|docker|k8s|k3s)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly HyperVExportSessionStore _exportSessions;

    public HyperVManager(HyperVExportSessionStore exportSessions)
    {
        _exportSessions = exportSessions;
    }

    public async Task<ProxmoxNodeStatus> GetHostStatusAsync(CancellationToken ct = default)
    {
        const string ps = """
            $os = Get-CimInstance Win32_OperatingSystem
            $cpu = Get-CimInstance Win32_Processor | Select-Object -First 1
            $cs = Get-CimInstance Win32_ComputerSystem
            $uptime = [int64]((Get-Date) - $os.LastBootUpTime).TotalSeconds
            $sysDrive = Get-CimInstance Win32_LogicalDisk -Filter "DeviceID='C:'"
            $storages = @()
            Get-CimInstance Win32_LogicalDisk -Filter "DriveType=3" | ForEach-Object {
                $storages += [PSCustomObject]@{
                    storage = $_.DeviceID
                    type = 'NTFS'
                    content = 'VHDX'
                    totalBytes = [int64]$_.Size
                    availBytes = [int64]$_.FreeSpace
                    usedBytes = [int64]($_.Size - $_.FreeSpace)
                    active = $true
                }
            }
            if (Get-Command Get-ClusterSharedVolume -ErrorAction SilentlyContinue) {
                try {
                    Get-ClusterSharedVolume | ForEach-Object {
                        $p = $_.SharedVolumeInfo.Partition
                        $storages += [PSCustomObject]@{
                            storage = $_.Name
                            type = 'CSVFS'
                            content = 'Cluster VHDX'
                            totalBytes = [int64]$p.Size
                            availBytes = [int64]$p.FreeSpace
                            usedBytes = [int64]($p.Size - $p.FreeSpace)
                            active = ($_.State -eq 'Online')
                        }
                    }
                } catch {}
            }
            $cpuLoad = if ($null -ne $cpu.LoadPercentage) { [double]$cpu.LoadPercentage } else { 0 }
            $rootTotal = if ($null -ne $sysDrive -and $null -ne $sysDrive.Size) { [int64]$sysDrive.Size } else { 0 }
            $rootFree = if ($null -ne $sysDrive -and $null -ne $sysDrive.FreeSpace) { [int64]$sysDrive.FreeSpace } else { 0 }
            [PSCustomObject]@{
                isOnline = $true
                version = "Hyper-V $($os.Version)"
                cpuUsagePercent = $cpuLoad
                cpuCores = [int]$cs.NumberOfLogicalProcessors
                cpuModel = $cpu.Name
                memoryTotalBytes = [int64]($os.TotalVisibleMemorySize * 1024)
                memoryUsedBytes = [int64](($os.TotalVisibleMemorySize - $os.FreePhysicalMemory) * 1024)
                rootFsTotalBytes = $rootTotal
                rootFsUsedBytes = [int64]($rootTotal - $rootFree)
                uptimeSeconds = $uptime
                kernelVersion = $os.Caption
                storages = $storages
            } | ConvertTo-Json -Depth 4 -Compress
            """;

        var json = await PowerShellRunner.RunAsync(ps, ct);
        var status = JsonSerializer.Deserialize<ProxmoxNodeStatus>(json, JsonOpts)
            ?? new ProxmoxNodeStatus { IsOnline = false, ErrorMessage = "Failed to parse host status." };
        status.AgentVersion = CurrentAgentVersion;
        return status;
    }

    public async Task<List<ProxmoxClusterVmInfo>> ListVmsAsync(CancellationToken ct = default)
    {
        const string ps = """
            $vms = @()
            $hostName = $env:COMPUTERNAME
            Get-VM | ForEach-Object {
                $state = if ($_.State -eq 'Running') { 'running' } else { 'stopped' }
                $vms += [PSCustomObject]@{
                    vmId = 0
                    externalVmId = $_.Id.ToString()
                    name = $_.Name
                    nodeName = $hostName
                    type = 'hyperv'
                    status = $state
                    isTemplate = $false
                    maxCpu = [int]$_.ProcessorCount
                    maxMemBytes = [int64]$_.MemoryStartup
                    maxDiskBytes = 0
                }
            }
            ConvertTo-Json -InputObject $vms -Depth 3 -Compress
            """;

        var json = await PowerShellRunner.RunAsync(ps, ct);
        if (string.IsNullOrWhiteSpace(json) || json == "null") return new List<ProxmoxClusterVmInfo>();
        return JsonSerializer.Deserialize<List<ProxmoxClusterVmInfo>>(json, JsonOpts) ?? new List<ProxmoxClusterVmInfo>();
    }

    public async Task<ProxmoxVmStats> GetVmStatsAsync(string vmGuid, CancellationToken ct = default)
    {
        var id = PowerShellRunner.PsEscape(vmGuid);
        var ps = $$"""
            $vm = Get-VM -Id '{{id}}'
            $status = if ($vm.State -eq 'Running') { 'running' } else { 'stopped' }
            [PSCustomObject]@{
                status = $status
                cpuUsagePercent = [double]$vm.CPUUsage
                memoryUsedBytes = [int64]$vm.MemoryAssigned
                memoryMaxBytes = [int64]$vm.MemoryStartup
                diskUsedBytes = 0
                diskMaxBytes = 0
                netInBytes = 0
                netOutBytes = 0
                uptimeSeconds = [int64]$vm.Uptime.TotalSeconds
            } | ConvertTo-Json -Compress
            """;

        var json = await PowerShellRunner.RunAsync(ps, ct);
        return JsonSerializer.Deserialize<ProxmoxVmStats>(json, JsonOpts) ?? new ProxmoxVmStats();
    }

    public async Task<HyperVProvisionResponse> ProvisionVmAsync(HyperVProvisionRequest req, bool enableClustering, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.TemplateVhdxPath) || !File.Exists(req.TemplateVhdxPath))
            throw new InvalidOperationException($"Golden template VHDX not found: {req.TemplateVhdxPath}");

        var vmDir = Path.Combine(req.StorageRootPath, req.Hostname);
        Directory.CreateDirectory(vmDir);

        var diskPath = Path.Combine(vmDir, $"{req.Hostname}.vhdx");
        File.Copy(req.TemplateVhdxPath, diskPath, overwrite: true);

        var seedIsoPath = Path.Combine(vmDir, "cidata.iso");
        NoCloudIsoBuilder.BuildSeedIso(seedIsoPath, req.Hostname, req.IpCidr, req.Gateway, req.RootUsername, req.RootPassword, req.SshPublicKey);

        var name = PowerShellRunner.PsEscape(req.Hostname);
        var vhd = PowerShellRunner.PsEscape(diskPath);
        var iso = PowerShellRunner.PsEscape(seedIsoPath);
        var sw = PowerShellRunner.PsEscape(req.SwitchName);
        var dir = PowerShellRunner.PsEscape(vmDir);
        var memBytes = (long)req.MemoryMb * 1024L * 1024L;
        var diskBytes = (long)req.DiskGb * 1024L * 1024L * 1024L;
        var clusterFlag = (enableClustering && req.RegisterInCluster) ? "$true" : "$false";

        var ps = $$"""
            $vhdInfo = Get-VHD -Path '{{vhd}}'
            if ({{diskBytes}} -gt $vhdInfo.Size) {
                Resize-VHD -Path '{{vhd}}' -SizeBytes {{diskBytes}}
            }
            $vm = New-VM -Name '{{name}}' -Generation 2 -MemoryStartupBytes {{memBytes}} -VHDPath '{{vhd}}' -Path '{{dir}}' -SwitchName '{{sw}}'
            Set-VM -VM $vm -ProcessorCount {{req.CpuCores}} -DynamicMemory:$false -AutomaticCheckpointsEnabled:$false
            Set-VMFirmware -VM $vm -EnableSecureBoot Off
            Add-VMDvdDrive -VM $vm -Path '{{iso}}'
            if ({{clusterFlag}} -and (Get-Command Add-ClusterVirtualMachineRole -ErrorAction SilentlyContinue)) {
                try { Add-ClusterVirtualMachineRole -VMName '{{name}}' -ErrorAction SilentlyContinue | Out-Null } catch {}
            }
            Start-VM -VM $vm
            [PSCustomObject]@{
                vmGuid = $vm.Id.ToString()
                name = $vm.Name
                hostNode = $env:COMPUTERNAME
            } | ConvertTo-Json -Compress
            """;

        var json = await PowerShellRunner.RunAsync(ps, ct);
        return JsonSerializer.Deserialize<HyperVProvisionResponse>(json, JsonOpts)
            ?? throw new InvalidOperationException("Failed to parse Hyper-V provision response.");
    }

    public async Task PowerActionAsync(string vmGuid, string action, CancellationToken ct = default)
    {
        var id = PowerShellRunner.PsEscape(vmGuid);
        var cmd = action.ToLowerInvariant() switch
        {
            "start" => $"Start-VM -VM (Get-VM -Id '{id}')",
            "shutdown" => $"Stop-VM -VM (Get-VM -Id '{id}')",
            "stop" => $"Stop-VM -VM (Get-VM -Id '{id}') -TurnOff -Force",
            "reboot" => $"Restart-VM -VM (Get-VM -Id '{id}') -Force",
            _ => throw new ArgumentException($"Unsupported power action: {action}")
        };

        await PowerShellRunner.RunAsync(cmd, ct);
    }

    public async Task DeleteVmAsync(string vmGuid, CancellationToken ct = default)
    {
        var id = PowerShellRunner.PsEscape(vmGuid);
        var ps = $$"""
            $vm = Get-VM -Id '{{id}}' -ErrorAction SilentlyContinue
            if ($null -eq $vm) { exit 0 }
            if ($vm.State -ne 'Off') { Stop-VM -VM $vm -TurnOff -Force }
            if (Get-Command Remove-ClusterGroup -ErrorAction SilentlyContinue) {
                try { Remove-ClusterGroup -Name $vm.Name -RemoveResources -Force -ErrorAction SilentlyContinue } catch {}
            }
            $paths = @()
            $vm.HardDrives | ForEach-Object { if ($_.Path) { $paths += $_.Path } }
            $vm.DVDDrives | ForEach-Object { if ($_.Path -and $_.Path.EndsWith('cidata.iso')) { $paths += $_.Path } }
            Remove-VM -VM $vm -Force
            foreach ($p in $paths) {
                if (Test-Path $p) { Remove-Item -Path $p -Force -ErrorAction SilentlyContinue }
            }
            """;

        await PowerShellRunner.RunAsync(ps, ct);
    }

    public async Task<HyperVVmInspection> InspectVmAsync(string vmGuid, CancellationToken ct = default)
    {
        var id = PowerShellRunner.PsEscape(vmGuid);
        var ps = $$"""
            $vm = Get-VM -Id '{{id}}'
            $secureBoot = $false
            $tpmEnabled = $false
            if ($vm.Generation -eq 2) {
                try {
                    $fw = Get-VMFirmware -VM $vm
                    $secureBoot = ($fw.SecureBoot -eq 'On')
                } catch {}
                try {
                    $sec = Get-VMSecurity -VM $vm
                    $tpmEnabled = [bool]$sec.TpmEnabled
                } catch {}
            }
            $snaps = @(Get-VMSnapshot -VM $vm -ErrorAction SilentlyContinue)
            $disks = @()
            $idx = 0
            $drives = @(Get-VMHardDiskDrive -VM $vm | Sort-Object ControllerType, ControllerNumber, ControllerLocation)
            foreach ($d in $drives) {
                if ([string]::IsNullOrWhiteSpace($d.Path)) { continue }
                $fileSize = [int64]0
                $virtualSize = [int64]0
                $vhdFormat = 'VHDX'
                $vhdType = 'Dynamic'
                $parentPath = ''
                if (Test-Path -LiteralPath $d.Path) {
                    $fi = Get-Item -LiteralPath $d.Path -ErrorAction SilentlyContinue
                    if ($fi) { $fileSize = [int64]$fi.Length }
                    try {
                        $vhd = Get-VHD -Path $d.Path -ErrorAction Stop
                        $virtualSize = [int64]$vhd.Size
                        $vhdFormat = $vhd.VhdFormat.ToString()
                        $vhdType = $vhd.VhdType.ToString()
                        if ($vhd.ParentPath) { $parentPath = [string]$vhd.ParentPath }
                    } catch {
                        $ext = [System.IO.Path]::GetExtension($d.Path).TrimStart('.').ToUpperInvariant()
                        if ($ext) { $vhdFormat = $ext }
                        $virtualSize = $fileSize
                    }
                }
                $reqFlatten = ($vhdType -eq 'Differencing') -or (-not [string]::IsNullOrWhiteSpace($parentPath))
                $disks += [PSCustomObject]@{
                    diskIndex = $idx
                    controllerType = $d.ControllerType.ToString()
                    controllerNumber = [int]$d.ControllerNumber
                    controllerLocation = [int]$d.ControllerLocation
                    path = $d.Path
                    fileName = [System.IO.Path]::GetFileName($d.Path)
                    vhdFormat = $vhdFormat
                    vhdType = $vhdType
                    fileSizeBytes = $fileSize
                    virtualSizeBytes = $virtualSize
                    parentPath = $parentPath
                    requiresFlatten = $reqFlatten
                }
                $idx++
            }
            $nics = @()
            foreach ($n in @(Get-VMNetworkAdapter -VM $vm)) {
                $vlanId = $null
                try {
                    $vlan = Get-VMNetworkAdapterVlan -VMNetworkAdapter $n -ErrorAction SilentlyContinue
                    if ($vlan -and $vlan.OperationMode -eq 'Access' -and $vlan.AccessVlanId -gt 0) {
                        $vlanId = [int]$vlan.AccessVlanId
                    }
                } catch {}
                $rawMac = [string]$n.MacAddress
                $fmtMac = if ($rawMac.Length -eq 12) { ($rawMac -replace '(.{2})(?!$)', '$1:').ToUpperInvariant() } else { $rawMac }
                $nics += [PSCustomObject]@{
                    name = $n.Name
                    switchName = $n.SwitchName
                    macAddress = $fmtMac
                    vlanId = $vlanId
                    ipAddresses = @($n.IPAddresses | Where-Object { $_ -and $_ -notlike 'fe80*' })
                }
            }
            $memMb = [int][Math]::Max(256, [Math]::Round($vm.MemoryStartup / 1MB))
            [PSCustomObject]@{
                vmGuid = $vm.Id.ToString()
                name = $vm.Name
                hostNode = $env:COMPUTERNAME
                state = $vm.State.ToString()
                generation = [int]$vm.Generation
                cpuCores = [int]$vm.ProcessorCount
                memoryMb = $memMb
                secureBootEnabled = $secureBoot
                tpmEnabled = $tpmEnabled
                checkpointCount = $snaps.Count
                notes = $vm.Notes
                disks = $disks
                nics = $nics
            } | ConvertTo-Json -Depth 5 -Compress
            """;

        var json = await PowerShellRunner.RunAsync(ps, ct);
        var inspection = JsonSerializer.Deserialize<HyperVVmInspection>(json, JsonOpts)
            ?? throw new InvalidOperationException("Failed to parse Hyper-V VM inspection output.");

        var hintText = $"{inspection.Name} {inspection.Notes}";
        inspection.SuggestedGuestProfile = LinuxNamePattern.IsMatch(hintText)
            ? VmMigrationGuestProfile.LinuxVirtIo
            : VmMigrationGuestProfile.WindowsSafe;

        return inspection;
    }

    public async Task<HyperVExportSessionResponse> CreateExportSessionAsync(
        string vmGuid,
        HyperVExportSessionRequest request,
        CancellationToken ct = default)
    {
        var info = await InspectVmAsync(vmGuid, ct);
        if (!string.Equals(info.State, "Off", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Hyper-V VM '{info.Name}' is currently '{info.State}'. Cold copy requires the VM to be Off.");

        if (info.Disks.Count == 0)
            throw new InvalidOperationException($"Hyper-V VM '{info.Name}' has no attached virtual hard disks.");

        var sessionId = HyperVExportSessionStore.GenerateToken(16);
        string? tempDir = null;
        var entries = new List<HyperVExportSessionStore.ExportDiskEntry>();

        try
        {
            foreach (var disk in info.Disks)
            {
                if (string.IsNullOrWhiteSpace(disk.Path) || !File.Exists(disk.Path))
                    throw new FileNotFoundException($"Virtual disk file not found on Hyper-V host: {disk.Path}");

                var servePath = disk.Path;
                var serveName = disk.FileName;
                var serveSize = disk.FileSizeBytes;
                var wasFlattened = false;

                if (disk.RequiresFlatten)
                {
                    if (!request.AllowFlattenDifferencing)
                        throw new InvalidOperationException($"Disk '{disk.FileName}' is a differencing checkpoint (.avhdx). Merge checkpoints or enable auto-flatten.");

                    tempDir ??= CreateSessionTempDirectory(request.TempFlattenDir, sessionId);
                    EnsureSufficientTempSpace(tempDir, CalculateChainBytes(disk.Path));

                    var baseName = Path.GetFileNameWithoutExtension(disk.FileName);
                    serveName = $"{baseName}-merged.vhdx";
                    servePath = Path.Combine(tempDir, $"disk{disk.DiskIndex}-{serveName}");
                    await FlattenDifferencingDiskAsync(disk.Path, servePath, ct);

                    serveSize = new FileInfo(servePath).Length;
                    wasFlattened = true;
                }

                entries.Add(new HyperVExportSessionStore.ExportDiskEntry(
                    SessionId: sessionId,
                    Token: HyperVExportSessionStore.GenerateToken(32),
                    DiskIndex: disk.DiskIndex,
                    FilePath: servePath,
                    FileName: serveName,
                    FileSizeBytes: serveSize,
                    VirtualSizeBytes: disk.VirtualSizeBytes,
                    VhdFormat: wasFlattened ? "VHDX" : disk.VhdFormat,
                    IsTemporaryFile: wasFlattened));
            }
        }
        catch
        {
            if (!string.IsNullOrWhiteSpace(tempDir) && Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
            throw;
        }

        var session = _exportSessions.RegisterSession(vmGuid, tempDir, entries);
        return new HyperVExportSessionResponse
        {
            SessionId = session.SessionId,
            ExpiresAtUtc = session.ExpiresAtUtc,
            Disks = session.Disks.Select(d => new HyperVExportDiskItem
            {
                DiskIndex = d.DiskIndex,
                Token = d.Token,
                FileName = d.FileName,
                SourcePath = d.FilePath,
                FileSizeBytes = d.FileSizeBytes,
                VirtualSizeBytes = d.VirtualSizeBytes,
                VhdFormat = d.VhdFormat,
                WasFlattened = d.IsTemporaryFile
            }).ToList()
        };
    }

    public bool CloseExportSession(string sessionId) => _exportSessions.CloseSession(sessionId);

    private static string CreateSessionTempDirectory(string? customRoot, string sessionId)
    {
        var root = string.IsNullOrWhiteSpace(customRoot)
            ? Path.Combine(Path.GetTempPath(), "eazyhost-export")
            : customRoot.Trim();
        var dir = Path.Combine(root, sessionId);
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static long CalculateChainBytes(string diskPath)
    {
        var fi = new FileInfo(diskPath);
        return fi.Exists ? fi.Length * 2L : 0L;
    }

    private static void EnsureSufficientTempSpace(string tempDir, long estimatedNeededBytes)
    {
        var root = Path.GetPathRoot(Path.GetFullPath(tempDir));
        if (string.IsNullOrWhiteSpace(root)) return;

        var drive = new DriveInfo(root);
        var required = estimatedNeededBytes + (2L * 1024 * 1024 * 1024);
        if (drive.AvailableFreeSpace < required)
        {
            var freeGb = drive.AvailableFreeSpace / (1024.0 * 1024 * 1024);
            var needGb = required / (1024.0 * 1024 * 1024);
            throw new IOException($"Insufficient free space on Hyper-V temp drive '{root}' to flatten checkpoint disk (available: {freeGb:F1} GB, required: ~{needGb:F1} GB).");
        }
    }

    private static async Task FlattenDifferencingDiskAsync(string sourcePath, string destinationPath, CancellationToken ct)
    {
        var src = PowerShellRunner.PsEscape(sourcePath);
        var dst = PowerShellRunner.PsEscape(destinationPath);
        var ps = $"Convert-VHD -Path '{src}' -DestinationPath '{dst}' -VHDType Dynamic";
        await PowerShellRunner.RunAsync(ps, ct);
    }
}
