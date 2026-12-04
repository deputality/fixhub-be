using System;
using FixHub.Api.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FixHub.Api.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20261201130000_AddAdminQuickActions")]
    public partial class AddAdminQuickActions : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(name: "BlockedBeforeDelete", table: "Users", type: "boolean", nullable: false, defaultValue: false);
            migrationBuilder.AddColumn<DateTime>(name: "DeletedAt", table: "Users", type: "timestamp with time zone", nullable: true);
            migrationBuilder.AddColumn<string>(name: "DeleteReason", table: "Users", type: "character varying(500)", maxLength: 500, nullable: true);
            migrationBuilder.AddColumn<DateTime>(name: "DocsReminderSentAt", table: "Users", type: "timestamp with time zone", nullable: true);
            migrationBuilder.AddColumn<bool>(name: "EmailLooksFake", table: "Users", type: "boolean", nullable: false, defaultValue: false);
            migrationBuilder.AddColumn<bool>(name: "IsDeleted", table: "Users", type: "boolean", nullable: false, defaultValue: false);
            migrationBuilder.AddColumn<DateTime>(name: "VerificationRejectedAt", table: "Users", type: "timestamp with time zone", nullable: true);
            migrationBuilder.AddColumn<string>(name: "RegistrationIp", table: "Users", type: "character varying(64)", maxLength: 64, nullable: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var column in new[]
            {
                "BlockedBeforeDelete", "DeletedAt", "DeleteReason", "DocsReminderSentAt",
                "EmailLooksFake", "IsDeleted", "RegistrationIp", "VerificationRejectedAt"
            })
                migrationBuilder.DropColumn(name: column, table: "Users");
        }
    }
}
