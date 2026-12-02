using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace YaaraFramesGifts.Migrations
{
    /// <inheritdoc />
    public partial class AddUserOwnedCarts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "UserId",
                table: "Carts",
                type: "nvarchar(450)",
                maxLength: 450,
                nullable: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Carts_Users_UserId",
                table: "Carts",
                column: "UserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.CreateIndex(
                name: "IX_Carts_UserId",
                table: "Carts",
                column: "UserId",
                unique: true,
                filter: "[UserId] IS NOT NULL");

            migrationBuilder.Sql(
                @"WITH RankedDefaults AS
                  (
                      SELECT [AddressId],
                          ROW_NUMBER() OVER (
                              PARTITION BY [UserId]
                              ORDER BY [CreatedAtUtc], [AddressId]) AS [RowNumber]
                      FROM [CustomerAddresses]
                      WHERE [IsDefault] = 1
                  )
                  UPDATE [CustomerAddresses]
                  SET [IsDefault] = 0
                  FROM [CustomerAddresses] AS [Address]
                  INNER JOIN RankedDefaults AS [Ranked]
                      ON [Address].[AddressId] = [Ranked].[AddressId]
                  WHERE [Ranked].[RowNumber] > 1;");

            migrationBuilder.DropIndex(
                name: "IX_CustomerAddresses_UserId",
                table: "CustomerAddresses");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerAddresses_UserId",
                table: "CustomerAddresses",
                column: "UserId",
                unique: true,
                filter: "[IsDefault] = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Carts_Users_UserId",
                table: "Carts");

            migrationBuilder.DropIndex(
                name: "IX_Carts_UserId",
                table: "Carts");

            migrationBuilder.DropColumn(
                name: "UserId",
                table: "Carts");

            migrationBuilder.DropIndex(
                name: "IX_CustomerAddresses_UserId",
                table: "CustomerAddresses");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerAddresses_UserId",
                table: "CustomerAddresses",
                column: "UserId");
        }
    }
}
