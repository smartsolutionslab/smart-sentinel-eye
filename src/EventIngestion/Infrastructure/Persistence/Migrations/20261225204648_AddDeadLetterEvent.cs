using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartSentinelEye.EventIngestion.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDeadLetterEvent : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "event_id",
                table: "dead_letters",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ux_dead_letters_fab_event_id",
                table: "dead_letters",
                columns: new[] { "fab", "event_id" },
                unique: true,
                filter: "event_id IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_dead_letters_fab_event_id",
                table: "dead_letters");

            migrationBuilder.DropColumn(
                name: "event_id",
                table: "dead_letters");
        }
    }
}
