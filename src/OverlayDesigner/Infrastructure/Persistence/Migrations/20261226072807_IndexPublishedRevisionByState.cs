using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartSentinelEye.OverlayDesigner.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class IndexPublishedRevisionByState : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_overlay_revisions_one_published",
                table: "overlay_revisions");

            migrationBuilder.CreateIndex(
                name: "ux_overlay_revisions_one_published",
                table: "overlay_revisions",
                columns: new[] { "overlay_id", "state" },
                unique: true,
                filter: "state = 'Published'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_overlay_revisions_one_published",
                table: "overlay_revisions");

            migrationBuilder.CreateIndex(
                name: "ux_overlay_revisions_one_published",
                table: "overlay_revisions",
                column: "overlay_id",
                unique: true,
                filter: "state = 'Published'");
        }
    }
}
