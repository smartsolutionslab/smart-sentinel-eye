using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartSentinelEye.EventIngestion.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class KeepUndeclaredSourceModes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_source_modes_fab_source",
                table: "source_modes");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "undeclared_at",
                table: "source_modes",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ux_source_modes_fab_source",
                table: "source_modes",
                columns: new[] { "fab", "source" },
                unique: true,
                filter: "undeclared_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Without the column an undeclared row would count as declared again.
            migrationBuilder.Sql("DELETE FROM source_modes WHERE undeclared_at IS NOT NULL;");

            migrationBuilder.DropIndex(
                name: "ux_source_modes_fab_source",
                table: "source_modes");

            migrationBuilder.DropColumn(
                name: "undeclared_at",
                table: "source_modes");

            migrationBuilder.CreateIndex(
                name: "ux_source_modes_fab_source",
                table: "source_modes",
                columns: new[] { "fab", "source" },
                unique: true);
        }
    }
}
