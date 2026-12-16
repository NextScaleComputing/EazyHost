using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EazyHost.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class ExtendOsTemplateForWindows : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAt",
                table: "OsTemplates",
                type: "datetime(6)",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<string>(
                name: "Edition",
                table: "OsTemplates",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<decimal>(
                name: "LicenseMonthlyPrice",
                table: "OsTemplates",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "MinCpuCores",
                table: "OsTemplates",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "MinDiskGb",
                table: "OsTemplates",
                type: "int",
                nullable: false,
                defaultValue: 10);

            migrationBuilder.AddColumn<int>(
                name: "MinMemoryMb",
                table: "OsTemplates",
                type: "int",
                nullable: false,
                defaultValue: 512);

            migrationBuilder.AddColumn<int>(
                name: "OsFamily",
                table: "OsTemplates",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "OsVersion",
                table: "OsTemplates",
                type: "varchar(64)",
                maxLength: 64,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<int>(
                name: "ProvisioningMethod",
                table: "OsTemplates",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "UpdatedAt",
                table: "OsTemplates",
                type: "datetime(6)",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CreatedAt",
                table: "OsTemplates");

            migrationBuilder.DropColumn(
                name: "Edition",
                table: "OsTemplates");

            migrationBuilder.DropColumn(
                name: "LicenseMonthlyPrice",
                table: "OsTemplates");

            migrationBuilder.DropColumn(
                name: "MinCpuCores",
                table: "OsTemplates");

            migrationBuilder.DropColumn(
                name: "MinDiskGb",
                table: "OsTemplates");

            migrationBuilder.DropColumn(
                name: "MinMemoryMb",
                table: "OsTemplates");

            migrationBuilder.DropColumn(
                name: "OsFamily",
                table: "OsTemplates");

            migrationBuilder.DropColumn(
                name: "OsVersion",
                table: "OsTemplates");

            migrationBuilder.DropColumn(
                name: "ProvisioningMethod",
                table: "OsTemplates");

            migrationBuilder.DropColumn(
                name: "UpdatedAt",
                table: "OsTemplates");
        }
    }
}
