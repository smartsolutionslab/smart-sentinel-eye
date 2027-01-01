using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartSentinelEye.Identity.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddRegisteredClientWebhookIntegration : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "webhook_integration_id",
            table: "registered_clients",
            type: "uuid",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "webhook_integration_id",
            table: "registered_clients");
    }
}
