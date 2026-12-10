using Asp.Versioning;
using Finloop.Api.Authorization;
using Finloop.Application.Common;
using Finloop.Application.DTOs;
using Finloop.Domain.Constants;
using Finloop.Domain.Entities;
using Finloop.Domain.Exceptions;
using Finloop.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Finloop.Api.Controllers;

[Authorize]
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/rbac")]
public class RolesAndPermissionsController : ControllerBase
{
    private readonly RoleManager<ApplicationRole> _roleManager;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly AppDbContext _db;

    public RolesAndPermissionsController(RoleManager<ApplicationRole> roleManager, UserManager<ApplicationUser> userManager, AppDbContext db)
    {
        _roleManager = roleManager; _userManager = userManager; _db = db;
    }

    [HttpGet("roles")]
    [HasPermission(AppPermissions.RolesManage)]
    public async Task<IActionResult> GetRoles() =>
        Ok(ApiResponse<object>.Ok(await _roleManager.Roles.Select(r => new { r.Id, r.Name, r.Description, Permissions = r.RolePermissions.Select(rp => rp.Permission.Code) }).ToListAsync()));

    [HttpPost("roles")]
    [HasPermission(AppPermissions.RolesManage)]
    public async Task<IActionResult> CreateRole(CreateRoleRequest req)
    {
        if (await _roleManager.RoleExistsAsync(req.Name.Trim())) throw new ConflictException("Role already exists.");
        var role = new ApplicationRole { Name = req.Name.Trim(), Description = req.Description.Trim() };
        await _roleManager.CreateAsync(role);
        return Ok(ApiResponse<object>.Ok(new { role.Id, role.Name, role.Description }, "Role created"));
    }

    [HttpGet("permissions")]
    [HasPermission(AppPermissions.PermissionsManage)]
    public async Task<IActionResult> GetPermissions() =>
        Ok(ApiResponse<object>.Ok(await _db.Permissions.OrderBy(p => p.Module).ToListAsync()));

    [HttpPost("permissions")]
    [HasPermission(AppPermissions.PermissionsManage)]
    public async Task<IActionResult> CreatePermission(CreatePermissionRequest req)
    {
        var code = req.Code.Trim().ToLowerInvariant();
        if (await _db.Permissions.AnyAsync(p => p.Code == code)) throw new ConflictException("Permission code already exists.");
        var perm = new Permission { Code = code, Module = req.Module.Trim(), Description = req.Description.Trim() };
        _db.Permissions.Add(perm);
        await _db.SaveChangesAsync();
        return Ok(ApiResponse<Permission>.Ok(perm, "Permission created"));
    }

    [HttpPost("assign-role")]
    [HasPermission(AppPermissions.RolesManage)]
    public async Task<IActionResult> AssignRoleToUser(AssignRoleRequest req)
    {
        var user = await _userManager.FindByIdAsync(req.UserId.ToString()) ?? throw new NotFoundException("User not found.");
        if (!await _roleManager.RoleExistsAsync(req.RoleName)) throw new NotFoundException("Role not found.");
        await _userManager.AddToRoleAsync(user, req.RoleName);
        return Ok(ApiResponse<object>.Ok(new { }, $"Assigned '{req.RoleName}' to user."));
    }

    [HttpPost("assign-permissions")]
    [HasPermission(AppPermissions.PermissionsManage)]
    public async Task<IActionResult> AssignPermissionsToRole(AssignPermissionsRequest req)
    {
        var role = await _roleManager.FindByIdAsync(req.RoleId.ToString()) ?? throw new NotFoundException("Role not found.");
        var perms = await _db.Permissions.Where(p => req.PermissionCodes.Contains(p.Code)).ToListAsync();
        var existing = await _db.RolePermissions.Where(rp => rp.RoleId == role.Id).ToListAsync();
        _db.RolePermissions.RemoveRange(existing);
        foreach (var p in perms) _db.RolePermissions.Add(new RolePermission { RoleId = role.Id, PermissionId = p.Id });
        await _db.SaveChangesAsync();
        return Ok(ApiResponse<object>.Ok(new { role.Name, AssignedCount = perms.Count }, "Permissions updated"));
    }
}