using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ShopScale.PaymentService.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCheckoutTraceParent : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CheckoutTraceParent",
                table: "Payments",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CheckoutTraceParent",
                table: "Payments");
        }
    }
}
