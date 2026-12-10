namespace Finloop.Domain.Constants;

public static class AppPermissions
{
    public const string UsersRead = "users.read";
    public const string UsersManage = "users.manage";
    public const string RolesManage = "roles.manage";
    public const string PermissionsManage = "permissions.manage";
    public const string ExpensesRead = "expenses.read";
    public const string ExpensesWrite = "expenses.write";
    public const string RecurringManage = "recurring.manage";
    public const string GroupsManage = "groups.manage";
    public const string AuditRead = "audit.read";

    public static readonly (string Code, string Module, string Description)[] All =
    {
        (UsersRead, "Users", "View user profiles and directory"),
        (UsersManage, "Users", "Activate, deactivate, or delete users"),
        (RolesManage, "RBAC", "Create/edit roles and assign to users"),
        (PermissionsManage, "RBAC", "Manage permissions and role assignments"),
        (ExpensesRead, "Expenses", "View personal and group expenses"),
        (ExpensesWrite, "Expenses", "Create, edit, and delete expenses"),
        (RecurringManage, "Recurring", "Manage recurring bills and EMIs"),
        (GroupsManage, "Groups", "Create and manage shared groups"),
        (AuditRead, "Audit", "View activity and login logs")
    };
}