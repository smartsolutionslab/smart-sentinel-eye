using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartSentinelEye.EventIngestion.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ReleaseRevokedWebhookNames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_webhook_integrations_name",
                table: "webhook_integrations");

            migrationBuilder.CreateIndex(
                name: "ux_webhook_integrations_name",
                table: "webhook_integrations",
                column: "name",
                unique: true,
                filter: "revoked_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_webhook_integrations_name",
                table: "webhook_integrations");

            migrationBuilder.CreateIndex(
                name: "ux_webhook_integrations_name",
                table: "webhook_integrations",
                column: "name",
                unique: true);
        }
    }
}
