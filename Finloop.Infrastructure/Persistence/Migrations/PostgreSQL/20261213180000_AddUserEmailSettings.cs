using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finloop.Infrastructure.Persistence.Migrations.PostgreSQL
{
    /// <inheritdoc />
    public partial class AddUserEmailSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "UserEmailSettings",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    AddedToGroup = table.Column<bool>(type: "boolean", nullable: false),
                    AddedAsFriend = table.Column<bool>(type: "boolean", nullable: false),
                    ExpenseAdded = table.Column<bool>(type: "boolean", nullable: false),
                    ExpenseEditedOrDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    ExpenseCommented = table.Column<bool>(type: "boolean", nullable: false),
                    ExpenseDue = table.Column<bool>(type: "boolean", nullable: false),
                    SomeonePaysMe = table.Column<bool>(type: "boolean", nullable: false),
                    MonthlySummary = table.Column<bool>(type: "boolean", nullable: false),
                    MajorProductUpdates = table.Column<bool>(type: "boolean", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserEmailSettings", x => x.UserId);
                    table.ForeignKey(
                        name: "FK_UserEmailSettings_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "UserEmailSettings");
        }
    }
}
