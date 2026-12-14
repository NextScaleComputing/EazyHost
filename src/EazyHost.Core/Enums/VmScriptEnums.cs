namespace EazyHost.Core.Enums;

public enum VmScriptPostActionType
{
    None = 0,
    RegisterDockerHost = 1
}

public enum VmScriptTriggerSource
{
    Deploy = 0,
    OnDemand = 1
}

public enum VmScriptExecutionStatus
{
    Queued = 0,
    WaitingForSsh = 1,
    Running = 2,
    Completed = 3,
    Failed = 4
}
