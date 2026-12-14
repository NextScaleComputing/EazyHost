namespace EazyHost.Core.Enums;

public enum VmMigrationStatus
{
    Queued = 0,
    Running = 1,
    Completed = 2,
    Failed = 3,
    Cancelled = 4
}

public enum VmMigrationStage
{
    Queued = 0,
    ShuttingDownSource = 1,
    InspectingSource = 2,
    FlatteningDisks = 3,
    CheckingTargetSpace = 4,
    TransferringDisks = 5,
    ImportingDisks = 6,
    ConfiguringTargetVm = 7,
    StartingTargetVm = 8,
    CleaningUp = 9,
    Completed = 10,
    Failed = 11,
    Cancelled = 12
}

public enum VmMigrationGuestProfile
{
    WindowsSafe = 0,
    LinuxVirtIo = 1
}
