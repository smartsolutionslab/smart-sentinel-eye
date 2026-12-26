using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartSentinelEye.LayoutComposition.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GridWithinCapCheckConstraints : Migration
    {
        // What the two constraints below refuse, as a predicate over a layout_revisions row aliased r.
        private const string Invalid = """
            (NOT (r.grid_rows BETWEEN 1 AND 9 AND r.grid_cols BETWEEN 1 AND 9
                  AND r.grid_rows::bigint * r.grid_cols <= 9)
             OR EXISTS (SELECT 1 FROM layout_revision_tiles t
                        WHERE t.revision_id = r.revision_id AND (t.row_span < 1 OR t.col_span < 1)))
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Remediate first, or the constraints below cannot be added. A draft was never observable, so it goes;
            // a published revision was, so it is archived and keeps its row. Archived rows are exempt from the
            // grid constraint; their tiles are not, so a span below one is raised to one.
            migrationBuilder.Sql($"""
                UPDATE layouts SET version = version + 1
                WHERE layout_id IN (SELECT r.layout_id FROM layout_revisions r
                                    WHERE r.state IN ('Draft', 'Published') AND {Invalid});
                """);
            migrationBuilder.Sql($"""
                DELETE FROM layout_revision_tiles
                WHERE revision_id IN (SELECT r.revision_id FROM layout_revisions r
                                      WHERE r.state = 'Draft' AND {Invalid});
                """);
            migrationBuilder.Sql($"""
                DELETE FROM layout_revisions r WHERE r.state = 'Draft' AND {Invalid};
                """);
            migrationBuilder.Sql($"""
                UPDATE layout_revisions r SET state = 'Archived', archived_at = COALESCE(r.archived_at, now())
                WHERE r.state = 'Published' AND {Invalid};
                """);
            migrationBuilder.Sql("""
                UPDATE layout_revision_tiles
                SET row_span = GREATEST(row_span, 1), col_span = GREATEST(col_span, 1)
                WHERE row_span < 1 OR col_span < 1;
                """);

            // A chain whose only revisions were deleted has nothing left to be; one whose last live revision was
            // archived is now fully archived, which Layout.ArchivedAt records and the name index reads.
            migrationBuilder.Sql("""
                DELETE FROM layouts l
                WHERE NOT EXISTS (SELECT 1 FROM layout_revisions r WHERE r.layout_id = l.layout_id);
                """);
            migrationBuilder.Sql("""
                UPDATE layouts l SET archived_at = now()
                WHERE l.archived_at IS NULL
                  AND NOT EXISTS (SELECT 1 FROM layout_revisions r
                                  WHERE r.layout_id = l.layout_id AND r.state <> 'Archived');
                """);

            migrationBuilder.AddCheckConstraint(
                name: "ck_layout_revisions_grid_within_cap",
                table: "layout_revisions",
                sql: "state = 'Archived' OR (grid_rows BETWEEN 1 AND 9 AND grid_cols BETWEEN 1 AND 9 AND grid_rows::bigint * grid_cols <= 9)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_layout_revision_tiles_span_at_least_one",
                table: "layout_revision_tiles",
                sql: "row_span >= 1 AND col_span >= 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_layout_revisions_grid_within_cap",
                table: "layout_revisions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_layout_revision_tiles_span_at_least_one",
                table: "layout_revision_tiles");
        }
    }
}
