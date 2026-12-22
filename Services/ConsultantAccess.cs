using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using staff;
using staff_work_tracking.Data;
using System.Security.Claims;

namespace StaffWork_Track.Services
{
    /// <summary>
    /// Consultants may view only the departments assigned to their user id.
    /// The department stored on the user record does not grant access.
    /// </summary>
    public static class ConsultantAccess
    {
        public const string RoleName = "Consultant";

        public static async Task EnsureRole(AppDbContext context)
        {
            var exists = await context.Roles
                .AnyAsync(role => role.RoleName.ToLower() == RoleName.ToLower());
            if (exists) return;

            var maxPosition = await context.Roles.MaxAsync(role => (int?)role.Position) ?? 0;
            context.Roles.Add(new Roles
            {
                RoleName = RoleName,
                Position = maxPosition + 1,
                Status = true
            });
            await context.SaveChangesAsync();
        }

        public static async Task<bool> IsConsultant(ClaimsPrincipal user, AppDbContext context)
        {
            var roleClaim = user.FindFirst("Role")?.Value?.Trim();
            if (string.IsNullOrWhiteSpace(roleClaim)) return false;
            if (roleClaim.Equals(RoleName, StringComparison.OrdinalIgnoreCase)) return true;
            if (!int.TryParse(roleClaim, out var roleId)) return false;

            var roleName = await context.Roles
                .Where(role => role.Id == roleId)
                .Select(role => role.RoleName)
                .FirstOrDefaultAsync();

            return !string.IsNullOrWhiteSpace(roleName) &&
                   roleName.Trim().Equals(RoleName, StringComparison.OrdinalIgnoreCase);
        }

        public static async Task<int?> ConsultantRoleId(AppDbContext context)
        {
            return await context.Roles
                .Where(role => role.RoleName.ToLower() == RoleName.ToLower())
                .Select(role => (int?)role.Id)
                .FirstOrDefaultAsync();
        }

        public static int? CallerId(ClaimsPrincipal user)
        {
            var raw = user.FindFirst("UserId")?.Value;
            return int.TryParse(raw, out var userId) ? userId : null;
        }

        public static async Task<List<string>> DepartmentNames(AppDbContext context, int userId)
        {
            var departmentIds = await context.DepartmentAccess
                .Where(row => row.UserId == userId)
                .Select(row => row.SubDepartmentId)
                .Distinct()
                .ToListAsync();

            if (departmentIds.Count == 0) return new List<string>();

            return await context.Departments
                .Where(department => departmentIds.Contains(department.Id))
                .Select(department => department.DepartmentName)
                .ToListAsync();
        }

        public static bool Allows(IEnumerable<string> assigned, string? department)
        {
            if (string.IsNullOrWhiteSpace(department)) return false;
            var key = department.Trim();
            return assigned.Any(name =>
                !string.IsNullOrWhiteSpace(name) &&
                name.Trim().Equals(key, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Null when the caller is not a consultant. Otherwise the assigned names.
        /// </summary>
        public static async Task<List<string>?> AssignedIfConsultant(
            ClaimsPrincipal user,
            AppDbContext context)
        {
            if (!await IsConsultant(user, context)) return null;
            var userId = CallerId(user);
            if (userId == null) return new List<string>();
            return await DepartmentNames(context, userId.Value);
        }

        public static async Task<IActionResult?> DenyDepartment(
            ControllerBase controller,
            AppDbContext context,
            string? department)
        {
            var assigned = await AssignedIfConsultant(controller.User, context);
            if (assigned == null) return null;
            if (Allows(assigned, department)) return null;
            return controller.StatusCode(403, new
            {
                message = "This consultant cannot view that department."
            });
        }

        public static async Task<IActionResult?> DenyUser(
            ControllerBase controller,
            AppDbContext context,
            int targetUserId)
        {
            var assigned = await AssignedIfConsultant(controller.User, context);
            if (assigned == null) return null;

            var callerId = CallerId(controller.User);
            if (callerId == targetUserId) return null;

            var department = await context.Users
                .Where(user => user.UserId == targetUserId)
                .Select(user => user.Department)
                .FirstOrDefaultAsync();

            if (department == null) return null;
            if (Allows(assigned, department)) return null;
            return controller.StatusCode(403, new
            {
                message = "This consultant cannot view that department."
            });
        }

        public static async Task<IActionResult?> DenyTask(
            ControllerBase controller,
            AppDbContext context,
            string taskCode)
        {
            var assigned = await AssignedIfConsultant(controller.User, context);
            if (assigned == null) return null;

            var assignTo = await context.TaskMembers
                .Where(member => member.TaskCode == taskCode)
                .Select(member => member.Assign_To)
                .ToListAsync();

            var memberIds = assignTo
                .Select(value =>
                {
                    if (string.IsNullOrWhiteSpace(value)) return 0;
                    var idText = value.Contains('-') ? value.Split('-')[0] : value;
                    return int.TryParse(idText.Trim(), out var id) ? id : 0;
                })
                .Where(id => id > 0)
                .Distinct()
                .ToList();

            var departments = await context.Users
                .Where(user => memberIds.Contains(user.UserId))
                .Select(user => user.Department)
                .ToListAsync();

            if (departments.Any(department => Allows(assigned, department)))
                return null;

            return controller.StatusCode(403, new
            {
                message = "This consultant cannot view that department."
            });
        }

        public static async Task<bool> IsDirector(ClaimsPrincipal user, AppDbContext context)
        {
            var roleClaim = user.FindFirst("Role")?.Value?.Trim();
            if (string.IsNullOrWhiteSpace(roleClaim)) return false;
            if (roleClaim == "1") return true;
            if (!int.TryParse(roleClaim, out var roleId)) return false;

            var position = await context.Roles
                .Where(role => role.Id == roleId)
                .Select(role => (int?)role.Position)
                .FirstOrDefaultAsync();
            return position == 1;
        }
    }

    public class ConsultantReadOnlyFilter : IAsyncActionFilter
    {
        private readonly AppDbContext _context;

        public ConsultantReadOnlyFilter(AppDbContext context)
        {
            _context = context;
        }

        public async Task OnActionExecutionAsync(
            ActionExecutingContext context,
            ActionExecutionDelegate next)
        {
            var method = context.HttpContext.Request.Method;
            var isRead = HttpMethods.IsGet(method) ||
                         HttpMethods.IsHead(method) ||
                         HttpMethods.IsOptions(method);

            if (!isRead && await ConsultantAccess.IsConsultant(context.HttpContext.User, _context))
            {
                var path = context.HttpContext.Request.Path.Value ?? "";
                var allowTaskAssign = HttpMethods.IsPost(method) &&
                    path.Contains("/Task-assign", StringComparison.OrdinalIgnoreCase);
                if (!allowTaskAssign)
                {
                    context.Result = new ObjectResult(new
                    {
                        message = "Consultants can view assigned departments and assign tasks only."
                    })
                    {
                        StatusCode = 403
                    };
                    return;
                }
            }

            await next();
        }
    }
}
