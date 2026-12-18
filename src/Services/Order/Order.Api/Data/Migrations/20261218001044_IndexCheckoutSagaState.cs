using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ShopScale.OrderService.Data.Migrations
{
    /// <inheritdoc />
    public partial class IndexCheckoutSagaState : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_CheckoutSaga_CurrentState",
                table: "CheckoutSaga",
                column: "CurrentState");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CheckoutSaga_CurrentState",
                table: "CheckoutSaga");
        }
    }
}
