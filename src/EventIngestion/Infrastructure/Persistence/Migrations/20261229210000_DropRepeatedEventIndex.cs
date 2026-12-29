using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartSentinelEye.EventIngestion.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DropRepeatedEventIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The primary key has the same columns, so it refuses and finds the same rows.
            migrationBuilder.Sql("DROP INDEX ux_events_fab_eventid;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                CREATE UNIQUE INDEX ux_events_fab_eventid
                    ON events (fab_id, event_id, ingested_at);
            ");
        }
    }
}
