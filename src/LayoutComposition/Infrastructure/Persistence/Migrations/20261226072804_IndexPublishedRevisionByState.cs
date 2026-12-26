using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartSentinelEye.LayoutComposition.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class IndexPublishedRevisionByState : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_layout_revisions_one_published",
                table: "layout_revisions");

            migrationBuilder.CreateIndex(
                name: "ux_layout_revisions_one_published",
                table: "layout_revisions",
                columns: new[] { "layout_id", "state" },
                unique: true,
                filter: "state = 'Published'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_layout_revisions_one_published",
                table: "layout_revisions");

            migrationBuilder.CreateIndex(
                name: "ux_layout_revisions_one_published",
                table: "layout_revisions",
                column: "layout_id",
                unique: true,
                filter: "state = 'Published'");
        }
    }
}
