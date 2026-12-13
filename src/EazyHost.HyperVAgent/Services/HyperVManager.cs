using System.Text.Json;
using EazyHost.Core.Models;

namespace EazyHost.HyperVAgent.Services;

public class HyperVManager
{
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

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
        return JsonSerializer.Deserialize<ProxmoxNodeStatus>(json, JsonOpts)
            ?? new ProxmoxNodeStatus { IsOnline = false, ErrorMessage = "Failed to parse host status." };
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
}
