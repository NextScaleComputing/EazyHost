using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace EazyHost.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AlertChannels",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    ChannelType = table.Column<int>(type: "integer", nullable: false),
                    EncryptedWebhookUrl = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    EncryptedSigningSecret = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    MinSeverity = table.Column<int>(type: "integer", nullable: false),
                    NotifyOnResolved = table.Column<bool>(type: "boolean", nullable: false),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    LastDeliveredAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastError = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AlertChannels", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AlertRules",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    RuleType = table.Column<int>(type: "integer", nullable: false),
                    Severity = table.Column<int>(type: "integer", nullable: false),
                    ThresholdPercent = table.Column<double>(type: "double precision", nullable: true),
                    HysteresisPercent = table.Column<double>(type: "double precision", nullable: false),
                    ConsecutiveFailuresRequired = table.Column<int>(type: "integer", nullable: false),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AlertRules", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AspNetRoles",
                columns: table => new
                {
                    Id = table.Column<string>(type: "text", nullable: false),
                    Name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    NormalizedName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    ConcurrencyStamp = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetRoles", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AspNetUsers",
                columns: table => new
                {
                    Id = table.Column<string>(type: "text", nullable: false),
                    FullName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    CreditBalance = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UserName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    NormalizedUserName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    Email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    NormalizedEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    EmailConfirmed = table.Column<bool>(type: "boolean", nullable: false),
                    PasswordHash = table.Column<string>(type: "text", nullable: true),
                    SecurityStamp = table.Column<string>(type: "text", nullable: true),
                    ConcurrencyStamp = table.Column<string>(type: "text", nullable: true),
                    PhoneNumber = table.Column<string>(type: "text", nullable: true),
                    PhoneNumberConfirmed = table.Column<bool>(type: "boolean", nullable: false),
                    TwoFactorEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    LockoutEnd = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LockoutEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    AccessFailedCount = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetUsers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DockerRegistries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    ServerUrl = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    Username = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    EncryptedPassword = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DockerRegistries", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "OAuthServers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Slug = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ProviderType = table.Column<int>(type: "integer", nullable: false),
                    TenantId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    ClientId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    ClientSecretEncrypted = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    DiscoveryUrl = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    AuthorizationEndpoint = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    TokenEndpoint = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    UserInfoEndpoint = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    Scopes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    UsePkce = table.Column<bool>(type: "boolean", nullable: false),
                    EmailClaim = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    NameClaim = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    SubjectClaim = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    AutoCreateUsers = table.Column<bool>(type: "boolean", nullable: false),
                    DefaultRole = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    AllowedDomains = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    DisplayOrder = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OAuthServers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ProxmoxClusters",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Slug = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    HypervisorType = table.Column<int>(type: "integer", nullable: false),
                    Location = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProxmoxClusters", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "StorageNas",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Vendor = table.Column<int>(type: "integer", nullable: false),
                    Host = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    Port = table.Column<int>(type: "integer", nullable: false),
                    UseHttps = table.Column<bool>(type: "boolean", nullable: false),
                    IgnoreSslErrors = table.Column<bool>(type: "boolean", nullable: false),
                    Username = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    Password = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    ApiKey = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    Location = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StorageNas", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SystemLogs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Level = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Category = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Action = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Message = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Details = table.Column<string>(type: "text", nullable: true),
                    UserId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    UserName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    EntityType = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    EntityId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    HttpMethod = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: true),
                    RequestPath = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    StatusCode = table.Column<int>(type: "integer", nullable: true),
                    DurationMs = table.Column<int>(type: "integer", nullable: true),
                    IpAddress = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Source = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SystemLogs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "VmPlans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Slug = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "text", nullable: false),
                    CpuCores = table.Column<int>(type: "integer", nullable: false),
                    MemoryMb = table.Column<int>(type: "integer", nullable: false),
                    DiskGb = table.Column<int>(type: "integer", nullable: false),
                    BandwidthGb = table.Column<int>(type: "integer", nullable: false),
                    MonthlyPrice = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    IsPopular = table.Column<bool>(type: "boolean", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VmPlans", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "VmProvisioningScripts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    Slug = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Category = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    IconKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    TimeoutSeconds = table.Column<int>(type: "integer", nullable: false),
                    PostActionType = table.Column<int>(type: "integer", nullable: false),
                    VariablesJson = table.Column<string>(type: "text", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    IsSystemSeeded = table.Column<bool>(type: "boolean", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VmProvisioningScripts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AlertIncidents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AlertRuleId = table.Column<Guid>(type: "uuid", nullable: true),
                    RuleType = table.Column<int>(type: "integer", nullable: false),
                    Severity = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    TargetType = table.Column<int>(type: "integer", nullable: false),
                    TargetId = table.Column<Guid>(type: "uuid", nullable: false),
                    TargetName = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    TargetUserId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Message = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    CurrentValue = table.Column<double>(type: "double precision", nullable: true),
                    ThresholdValue = table.Column<double>(type: "double precision", nullable: true),
                    DeduplicationKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    OpenedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastSeenAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    AcknowledgedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    AcknowledgedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    ResolvedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ResolvedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    OpenNotificationSent = table.Column<bool>(type: "boolean", nullable: false),
                    ResolvedNotificationSent = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AlertIncidents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AlertIncidents_AlertRules_AlertRuleId",
                        column: x => x.AlertRuleId,
                        principalTable: "AlertRules",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "AspNetRoleClaims",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RoleId = table.Column<string>(type: "text", nullable: false),
                    ClaimType = table.Column<string>(type: "text", nullable: true),
                    ClaimValue = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetRoleClaims", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AspNetRoleClaims_AspNetRoles_RoleId",
                        column: x => x.RoleId,
                        principalTable: "AspNetRoles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AspNetUserClaims",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserId = table.Column<string>(type: "text", nullable: false),
                    ClaimType = table.Column<string>(type: "text", nullable: true),
                    ClaimValue = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetUserClaims", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AspNetUserClaims_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AspNetUserLogins",
                columns: table => new
                {
                    LoginProvider = table.Column<string>(type: "text", nullable: false),
                    ProviderKey = table.Column<string>(type: "text", nullable: false),
                    ProviderDisplayName = table.Column<string>(type: "text", nullable: true),
                    UserId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetUserLogins", x => new { x.LoginProvider, x.ProviderKey });
                    table.ForeignKey(
                        name: "FK_AspNetUserLogins_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AspNetUserRoles",
                columns: table => new
                {
                    UserId = table.Column<string>(type: "text", nullable: false),
                    RoleId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetUserRoles", x => new { x.UserId, x.RoleId });
                    table.ForeignKey(
                        name: "FK_AspNetUserRoles_AspNetRoles_RoleId",
                        column: x => x.RoleId,
                        principalTable: "AspNetRoles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AspNetUserRoles_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AspNetUserTokens",
                columns: table => new
                {
                    UserId = table.Column<string>(type: "text", nullable: false),
                    LoginProvider = table.Column<string>(type: "text", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    Value = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetUserTokens", x => new { x.UserId, x.LoginProvider, x.Name });
                    table.ForeignKey(
                        name: "FK_AspNetUserTokens_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "McpApiKeys",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    KeyPrefix = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    KeyHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Scope = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastUsedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastUsedIp = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RevokedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_McpApiKeys", x => x.Id);
                    table.ForeignKey(
                        name: "FK_McpApiKeys_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Projects",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Slug = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Code = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: true),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedByUserId = table.Column<string>(type: "text", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Projects", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Projects_AspNetUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "WalletTransactions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<string>(type: "text", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    BalanceAfter = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Type = table.Column<int>(type: "integer", nullable: false),
                    Description = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WalletTransactions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WalletTransactions_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DockerAppTemplates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Slug = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Category = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    IconKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    IconUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Version = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ComposeYaml = table.Column<string>(type: "text", nullable: false),
                    SourceUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    DefaultRegistryId = table.Column<Guid>(type: "uuid", nullable: true),
                    SupportsReverseProxy = table.Column<bool>(type: "boolean", nullable: false),
                    DefaultServiceName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    DefaultContainerPort = table.Column<int>(type: "integer", nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DockerAppTemplates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DockerAppTemplates_DockerRegistries_DefaultRegistryId",
                        column: x => x.DefaultRegistryId,
                        principalTable: "DockerRegistries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "ClusterUserAccesses",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProxmoxClusterId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<string>(type: "text", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClusterUserAccesses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ClusterUserAccesses_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ClusterUserAccesses_ProxmoxClusters_ProxmoxClusterId",
                        column: x => x.ProxmoxClusterId,
                        principalTable: "ProxmoxClusters",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "IpGroups",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    NetworkCidr = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CidrPrefix = table.Column<int>(type: "integer", nullable: false),
                    Gateway = table.Column<string>(type: "character varying(45)", maxLength: 45, nullable: false),
                    VlanId = table.Column<int>(type: "integer", nullable: true),
                    DnsServers = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ProxmoxClusterId = table.Column<Guid>(type: "uuid", nullable: true),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IpGroups", x => x.Id);
                    table.ForeignKey(
                        name: "FK_IpGroups_ProxmoxClusters_ProxmoxClusterId",
                        column: x => x.ProxmoxClusterId,
                        principalTable: "ProxmoxClusters",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "OsTemplates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProxmoxClusterId = table.Column<Guid>(type: "uuid", nullable: true),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Slug = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "text", nullable: false),
                    ProxmoxTemplateVmId = table.Column<int>(type: "integer", nullable: false),
                    TemplatePath = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    DefaultUsername = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    IconKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    OsFamily = table.Column<int>(type: "integer", nullable: false),
                    OsVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Edition = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ProvisioningMethod = table.Column<int>(type: "integer", nullable: false),
                    MinCpuCores = table.Column<int>(type: "integer", nullable: false),
                    MinMemoryMb = table.Column<int>(type: "integer", nullable: false),
                    MinDiskGb = table.Column<int>(type: "integer", nullable: false),
                    LicenseMonthlyPrice = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OsTemplates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OsTemplates_ProxmoxClusters_ProxmoxClusterId",
                        column: x => x.ProxmoxClusterId,
                        principalTable: "ProxmoxClusters",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ProxmoxNodes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProxmoxClusterId = table.Column<Guid>(type: "uuid", nullable: true),
                    HypervisorType = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Host = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    Port = table.Column<int>(type: "integer", nullable: false),
                    NodeName = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Username = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    Password = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    ApiTokenId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ApiTokenSecret = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    StoragePool = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    BridgeName = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    VmIdStart = table.Column<int>(type: "integer", nullable: false),
                    VmIdEnd = table.Column<int>(type: "integer", nullable: false),
                    IgnoreSslErrors = table.Column<bool>(type: "boolean", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    DockerAgentUrl = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    DockerStacksPath = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    DockerPortRangeStart = table.Column<int>(type: "integer", nullable: false),
                    DockerPortRangeEnd = table.Column<int>(type: "integer", nullable: false),
                    DockerReverseProxy = table.Column<int>(type: "integer", nullable: false),
                    DockerBaseDomain = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    DockerProxyNetwork = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    SshPort = table.Column<int>(type: "integer", nullable: false),
                    SshUsername = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    EncryptedSshPassword = table.Column<string>(type: "text", nullable: true),
                    EncryptedSshPrivateKey = table.Column<string>(type: "text", nullable: true),
                    MigrationStagingPath = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    LastKnownOnline = table.Column<bool>(type: "boolean", nullable: true),
                    LastHealthCheckUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastCpuUsagePercent = table.Column<double>(type: "double precision", nullable: true),
                    LastMemoryUsagePercent = table.Column<double>(type: "double precision", nullable: true),
                    LastStorageUsagePercent = table.Column<double>(type: "double precision", nullable: true),
                    LastHealthError = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ConsecutiveHealthFailures = table.Column<int>(type: "integer", nullable: false),
                    AlertsMutedUntilUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProxmoxNodes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProxmoxNodes_ProxmoxClusters_ProxmoxClusterId",
                        column: x => x.ProxmoxClusterId,
                        principalTable: "ProxmoxClusters",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ClusterStorageLinks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    StorageNasId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProxmoxClusterId = table.Column<Guid>(type: "uuid", nullable: false),
                    StorageName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Protocol = table.Column<int>(type: "integer", nullable: false),
                    ExportPath = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    ContentTypes = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ShareUsername = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    SharePassword = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    IsMountedOnHypervisor = table.Column<bool>(type: "boolean", nullable: false),
                    LastAttachedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClusterStorageLinks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ClusterStorageLinks_ProxmoxClusters_ProxmoxClusterId",
                        column: x => x.ProxmoxClusterId,
                        principalTable: "ProxmoxClusters",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ClusterStorageLinks_StorageNas_StorageNasId",
                        column: x => x.StorageNasId,
                        principalTable: "StorageNas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "VmProvisioningScriptVariants",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ScriptId = table.Column<Guid>(type: "uuid", nullable: false),
                    DistroKey = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ScriptBody = table.Column<string>(type: "text", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VmProvisioningScriptVariants", x => x.Id);
                    table.ForeignKey(
                        name: "FK_VmProvisioningScriptVariants_VmProvisioningScripts_ScriptId",
                        column: x => x.ScriptId,
                        principalTable: "VmProvisioningScripts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ProjectMembers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<string>(type: "text", nullable: false),
                    Role = table.Column<int>(type: "integer", nullable: false),
                    JoinedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProjectMembers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProjectMembers_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ProjectMembers_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DockerAppVariables",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DockerAppTemplateId = table.Column<Guid>(type: "uuid", nullable: false),
                    Key = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Label = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Type = table.Column<int>(type: "integer", nullable: false),
                    DefaultValue = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    OptionsJson = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    IsRequired = table.Column<bool>(type: "boolean", nullable: false),
                    AutoGenerate = table.Column<bool>(type: "boolean", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DockerAppVariables", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DockerAppVariables_DockerAppTemplates_DockerAppTemplateId",
                        column: x => x.DockerAppTemplateId,
                        principalTable: "DockerAppTemplates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DockerAppInstances",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    DockerHostNodeId = table.Column<Guid>(type: "uuid", nullable: false),
                    TemplateId = table.Column<Guid>(type: "uuid", nullable: true),
                    RegistryId = table.Column<Guid>(type: "uuid", nullable: true),
                    DeployedByUserId = table.Column<string>(type: "text", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    StackSlug = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    ComposeYamlSnapshot = table.Column<string>(type: "text", nullable: false),
                    EncryptedEnvJson = table.Column<string>(type: "text", nullable: false),
                    ExtraEnvRaw = table.Column<string>(type: "text", nullable: true),
                    AssignedPortsJson = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ProxyEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    DomainName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    LastError = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    DeployedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DockerAppInstances", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DockerAppInstances_AspNetUsers_DeployedByUserId",
                        column: x => x.DeployedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DockerAppInstances_DockerAppTemplates_TemplateId",
                        column: x => x.TemplateId,
                        principalTable: "DockerAppTemplates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_DockerAppInstances_DockerRegistries_RegistryId",
                        column: x => x.RegistryId,
                        principalTable: "DockerRegistries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_DockerAppInstances_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DockerAppInstances_ProxmoxNodes_DockerHostNodeId",
                        column: x => x.DockerHostNodeId,
                        principalTable: "ProxmoxNodes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "NodeHealthSnapshots",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProxmoxNodeId = table.Column<Guid>(type: "uuid", nullable: false),
                    IsOnline = table.Column<bool>(type: "boolean", nullable: false),
                    CpuUsagePercent = table.Column<double>(type: "double precision", nullable: false),
                    MemoryUsagePercent = table.Column<double>(type: "double precision", nullable: false),
                    MemoryUsedBytes = table.Column<long>(type: "bigint", nullable: false),
                    MemoryTotalBytes = table.Column<long>(type: "bigint", nullable: false),
                    StorageUsagePercent = table.Column<double>(type: "double precision", nullable: false),
                    StorageUsedBytes = table.Column<long>(type: "bigint", nullable: false),
                    StorageTotalBytes = table.Column<long>(type: "bigint", nullable: false),
                    UptimeSeconds = table.Column<long>(type: "bigint", nullable: false),
                    ErrorMessage = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    RecordedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NodeHealthSnapshots", x => x.Id);
                    table.ForeignKey(
                        name: "FK_NodeHealthSnapshots_ProxmoxNodes_ProxmoxNodeId",
                        column: x => x.ProxmoxNodeId,
                        principalTable: "ProxmoxNodes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "OsTemplateNodeReplicas",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OsTemplateId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProxmoxNodeId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProxmoxTemplateVmId = table.Column<int>(type: "integer", nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    ForceReplace = table.Column<bool>(type: "boolean", nullable: false),
                    LastError = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    SyncedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OsTemplateNodeReplicas", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OsTemplateNodeReplicas_OsTemplates_OsTemplateId",
                        column: x => x.OsTemplateId,
                        principalTable: "OsTemplates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_OsTemplateNodeReplicas_ProxmoxNodes_ProxmoxNodeId",
                        column: x => x.ProxmoxNodeId,
                        principalTable: "ProxmoxNodes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "VirtualMachines",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<string>(type: "text", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: true),
                    ProxmoxNodeId = table.Column<Guid>(type: "uuid", nullable: false),
                    VmPlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    OsTemplateId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProxmoxVmId = table.Column<int>(type: "integer", nullable: true),
                    ExternalVmId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Hostname = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    RootUsername = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    SshPublicKey = table.Column<string>(type: "text", nullable: true),
                    LastError = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    IsImported = table.Column<bool>(type: "boolean", nullable: false),
                    AlertsMutedUntilUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastStatusSyncUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VirtualMachines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_VirtualMachines_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VirtualMachines_OsTemplates_OsTemplateId",
                        column: x => x.OsTemplateId,
                        principalTable: "OsTemplates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VirtualMachines_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_VirtualMachines_ProxmoxNodes_ProxmoxNodeId",
                        column: x => x.ProxmoxNodeId,
                        principalTable: "ProxmoxNodes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VirtualMachines_VmPlans_VmPlanId",
                        column: x => x.VmPlanId,
                        principalTable: "VmPlans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DockerAppJobs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DockerAppInstanceId = table.Column<Guid>(type: "uuid", nullable: false),
                    Action = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    TriggeredByUserId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    OutputLog = table.Column<string>(type: "text", nullable: true),
                    ErrorMessage = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DockerAppJobs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DockerAppJobs_DockerAppInstances_DockerAppInstanceId",
                        column: x => x.DockerAppInstanceId,
                        principalTable: "DockerAppInstances",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "IpAddresses",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Address = table.Column<string>(type: "character varying(45)", maxLength: 45, nullable: false),
                    CidrPrefix = table.Column<int>(type: "integer", nullable: false),
                    Gateway = table.Column<string>(type: "character varying(45)", maxLength: 45, nullable: false),
                    ProxmoxClusterId = table.Column<Guid>(type: "uuid", nullable: true),
                    IpGroupId = table.Column<Guid>(type: "uuid", nullable: true),
                    ProxmoxNodeId = table.Column<Guid>(type: "uuid", nullable: true),
                    VirtualMachineId = table.Column<Guid>(type: "uuid", nullable: true),
                    IsReserved = table.Column<bool>(type: "boolean", nullable: false),
                    Notes = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IpAddresses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_IpAddresses_IpGroups_IpGroupId",
                        column: x => x.IpGroupId,
                        principalTable: "IpGroups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_IpAddresses_ProxmoxClusters_ProxmoxClusterId",
                        column: x => x.ProxmoxClusterId,
                        principalTable: "ProxmoxClusters",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_IpAddresses_ProxmoxNodes_ProxmoxNodeId",
                        column: x => x.ProxmoxNodeId,
                        principalTable: "ProxmoxNodes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_IpAddresses_VirtualMachines_VirtualMachineId",
                        column: x => x.VirtualMachineId,
                        principalTable: "VirtualMachines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "Orders",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrderNumber = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    UserId = table.Column<string>(type: "text", nullable: false),
                    VmPlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    VirtualMachineId = table.Column<Guid>(type: "uuid", nullable: true),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Orders", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Orders_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Orders_VirtualMachines_VirtualMachineId",
                        column: x => x.VirtualMachineId,
                        principalTable: "VirtualMachines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Orders_VmPlans_VmPlanId",
                        column: x => x.VmPlanId,
                        principalTable: "VmPlans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProvisioningJobs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    VirtualMachineId = table.Column<Guid>(type: "uuid", nullable: false),
                    JobType = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    ProxmoxUpid = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    PayloadJson = table.Column<string>(type: "text", nullable: true),
                    ErrorMessage = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CompletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProvisioningJobs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProvisioningJobs_VirtualMachines_VirtualMachineId",
                        column: x => x.VirtualMachineId,
                        principalTable: "VirtualMachines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "VirtualMachineShares",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    VirtualMachineId = table.Column<Guid>(type: "uuid", nullable: false),
                    SharedWithUserId = table.Column<string>(type: "text", nullable: false),
                    Permission = table.Column<int>(type: "integer", nullable: false),
                    SharedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VirtualMachineShares", x => x.Id);
                    table.ForeignKey(
                        name: "FK_VirtualMachineShares_AspNetUsers_SharedWithUserId",
                        column: x => x.SharedWithUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_VirtualMachineShares_VirtualMachines_VirtualMachineId",
                        column: x => x.VirtualMachineId,
                        principalTable: "VirtualMachines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "VmMigrationJobs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SourceNodeId = table.Column<Guid>(type: "uuid", nullable: false),
                    SourceVirtualMachineId = table.Column<Guid>(type: "uuid", nullable: true),
                    SourceExternalVmId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SourceVmName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    TargetNodeId = table.Column<Guid>(type: "uuid", nullable: false),
                    TargetVirtualMachineId = table.Column<Guid>(type: "uuid", nullable: true),
                    TargetProxmoxVmId = table.Column<int>(type: "integer", nullable: true),
                    TargetVmName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    TargetStorage = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    TargetBridge = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    TargetVlanTag = table.Column<int>(type: "integer", nullable: true),
                    StagingPath = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    GuestProfile = table.Column<int>(type: "integer", nullable: false),
                    PreserveMacAddress = table.Column<bool>(type: "boolean", nullable: false),
                    AutoStartTarget = table.Column<bool>(type: "boolean", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: true),
                    OverrideCpuCores = table.Column<int>(type: "integer", nullable: true),
                    OverrideMemoryMb = table.Column<int>(type: "integer", nullable: true),
                    SourceGeneration = table.Column<int>(type: "integer", nullable: false),
                    ResolvedCpuCores = table.Column<int>(type: "integer", nullable: false),
                    ResolvedMemoryMb = table.Column<int>(type: "integer", nullable: false),
                    SourceSecureBoot = table.Column<bool>(type: "boolean", nullable: false),
                    SourceTpmEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    Stage = table.Column<int>(type: "integer", nullable: false),
                    StatusMessage = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ProgressPercent = table.Column<int>(type: "integer", nullable: false),
                    CurrentDiskIndex = table.Column<int>(type: "integer", nullable: false),
                    TotalDiskCount = table.Column<int>(type: "integer", nullable: false),
                    BytesTransferred = table.Column<long>(type: "bigint", nullable: false),
                    TotalBytes = table.Column<long>(type: "bigint", nullable: false),
                    TransferRateMbps = table.Column<double>(type: "double precision", nullable: false),
                    CancelRequested = table.Column<bool>(type: "boolean", nullable: false),
                    ExportSessionId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    TriggeredByUserId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    LogOutput = table.Column<string>(type: "text", nullable: true),
                    ErrorMessage = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CompletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VmMigrationJobs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_VmMigrationJobs_AspNetUsers_TriggeredByUserId",
                        column: x => x.TriggeredByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_VmMigrationJobs_ProxmoxNodes_SourceNodeId",
                        column: x => x.SourceNodeId,
                        principalTable: "ProxmoxNodes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VmMigrationJobs_ProxmoxNodes_TargetNodeId",
                        column: x => x.TargetNodeId,
                        principalTable: "ProxmoxNodes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VmMigrationJobs_VirtualMachines_SourceVirtualMachineId",
                        column: x => x.SourceVirtualMachineId,
                        principalTable: "VirtualMachines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_VmMigrationJobs_VirtualMachines_TargetVirtualMachineId",
                        column: x => x.TargetVirtualMachineId,
                        principalTable: "VirtualMachines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "VmScriptExecutions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    VirtualMachineId = table.Column<Guid>(type: "uuid", nullable: false),
                    ScriptId = table.Column<Guid>(type: "uuid", nullable: true),
                    ScriptNameSnapshot = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    DetectedDistro = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    TriggerSource = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    TargetHost = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    SshPort = table.Column<int>(type: "integer", nullable: false),
                    SshUsername = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    EncryptedCredentialsJson = table.Column<string>(type: "text", nullable: true),
                    VariablesJson = table.Column<string>(type: "text", nullable: true),
                    OutputLog = table.Column<string>(type: "text", nullable: true),
                    ExitCode = table.Column<int>(type: "integer", nullable: true),
                    ErrorMessage = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    TriggeredByUserId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CompletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VmScriptExecutions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_VmScriptExecutions_VirtualMachines_VirtualMachineId",
                        column: x => x.VirtualMachineId,
                        principalTable: "VirtualMachines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_VmScriptExecutions_VmProvisioningScripts_ScriptId",
                        column: x => x.ScriptId,
                        principalTable: "VmProvisioningScripts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AlertIncidents_AlertRuleId",
                table: "AlertIncidents",
                column: "AlertRuleId");

            migrationBuilder.CreateIndex(
                name: "IX_AlertIncidents_DeduplicationKey_Status",
                table: "AlertIncidents",
                columns: new[] { "DeduplicationKey", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_AlertIncidents_Status_OpenedAtUtc",
                table: "AlertIncidents",
                columns: new[] { "Status", "OpenedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AlertIncidents_TargetType_TargetId",
                table: "AlertIncidents",
                columns: new[] { "TargetType", "TargetId" });

            migrationBuilder.CreateIndex(
                name: "IX_AlertIncidents_TargetUserId",
                table: "AlertIncidents",
                column: "TargetUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AlertRules_RuleType",
                table: "AlertRules",
                column: "RuleType");

            migrationBuilder.CreateIndex(
                name: "IX_AspNetRoleClaims_RoleId",
                table: "AspNetRoleClaims",
                column: "RoleId");

            migrationBuilder.CreateIndex(
                name: "RoleNameIndex",
                table: "AspNetRoles",
                column: "NormalizedName",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUserClaims_UserId",
                table: "AspNetUserClaims",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUserLogins_UserId",
                table: "AspNetUserLogins",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUserRoles_RoleId",
                table: "AspNetUserRoles",
                column: "RoleId");

            migrationBuilder.CreateIndex(
                name: "EmailIndex",
                table: "AspNetUsers",
                column: "NormalizedEmail");

            migrationBuilder.CreateIndex(
                name: "UserNameIndex",
                table: "AspNetUsers",
                column: "NormalizedUserName",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ClusterStorageLinks_ProxmoxClusterId",
                table: "ClusterStorageLinks",
                column: "ProxmoxClusterId");

            migrationBuilder.CreateIndex(
                name: "IX_ClusterStorageLinks_StorageNasId",
                table: "ClusterStorageLinks",
                column: "StorageNasId");

            migrationBuilder.CreateIndex(
                name: "IX_ClusterUserAccesses_ProxmoxClusterId_UserId",
                table: "ClusterUserAccesses",
                columns: new[] { "ProxmoxClusterId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ClusterUserAccesses_UserId",
                table: "ClusterUserAccesses",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_DockerAppInstances_DeployedByUserId",
                table: "DockerAppInstances",
                column: "DeployedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_DockerAppInstances_DockerHostNodeId_StackSlug",
                table: "DockerAppInstances",
                columns: new[] { "DockerHostNodeId", "StackSlug" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DockerAppInstances_ProjectId",
                table: "DockerAppInstances",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_DockerAppInstances_RegistryId",
                table: "DockerAppInstances",
                column: "RegistryId");

            migrationBuilder.CreateIndex(
                name: "IX_DockerAppInstances_TemplateId",
                table: "DockerAppInstances",
                column: "TemplateId");

            migrationBuilder.CreateIndex(
                name: "IX_DockerAppJobs_DockerAppInstanceId",
                table: "DockerAppJobs",
                column: "DockerAppInstanceId");

            migrationBuilder.CreateIndex(
                name: "IX_DockerAppTemplates_DefaultRegistryId",
                table: "DockerAppTemplates",
                column: "DefaultRegistryId");

            migrationBuilder.CreateIndex(
                name: "IX_DockerAppTemplates_Slug",
                table: "DockerAppTemplates",
                column: "Slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DockerAppVariables_DockerAppTemplateId_Key",
                table: "DockerAppVariables",
                columns: new[] { "DockerAppTemplateId", "Key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_IpAddresses_Address",
                table: "IpAddresses",
                column: "Address",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_IpAddresses_IpGroupId",
                table: "IpAddresses",
                column: "IpGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_IpAddresses_ProxmoxClusterId",
                table: "IpAddresses",
                column: "ProxmoxClusterId");

            migrationBuilder.CreateIndex(
                name: "IX_IpAddresses_ProxmoxNodeId",
                table: "IpAddresses",
                column: "ProxmoxNodeId");

            migrationBuilder.CreateIndex(
                name: "IX_IpAddresses_VirtualMachineId",
                table: "IpAddresses",
                column: "VirtualMachineId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_IpGroups_ProxmoxClusterId",
                table: "IpGroups",
                column: "ProxmoxClusterId");

            migrationBuilder.CreateIndex(
                name: "IX_McpApiKeys_KeyHash",
                table: "McpApiKeys",
                column: "KeyHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_McpApiKeys_UserId_IsActive",
                table: "McpApiKeys",
                columns: new[] { "UserId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_NodeHealthSnapshots_ProxmoxNodeId_RecordedAtUtc",
                table: "NodeHealthSnapshots",
                columns: new[] { "ProxmoxNodeId", "RecordedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_NodeHealthSnapshots_RecordedAtUtc",
                table: "NodeHealthSnapshots",
                column: "RecordedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_OAuthServers_Slug",
                table: "OAuthServers",
                column: "Slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Orders_OrderNumber",
                table: "Orders",
                column: "OrderNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Orders_UserId",
                table: "Orders",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_Orders_VirtualMachineId",
                table: "Orders",
                column: "VirtualMachineId");

            migrationBuilder.CreateIndex(
                name: "IX_Orders_VmPlanId",
                table: "Orders",
                column: "VmPlanId");

            migrationBuilder.CreateIndex(
                name: "IX_OsTemplateNodeReplicas_OsTemplateId_ProxmoxNodeId",
                table: "OsTemplateNodeReplicas",
                columns: new[] { "OsTemplateId", "ProxmoxNodeId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OsTemplateNodeReplicas_ProxmoxNodeId",
                table: "OsTemplateNodeReplicas",
                column: "ProxmoxNodeId");

            migrationBuilder.CreateIndex(
                name: "IX_OsTemplates_ProxmoxClusterId_Slug",
                table: "OsTemplates",
                columns: new[] { "ProxmoxClusterId", "Slug" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProjectMembers_ProjectId_UserId",
                table: "ProjectMembers",
                columns: new[] { "ProjectId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProjectMembers_UserId",
                table: "ProjectMembers",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_Projects_CreatedByUserId",
                table: "Projects",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Projects_Slug",
                table: "Projects",
                column: "Slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProvisioningJobs_VirtualMachineId",
                table: "ProvisioningJobs",
                column: "VirtualMachineId");

            migrationBuilder.CreateIndex(
                name: "IX_ProxmoxClusters_Slug",
                table: "ProxmoxClusters",
                column: "Slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProxmoxNodes_ProxmoxClusterId",
                table: "ProxmoxNodes",
                column: "ProxmoxClusterId");

            migrationBuilder.CreateIndex(
                name: "IX_SystemLogs_Category_CreatedAtUtc",
                table: "SystemLogs",
                columns: new[] { "Category", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_SystemLogs_CreatedAtUtc",
                table: "SystemLogs",
                column: "CreatedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_SystemLogs_Level_CreatedAtUtc",
                table: "SystemLogs",
                columns: new[] { "Level", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_SystemLogs_UserId_CreatedAtUtc",
                table: "SystemLogs",
                columns: new[] { "UserId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_VirtualMachines_OsTemplateId",
                table: "VirtualMachines",
                column: "OsTemplateId");

            migrationBuilder.CreateIndex(
                name: "IX_VirtualMachines_ProjectId",
                table: "VirtualMachines",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_VirtualMachines_ProxmoxNodeId",
                table: "VirtualMachines",
                column: "ProxmoxNodeId");

            migrationBuilder.CreateIndex(
                name: "IX_VirtualMachines_UserId",
                table: "VirtualMachines",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_VirtualMachines_VmPlanId",
                table: "VirtualMachines",
                column: "VmPlanId");

            migrationBuilder.CreateIndex(
                name: "IX_VirtualMachineShares_SharedWithUserId",
                table: "VirtualMachineShares",
                column: "SharedWithUserId");

            migrationBuilder.CreateIndex(
                name: "IX_VirtualMachineShares_VirtualMachineId_SharedWithUserId",
                table: "VirtualMachineShares",
                columns: new[] { "VirtualMachineId", "SharedWithUserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VmMigrationJobs_SourceNodeId",
                table: "VmMigrationJobs",
                column: "SourceNodeId");

            migrationBuilder.CreateIndex(
                name: "IX_VmMigrationJobs_SourceVirtualMachineId_CreatedAt",
                table: "VmMigrationJobs",
                columns: new[] { "SourceVirtualMachineId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_VmMigrationJobs_Status_CreatedAt",
                table: "VmMigrationJobs",
                columns: new[] { "Status", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_VmMigrationJobs_TargetNodeId",
                table: "VmMigrationJobs",
                column: "TargetNodeId");

            migrationBuilder.CreateIndex(
                name: "IX_VmMigrationJobs_TargetVirtualMachineId",
                table: "VmMigrationJobs",
                column: "TargetVirtualMachineId");

            migrationBuilder.CreateIndex(
                name: "IX_VmMigrationJobs_TriggeredByUserId",
                table: "VmMigrationJobs",
                column: "TriggeredByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_VmPlans_Slug",
                table: "VmPlans",
                column: "Slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VmProvisioningScripts_Slug",
                table: "VmProvisioningScripts",
                column: "Slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VmProvisioningScriptVariants_ScriptId_DistroKey",
                table: "VmProvisioningScriptVariants",
                columns: new[] { "ScriptId", "DistroKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VmScriptExecutions_ScriptId",
                table: "VmScriptExecutions",
                column: "ScriptId");

            migrationBuilder.CreateIndex(
                name: "IX_VmScriptExecutions_Status_CreatedAt",
                table: "VmScriptExecutions",
                columns: new[] { "Status", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_VmScriptExecutions_VirtualMachineId_CreatedAt",
                table: "VmScriptExecutions",
                columns: new[] { "VirtualMachineId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_WalletTransactions_UserId",
                table: "WalletTransactions",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AlertChannels");

            migrationBuilder.DropTable(
                name: "AlertIncidents");

            migrationBuilder.DropTable(
                name: "AspNetRoleClaims");

            migrationBuilder.DropTable(
                name: "AspNetUserClaims");

            migrationBuilder.DropTable(
                name: "AspNetUserLogins");

            migrationBuilder.DropTable(
                name: "AspNetUserRoles");

            migrationBuilder.DropTable(
                name: "AspNetUserTokens");

            migrationBuilder.DropTable(
                name: "ClusterStorageLinks");

            migrationBuilder.DropTable(
                name: "ClusterUserAccesses");

            migrationBuilder.DropTable(
                name: "DockerAppJobs");

            migrationBuilder.DropTable(
                name: "DockerAppVariables");

            migrationBuilder.DropTable(
                name: "IpAddresses");

            migrationBuilder.DropTable(
                name: "McpApiKeys");

            migrationBuilder.DropTable(
                name: "NodeHealthSnapshots");

            migrationBuilder.DropTable(
                name: "OAuthServers");

            migrationBuilder.DropTable(
                name: "Orders");

            migrationBuilder.DropTable(
                name: "OsTemplateNodeReplicas");

            migrationBuilder.DropTable(
                name: "ProjectMembers");

            migrationBuilder.DropTable(
                name: "ProvisioningJobs");

            migrationBuilder.DropTable(
                name: "SystemLogs");

            migrationBuilder.DropTable(
                name: "VirtualMachineShares");

            migrationBuilder.DropTable(
                name: "VmMigrationJobs");

            migrationBuilder.DropTable(
                name: "VmProvisioningScriptVariants");

            migrationBuilder.DropTable(
                name: "VmScriptExecutions");

            migrationBuilder.DropTable(
                name: "WalletTransactions");

            migrationBuilder.DropTable(
                name: "AlertRules");

            migrationBuilder.DropTable(
                name: "AspNetRoles");

            migrationBuilder.DropTable(
                name: "StorageNas");

            migrationBuilder.DropTable(
                name: "DockerAppInstances");

            migrationBuilder.DropTable(
                name: "IpGroups");

            migrationBuilder.DropTable(
                name: "VirtualMachines");

            migrationBuilder.DropTable(
                name: "VmProvisioningScripts");

            migrationBuilder.DropTable(
                name: "DockerAppTemplates");

            migrationBuilder.DropTable(
                name: "OsTemplates");

            migrationBuilder.DropTable(
                name: "Projects");

            migrationBuilder.DropTable(
                name: "ProxmoxNodes");

            migrationBuilder.DropTable(
                name: "VmPlans");

            migrationBuilder.DropTable(
                name: "DockerRegistries");

            migrationBuilder.DropTable(
                name: "AspNetUsers");

            migrationBuilder.DropTable(
                name: "ProxmoxClusters");
        }
    }
}
