using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartSentinelEye.OverlayDesigner.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOverlayPublicationNumber : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "publication",
                table: "overlay_revisions",
                type: "integer",
                nullable: true);

            // What is on air now counts as the chain's first publication.
            migrationBuilder.Sql(
                "UPDATE overlay_revisions SET publication = 1 WHERE state = 'Published';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "publication",
                table: "overlay_revisions");
        }
    }
}
