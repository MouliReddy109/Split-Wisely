using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finloop.Infrastructure.Persistence.Migrations.PostgreSQL
{
    /// <inheritdoc />
    public partial class AddUserForeignKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Clean up any pre-existing orphaned rows before enforcing FK constraints
            migrationBuilder.Sql("""
                DELETE FROM "ExpenseReceipts"
                WHERE "ExpenseId" IN (
                    SELECT "Id" FROM "Expenses"
                    WHERE NOT EXISTS (SELECT 1 FROM "AspNetUsers" u WHERE u."Id" = "Expenses"."PaidByUserId")
                );
                DELETE FROM "ExpenseSplits"
                WHERE NOT EXISTS (SELECT 1 FROM "AspNetUsers" u WHERE u."Id" = "ExpenseSplits"."UserId")
                   OR "ExpenseId" IN (
                       SELECT "Id" FROM "Expenses"
                       WHERE NOT EXISTS (SELECT 1 FROM "AspNetUsers" u WHERE u."Id" = "Expenses"."PaidByUserId")
                   );
                DELETE FROM "Expenses"
                WHERE NOT EXISTS (SELECT 1 FROM "AspNetUsers" u WHERE u."Id" = "Expenses"."PaidByUserId");
                DELETE FROM "Settlements"
                WHERE NOT EXISTS (SELECT 1 FROM "AspNetUsers" u WHERE u."Id" = "Settlements"."FromUserId")
                   OR NOT EXISTS (SELECT 1 FROM "AspNetUsers" u WHERE u."Id" = "Settlements"."ToUserId");
                DELETE FROM "RecurringPayments"
                WHERE NOT EXISTS (SELECT 1 FROM "AspNetUsers" u WHERE u."Id" = "RecurringPayments"."UserId");
                DELETE FROM "ActivityLogs"
                WHERE NOT EXISTS (SELECT 1 FROM "AspNetUsers" u WHERE u."Id" = "ActivityLogs"."UserId");
                DELETE FROM "OtpCodes"
                WHERE NOT EXISTS (SELECT 1 FROM "AspNetUsers" u WHERE u."Id" = "OtpCodes"."UserId");
                DELETE FROM "IdempotencyRecords"
                WHERE NOT EXISTS (SELECT 1 FROM "AspNetUsers" u WHERE u."Id" = "IdempotencyRecords"."UserId");
                DELETE FROM "GroupWhiteboardHistories"
                WHERE NOT EXISTS (SELECT 1 FROM "AspNetUsers" u WHERE u."Id" = "GroupWhiteboardHistories"."ChangedByUserId");
            """);

            migrationBuilder.CreateIndex(name: "IX_Settlements_FromUserId", table: "Settlements", column: "FromUserId");
            migrationBuilder.CreateIndex(name: "IX_Settlements_ToUserId", table: "Settlements", column: "ToUserId");
            migrationBuilder.CreateIndex(name: "IX_OtpCodes_UserId", table: "OtpCodes", column: "UserId");
            migrationBuilder.CreateIndex(name: "IX_GroupWhiteboardHistories_ChangedByUserId", table: "GroupWhiteboardHistories", column: "ChangedByUserId");
            migrationBuilder.CreateIndex(name: "IX_ExpenseSplits_UserId", table: "ExpenseSplits", column: "UserId");
            migrationBuilder.CreateIndex(name: "IX_Expenses_PaidByUserId", table: "Expenses", column: "PaidByUserId");

            migrationBuilder.AddForeignKey(
                name: "FK_ActivityLogs_AspNetUsers_UserId",
                table: "ActivityLogs",
                column: "UserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Expenses_AspNetUsers_PaidByUserId",
                table: "Expenses",
                column: "PaidByUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ExpenseSplits_AspNetUsers_UserId",
                table: "ExpenseSplits",
                column: "UserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_GroupWhiteboardHistories_AspNetUsers_ChangedByUserId",
                table: "GroupWhiteboardHistories",
                column: "ChangedByUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_IdempotencyRecords_AspNetUsers_UserId",
                table: "IdempotencyRecords",
                column: "UserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_OtpCodes_AspNetUsers_UserId",
                table: "OtpCodes",
                column: "UserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_RecurringPayments_AspNetUsers_UserId",
                table: "RecurringPayments",
                column: "UserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Settlements_AspNetUsers_FromUserId",
                table: "Settlements",
                column: "FromUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Settlements_AspNetUsers_ToUserId",
                table: "Settlements",
                column: "ToUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(name: "FK_ActivityLogs_AspNetUsers_UserId", table: "ActivityLogs");
            migrationBuilder.DropForeignKey(name: "FK_Expenses_AspNetUsers_PaidByUserId", table: "Expenses");
            migrationBuilder.DropForeignKey(name: "FK_ExpenseSplits_AspNetUsers_UserId", table: "ExpenseSplits");
            migrationBuilder.DropForeignKey(name: "FK_GroupWhiteboardHistories_AspNetUsers_ChangedByUserId", table: "GroupWhiteboardHistories");
            migrationBuilder.DropForeignKey(name: "FK_IdempotencyRecords_AspNetUsers_UserId", table: "IdempotencyRecords");
            migrationBuilder.DropForeignKey(name: "FK_OtpCodes_AspNetUsers_UserId", table: "OtpCodes");
            migrationBuilder.DropForeignKey(name: "FK_RecurringPayments_AspNetUsers_UserId", table: "RecurringPayments");
            migrationBuilder.DropForeignKey(name: "FK_Settlements_AspNetUsers_FromUserId", table: "Settlements");
            migrationBuilder.DropForeignKey(name: "FK_Settlements_AspNetUsers_ToUserId", table: "Settlements");

            migrationBuilder.DropIndex(name: "IX_Settlements_FromUserId", table: "Settlements");
            migrationBuilder.DropIndex(name: "IX_Settlements_ToUserId", table: "Settlements");
            migrationBuilder.DropIndex(name: "IX_OtpCodes_UserId", table: "OtpCodes");
            migrationBuilder.DropIndex(name: "IX_GroupWhiteboardHistories_ChangedByUserId", table: "GroupWhiteboardHistories");
            migrationBuilder.DropIndex(name: "IX_ExpenseSplits_UserId", table: "ExpenseSplits");
            migrationBuilder.DropIndex(name: "IX_Expenses_PaidByUserId", table: "Expenses");
        }
    }
}
