using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartSentinelEye.LayoutComposition.Infrastructure.Persistence.Migrations
{
    /// <summary>The sweep that ages the receipts out finds them by <c>received_at</c>.</summary>
    public partial class IndexWallSwitchRequestReceiptAge : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            ArgumentNullException.ThrowIfNull(migrationBuilder);
            migrationBuilder.Sql("""
                CREATE INDEX ix_wall_switch_request_receipts_received_at
                    ON wall_switch_request_receipts (received_at);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            ArgumentNullException.ThrowIfNull(migrationBuilder);
            migrationBuilder.Sql("DROP INDEX IF EXISTS ix_wall_switch_request_receipts_received_at;");
        }
    }
}
