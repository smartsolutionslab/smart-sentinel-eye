using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartSentinelEye.SystemVariables.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Adds the rule to the dedup key, so two rules setting one variable from one event both apply.
    ///
    /// <para>
    /// The table is raw-SQL managed, so `dotnet ef` scaffolded this empty and the body is hand-written.
    /// The nil default stays: it is the key of a request that names no rule, and a raw INSERT that omits
    /// the column writes the same key. Every existing row reads as that key, so nothing is backfilled.
    /// </para>
    /// </summary>
    public partial class RuleScopeVariableValueRequestDedup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            ArgumentNullException.ThrowIfNull(migrationBuilder);

            migrationBuilder.Sql("""
                ALTER TABLE variable_value_request_dedup
                    ADD COLUMN rule_identifier UUID NOT NULL DEFAULT '00000000-0000-0000-0000-000000000000';
                """);

            // Both halves of the key swap happen here: split across two migrations there would be a
            // released version with no idempotency key on this table at all.
            migrationBuilder.Sql("""
                ALTER TABLE variable_value_request_dedup
                    DROP CONSTRAINT variable_value_request_dedup_pkey;
                """);
            migrationBuilder.Sql("""
                ALTER TABLE variable_value_request_dedup
                    ADD PRIMARY KEY (fab, variable_name, rule_identifier, causing_event_identifier);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            ArgumentNullException.ThrowIfNull(migrationBuilder);

            // Rows differing only by rule collapse: dropping a dedup row only un-suppresses a
            // redelivery, and every row expires within 7 days anyway.
            migrationBuilder.Sql("""
                ALTER TABLE variable_value_request_dedup
                    DROP CONSTRAINT variable_value_request_dedup_pkey;
                """);
            migrationBuilder.Sql("""
                DELETE FROM variable_value_request_dedup a
                    USING variable_value_request_dedup b
                    WHERE a.ctid > b.ctid
                      AND a.fab = b.fab
                      AND a.variable_name = b.variable_name
                      AND a.causing_event_identifier = b.causing_event_identifier;
                """);
            migrationBuilder.Sql("""
                ALTER TABLE variable_value_request_dedup
                    ADD PRIMARY KEY (fab, variable_name, causing_event_identifier);
                """);
            migrationBuilder.Sql("""
                ALTER TABLE variable_value_request_dedup
                    DROP COLUMN rule_identifier;
                """);
        }
    }
}
