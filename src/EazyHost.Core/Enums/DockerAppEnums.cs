namespace EazyHost.Core.Enums;

public enum DockerAppVariableType
{
    String = 0,
    Secret = 1,
    Port = 2,
    Domain = 3,
    Select = 4,
    Boolean = 5,
    Path = 6
}

public enum DockerAppStatus
{
    Pending = 0,
    Deploying = 1,
    Running = 2,
    Partial = 3,
    Stopped = 4,
    Error = 5,
    Deleting = 6,
    Deleted = 7
}

public enum DockerReverseProxyType
{
    None = 0,
    Traefik = 1,
    Caddy = 2,
    NginxProxyManager = 3
}

public enum DockerAppJobAction
{
    Deploy = 0,
    Start = 1,
    Stop = 2,
    Restart = 3,
    Upgrade = 4,
    ApplyConfig = 5,
    Uninstall = 6
}

