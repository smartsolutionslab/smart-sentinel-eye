using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartSentinelEye.SystemVariables.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Dedup table for <c>SystemVariableValueRequestedV1Handler</c>, keyed on
    /// <c>(variable_name, causing_event_identifier)</c>; <c>VariableValueRequestDedupSweepHostedService</c>
    /// expires rows by <c>seen_at</c>.
    /// </summary>
    public partial class AddVariableValueRequestDedup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            ArgumentNullException.ThrowIfNull(migrationBuilder);
            migrationBuilder.Sql("""
                CREATE TABLE variable_value_request_dedup (
                    variable_name             VARCHAR(64) NOT NULL,
                    causing_event_identifier  UUID        NOT NULL,
                    seen_at                   TIMESTAMPTZ NOT NULL,
                    PRIMARY KEY (variable_name, causing_event_identifier)
                );
                """);
            migrationBuilder.Sql("""
                CREATE INDEX ix_variable_value_request_dedup_seen_at
                    ON variable_value_request_dedup (seen_at);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            ArgumentNullException.ThrowIfNull(migrationBuilder);
            migrationBuilder.Sql("DROP TABLE IF EXISTS variable_value_request_dedup;");
        }
    }
}
