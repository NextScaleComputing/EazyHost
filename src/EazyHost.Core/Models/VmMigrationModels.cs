using EazyHost.Core.Enums;

namespace EazyHost.Core.Models;

public class HyperVVmInspection
{
    public string VmGuid { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string HostNode { get; set; } = string.Empty;
    public string State { get; set; } = "Off";
    public int Generation { get; set; } = 2;
    public int CpuCores { get; set; } = 2;
    public int MemoryMb { get; set; } = 2048;
    public bool SecureBootEnabled { get; set; }
    public bool TpmEnabled { get; set; }
    public int CheckpointCount { get; set; }
    public string? Notes { get; set; }
    public List<HyperVDiskInspection> Disks { get; set; } = new();
    public List<HyperVNicInspection> Nics { get; set; } = new();
    public VmMigrationGuestProfile SuggestedGuestProfile { get; set; } = VmMigrationGuestProfile.WindowsSafe;

    public long TotalFileSizeBytes => Disks.Sum(d => d.FileSizeBytes);
    public long TotalVirtualSizeBytes => Disks.Sum(d => d.VirtualSizeBytes);
    public bool HasDifferencingDisks => Disks.Any(d => d.RequiresFlatten);
}

public class HyperVDiskInspection
{
    public int DiskIndex { get; set; }
    public string ControllerType { get; set; } = "SCSI";
    public int ControllerNumber { get; set; }
    public int ControllerLocation { get; set; }
    public string Path { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string VhdFormat { get; set; } = "VHDX";
    public string VhdType { get; set; } = "Dynamic";
    public long FileSizeBytes { get; set; }
    public long VirtualSizeBytes { get; set; }
    public string? ParentPath { get; set; }
    public bool RequiresFlatten { get; set; }
}

public class HyperVNicInspection
{
    public string Name { get; set; } = string.Empty;
    public string? SwitchName { get; set; }
    public string? MacAddress { get; set; }
    public int? VlanId { get; set; }
    public List<string> IpAddresses { get; set; } = new();
}

public class HyperVExportSessionRequest
{
    public bool AllowFlattenDifferencing { get; set; } = true;
    public string? TempFlattenDir { get; set; }
}

public class HyperVExportSessionResponse
{
    public string SessionId { get; set; } = string.Empty;
    public DateTime ExpiresAtUtc { get; set; }
    public List<HyperVExportDiskItem> Disks { get; set; } = new();
}

public class HyperVExportDiskItem
{
    public int DiskIndex { get; set; }
    public string Token { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string SourcePath { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public long VirtualSizeBytes { get; set; }
    public string VhdFormat { get; set; } = "VHDX";
    public bool WasFlattened { get; set; }
}

public class CreateVmMigrationRequest
{
    public Guid SourceNodeId { get; set; }
    public Guid? SourceVirtualMachineId { get; set; }
    public string SourceExternalVmId { get; set; } = string.Empty;
    public string? SourceVmName { get; set; }
    public Guid TargetNodeId { get; set; }
    public string? TargetVmName { get; set; }
    public string? TargetStorage { get; set; }
    public string? TargetBridge { get; set; }
    public int? TargetVlanTag { get; set; }
    public string? StagingPath { get; set; }
    public VmMigrationGuestProfile GuestProfile { get; set; } = VmMigrationGuestProfile.WindowsSafe;
    public bool PreserveMacAddress { get; set; }
    public bool AutoStartTarget { get; set; }
    public Guid? ProjectId { get; set; }
    public int? OverrideCpuCores { get; set; }
    public int? OverrideMemoryMb { get; set; }
}

public class BatchCreateVmMigrationRequest
{
    public Guid SourceNodeId { get; set; }
    public Guid TargetNodeId { get; set; }
    public string? TargetStorage { get; set; }
    public string? TargetBridge { get; set; }
    public int? TargetVlanTag { get; set; }
    public string? StagingPath { get; set; }
    public VmMigrationGuestProfile GuestProfile { get; set; } = VmMigrationGuestProfile.WindowsSafe;
    public bool PreserveMacAddress { get; set; }
    public bool AutoStartTarget { get; set; }
    public Guid? ProjectId { get; set; }
    public List<BatchVmSelectionItem> Vms { get; set; } = new();
}

public class BatchVmSelectionItem
{
    public string ExternalVmId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public Guid? ExistingVirtualMachineId { get; set; }
    public string? TargetVmName { get; set; }
    public VmMigrationGuestProfile? GuestProfile { get; set; }
}

public class ProxmoxSshConnectionInfo
{
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 22;
    public string Username { get; set; } = "root";
    public string? Password { get; set; }
    public string? PrivateKey { get; set; }
}
