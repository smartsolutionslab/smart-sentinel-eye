using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartSentinelEye.EventIngestion.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EventKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "event_keys",
                columns: table => new
                {
                    fab_id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    event_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ingested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_event_keys", x => new { x.fab_id, x.event_id });
                });

            // One key per pair even where duplicates are already stored; those events stay.
            migrationBuilder.Sql(@"
                INSERT INTO event_keys (fab_id, event_id, ingested_at)
                SELECT fab_id, event_id, min(ingested_at)
                FROM events
                GROUP BY fab_id, event_id;
            ");

            // The index repeated the primary key and enforced nothing.
            migrationBuilder.Sql("DROP INDEX IF EXISTS ux_events_fab_eventid;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                CREATE UNIQUE INDEX ux_events_fab_eventid
                    ON events (fab_id, event_id, ingested_at);
            ");

            migrationBuilder.DropTable(
                name: "event_keys");
        }
    }
}
