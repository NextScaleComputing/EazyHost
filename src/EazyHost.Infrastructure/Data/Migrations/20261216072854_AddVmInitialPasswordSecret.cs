using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EazyHost.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddVmInitialPasswordSecret : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "EncryptedInitialPassword",
                table: "VirtualMachines",
                type: "varchar(2000)",
                maxLength: 2000,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "InitialPasswordClearedAt",
                table: "VirtualMachines",
                type: "datetime(6)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EncryptedInitialPassword",
                table: "VirtualMachines");

            migrationBuilder.DropColumn(
                name: "InitialPasswordClearedAt",
                table: "VirtualMachines");
        }
    }
}
