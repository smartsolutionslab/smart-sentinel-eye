using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartSentinelEye.AuditObservability.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AuditDeduplicationPerFab : Migration
    {
        // Takes a write lock on the table while it builds. Down() fails once two
        // fabs have stored the same identifier for the same moment.

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_audit_event_identifier",
                table: "audit_events");

            migrationBuilder.CreateIndex(
                name: "ux_audit_event_identifier",
                table: "audit_events",
                columns: new[] { "event_identifier", "occurred_at", "fab_id" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_audit_event_identifier",
                table: "audit_events");

            migrationBuilder.CreateIndex(
                name: "ux_audit_event_identifier",
                table: "audit_events",
                columns: new[] { "event_identifier", "occurred_at" },
                unique: true);
        }
    }
}
