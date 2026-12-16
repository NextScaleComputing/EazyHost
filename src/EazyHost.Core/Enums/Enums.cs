namespace EazyHost.Core.Enums;

public enum VmStatus
{
    Pending = 0,
    Provisioning = 1,
    Running = 2,
    Stopped = 3,
    Rebuilding = 4,
    Deleting = 5,
    Deleted = 6,
    Error = 7,
    Migrating = 8
}

public enum ProvisioningJobType
{
    Provision = 0,
    Rebuild = 1,
    Delete = 2,
    Resize = 3,
    Snapshot = 4,
    Backup = 5,
    Migrate = 6
}

public enum TemplateReplicaStatus
{
    Queued = 0,
    Syncing = 1,
    Synced = 2,
    Failed = 3
}

public enum ProvisioningJobStatus
{
    Queued = 0,
    Running = 1,
    Completed = 2,
    Failed = 3
}

public enum WalletTransactionType
{
    TopUp = 0,
    VmPurchase = 1,
    Refund = 2,
    AdminAdjustment = 3
}

public enum OrderStatus
{
    Pending = 0,
    Paid = 1,
    Cancelled = 2,
    Refunded = 3
}

public enum VmPowerAction
{
    Start = 0,
    Stop = 1,
    Shutdown = 2,
    Reboot = 3
}

public enum VmSharePermission
{
    Viewer = 0,
    Operator = 1,
    CoAdmin = 2
}

public enum HypervisorType
{
    Proxmox = 0,
    HyperV = 1,
    ProxmoxBackupServer = 2,
    DockerHost = 3
}

public enum OsFamily
{
    Linux = 0,
    Windows = 1,
    Other = 2
}

public enum TemplateProvisioningMethod
{
    CloudInit = 0,
    CloudbaseInit = 1,
    None = 2
}
