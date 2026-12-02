using System;
using FixHub.Api.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FixHub.Api.Migrations
{
    [DbContext(typeof(AppDbContext))]
    [Migration("20261201100000_AddEmailConfirmation")]
    public partial class AddEmailConfirmation : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "EmailConfirmed", table: "Users",
                type: "boolean", nullable: false, defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "EmailConfirmationTokenHash", table: "Users",
                type: "character varying(64)", maxLength: 64, nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "EmailConfirmationSentAt", table: "Users",
                type: "timestamp with time zone", nullable: true);

            // уже существующие аккаунты считаем подтверждёнными: после обновления никого не блокируем
            migrationBuilder.Sql("UPDATE \"Users\" SET \"EmailConfirmed\" = true;");

            migrationBuilder.CreateIndex(
                name: "IX_Users_EmailConfirmationTokenHash",
                table: "Users",
                column: "EmailConfirmationTokenHash");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(name: "IX_Users_EmailConfirmationTokenHash", table: "Users");
            migrationBuilder.DropColumn(name: "EmailConfirmationSentAt", table: "Users");
            migrationBuilder.DropColumn(name: "EmailConfirmationTokenHash", table: "Users");
            migrationBuilder.DropColumn(name: "EmailConfirmed", table: "Users");
        }
    }
}
