using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartSentinelEye.EventIngestion.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EventsReadInIngestedOrder : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The listing filters with fab_id = ANY(...), and Postgres then takes no order from an index
            // that starts with fab_id: every page sorted the whole table. Building it blocks ingest.
            migrationBuilder.Sql(@"
                DROP INDEX ix_events_ingested;
                CREATE INDEX ix_events_ingested
                    ON events (ingested_at DESC);
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                DROP INDEX ix_events_ingested;
                CREATE INDEX ix_events_ingested
                    ON events (fab_id, ingested_at DESC);
            ");
        }
    }
}
