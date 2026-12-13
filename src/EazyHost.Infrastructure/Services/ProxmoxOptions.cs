namespace EazyHost.Infrastructure.Services;

public class ProxmoxOptions
{
    public const string SectionName = "Proxmox";
    public bool UseMockProxmox { get; set; } = true;
    public List<ProxmoxSeedNode> SeedNodes { get; set; } = new();
}

public class ProxmoxSeedNode
{
    public string Name { get; set; } = string.Empty;
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 8006;
    public string NodeName { get; set; } = "pve";
    public string? Username { get; set; }
    public string? Password { get; set; }
    public string? ApiTokenId { get; set; }
    public string? ApiTokenSecret { get; set; }
    public string StoragePool { get; set; } = "MAIN_POOL";
    public string BridgeName { get; set; } = "vmbr0";
    public int VmIdStart { get; set; } = 200;
    public int VmIdEnd { get; set; } = 999;
    public bool IgnoreSslErrors { get; set; } = true;
}
