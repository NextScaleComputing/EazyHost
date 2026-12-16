using System.ComponentModel.DataAnnotations;
using EazyHost.Core.Enums;

namespace EazyHost.Api.Models;

public record LoginRequest([Required, EmailAddress] string Email, [Required] string Password);

public record CreateEnterpriseUserRequest(
    [Required, StringLength(150)] string FullName,
    [Required, EmailAddress] string Email,
    [Required, StringLength(100, MinimumLength = 8)] string Password,
    string Role = "Customer");

public record UserProfileDto(
    string Id,
    string Email,
    string FullName,
    IList<string> Roles);

public record AuthResponseDto(string Token, DateTime ExpiresAt, UserProfileDto User);

public record PowerActionRequest([Required] VmPowerAction Action);

public record ShareVmRequest([Required, EmailAddress] string Email, VmSharePermission Permission = VmSharePermission.Operator);

public record VmShareDto(string UserId, string Email, string FullName, string Permission, DateTime SharedAt);

public record BulkIpImportRequest(
    [Required] Guid ProxmoxNodeId,
    [Required] string StartIp,
    [Required] string EndIp,
    [Range(8, 32)] int CidrPrefix,
    [Required] string Gateway);

public record VmSummaryDto(
    Guid Id,
    int? ProxmoxVmId,
    string Hostname,
    string Status,
    string PlanName,
    int CpuCores,
    int MemoryMb,
    int DiskGb,
    string OsName,
    string NodeName,
    string? IpAddress,
    string? Gateway,
    string RootUsername,
    string? LastError,
    DateTime CreatedAt);

public record CreateOsTemplateRequest(
    Guid? ProxmoxClusterId,
    [Required, StringLength(100)] string Name,
    [Required, StringLength(100)] string Slug,
    [StringLength(500)] string? Description,
    [Range(0, 999999999)] int ProxmoxTemplateVmId,
    [StringLength(500)] string? TemplatePath,
    [StringLength(64)] string? DefaultUsername,
    [StringLength(64)] string? IconKey,
    OsFamily OsFamily = OsFamily.Linux,
    [StringLength(64)] string? OsVersion = null,
    [StringLength(100)] string? Edition = null,
    TemplateProvisioningMethod? ProvisioningMethod = null,
    [Range(1, 256)] int MinCpuCores = 1,
    [Range(128, 1048576)] int MinMemoryMb = 512,
    [Range(1, 65536)] int MinDiskGb = 10,
    [Range(0, 100000)] decimal LicenseMonthlyPrice = 0m,
    int SortOrder = 0,
    bool IsActive = true);

public record UpdateOsTemplateRequest(
    Guid? ProxmoxClusterId,
    [Required, StringLength(100)] string Name,
    [Required, StringLength(100)] string Slug,
    [StringLength(500)] string? Description,
    [Range(0, 999999999)] int ProxmoxTemplateVmId,
    [StringLength(500)] string? TemplatePath,
    [StringLength(64)] string? DefaultUsername,
    [StringLength(64)] string? IconKey,
    OsFamily OsFamily = OsFamily.Linux,
    [StringLength(64)] string? OsVersion = null,
    [StringLength(100)] string? Edition = null,
    TemplateProvisioningMethod? ProvisioningMethod = null,
    [Range(1, 256)] int MinCpuCores = 1,
    [Range(128, 1048576)] int MinMemoryMb = 512,
    [Range(1, 65536)] int MinDiskGb = 10,
    [Range(0, 100000)] decimal LicenseMonthlyPrice = 0m,
    int SortOrder = 0,
    bool? IsActive = null);

public record SetOsTemplateStatusRequest(bool? IsActive);

public record OsTemplateDto(
    Guid Id,
    Guid? ProxmoxClusterId,
    string? ClusterName,
    string Name,
    string Slug,
    string Description,
    int ProxmoxTemplateVmId,
    string? TemplatePath,
    string DefaultUsername,
    string IconKey,
    OsFamily OsFamily,
    string? OsVersion,
    string? Edition,
    TemplateProvisioningMethod ProvisioningMethod,
    int MinCpuCores,
    int MinMemoryMb,
    int MinDiskGb,
    decimal LicenseMonthlyPrice,
    bool IsActive,
    int SortOrder,
    DateTime CreatedAt,
    DateTime UpdatedAt);
