using System.ComponentModel.DataAnnotations;
using EazyHost.Core.Entities;
using EazyHost.Core.Models;

namespace EazyHost.Web.Models;

public class VmPdfExportRequest
{
    [StringLength(64)]
    public string? Username { get; set; }

    [StringLength(128)]
    public string? Password { get; set; }

    public bool UseStoredPassword { get; set; }

    [Range(1, 65535)]
    public int? Port { get; set; }

    [StringLength(120)]
    public string? PreparedFor { get; set; }

    [StringLength(1500)]
    public string? Notes { get; set; }

    public bool IncludeInfrastructure { get; set; }
}

public record VmPdfDocumentContext(
    VirtualMachine Vm,
    ProxmoxVmHardwareConfig? HardwareConfig,
    VmPdfExportRequest Options,
    string WebConsoleUrl,
    bool IsWindows,
    DateTime GeneratedAtUtc);
