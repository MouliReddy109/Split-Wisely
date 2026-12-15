using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Finloop.Infrastructure.Persistence.Migrations.PostgreSQL
{
    /// <inheritdoc />
    public partial class RenameIdentityTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE IF EXISTS "AspNetUsers" RENAME TO "Users";
                ALTER TABLE IF EXISTS "AspNetRoles" RENAME TO "Roles";
                ALTER TABLE IF EXISTS "AspNetUserRoles" RENAME TO "UserRoles";
                ALTER TABLE IF EXISTS "AspNetUserClaims" RENAME TO "UserClaims";
                ALTER TABLE IF EXISTS "AspNetRoleClaims" RENAME TO "RoleClaims";
                ALTER TABLE IF EXISTS "AspNetUserLogins" RENAME TO "UserLogins";
                ALTER TABLE IF EXISTS "AspNetUserTokens" RENAME TO "UserTokens";
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE IF EXISTS "Users" RENAME TO "AspNetUsers";
                ALTER TABLE IF EXISTS "Roles" RENAME TO "AspNetRoles";
                ALTER TABLE IF EXISTS "UserRoles" RENAME TO "AspNetUserRoles";
                ALTER TABLE IF EXISTS "UserClaims" RENAME TO "AspNetUserClaims";
                ALTER TABLE IF EXISTS "RoleClaims" RENAME TO "AspNetRoleClaims";
                ALTER TABLE IF EXISTS "UserLogins" RENAME TO "AspNetUserLogins";
                ALTER TABLE IF EXISTS "UserTokens" RENAME TO "AspNetUserTokens";
                """);
        }
    }
}
