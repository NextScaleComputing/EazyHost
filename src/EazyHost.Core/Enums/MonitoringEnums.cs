namespace EazyHost.Core.Enums;

public enum AlertRuleType
{
    NodeOffline = 0,
    NodeCpuHigh = 1,
    NodeMemoryHigh = 2,
    NodeStorageHigh = 3,
    VmUnexpectedStop = 4
}

public enum AlertSeverity
{
    Info = 0,
    Warning = 1,
    Critical = 2
}

public enum AlertIncidentStatus
{
    Open = 0,
    Acknowledged = 1,
    Resolved = 2
}

public enum AlertChannelType
{
    Discord = 0,
    Slack = 1,
    GenericWebhook = 2
}

public enum AlertTargetType
{
    Node = 0,
    VirtualMachine = 1
}
