using System.ComponentModel.DataAnnotations;
using EazyHost.Core.Enums;

namespace EazyHost.Api.Models;

public record LoginRequest([Required, EmailAddress] string Email, [Required] string Password);

public record RegisterRequest(
    [Required, StringLength(150)] string FullName,
    [Required, EmailAddress] string Email,
    [Required, StringLength(100, MinimumLength = 8)] string Password);

public record UserProfileDto(
    string Id,
    string Email,
    string FullName,
    decimal CreditBalance,
    IList<string> Roles);

public record AuthResponseDto(string Token, DateTime ExpiresAt, UserProfileDto User);

public record TopUpRequest([Range(1, 1000)] decimal Amount, string? Note = null);

public record PowerActionRequest([Required] VmPowerAction Action);

public record ShareVmRequest([Required, EmailAddress] string Email, VmSharePermission Permission = VmSharePermission.Operator);

public record VmShareDto(string UserId, string Email, string FullName, string Permission, DateTime SharedAt);

public record BulkIpImportRequest(
    [Required] int ProxmoxNodeId,
    [Required] string StartIp,
    [Required] string EndIp,
    [Range(8, 32)] int CidrPrefix,
    [Required] string Gateway);

public record VmSummaryDto(
    int Id,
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
