using FirebaseAdmin.Messaging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Internal;
using Microsoft.IdentityModel.Tokens;
using staff;
using staff.Services;
using staff_work_tracking.Data;
using StaffWork_Track.Services;
using System.Net.NetworkInformation;
using System.Security.Claims;
using static Microsoft.EntityFrameworkCore.DbLoggerCategory;

namespace staff.Controllers
{
    [Route("api/Manager")]
    [ApiController]
    [TypeFilter(typeof(ConsultantReadOnlyFilter))]
    public class AdminController : ControllerBase
    {


        private readonly AppDbContext _context;
        private readonly IConfiguration _config;
        private NotificationService _notific;
        private readonly FirebaseNotificationService _firebaseNotificationService;
        private readonly ProductivityService _service;

        public AdminController(AppDbContext context, IConfiguration config, NotificationService notificationService, FirebaseNotificationService firebaseNotificationService, ProductivityService service)
        {
            _context = context;
            _config = config;
            _notific = notificationService;
            _firebaseNotificationService = firebaseNotificationService;
            _service = service;
        }


        [HttpGet("staffbydept/{department}")]
        public async Task<IActionResult> GetEmployeesByDepartment(string department)
        {
            var denied = await ConsultantAccess.DenyDepartment(this, _context, department);
            if (denied != null) return denied;

            var employees = await (
                from u in _context.Users
                join role in _context.Roles
                    on u.Role equals role.Id.ToString()
                where u.Department == department
                select new
                {
                    u.UserId,
                    u.Name,
                    u.Email,
                    u.Department,
                    Role = role.RoleName,
                    u.Status,
                    u.Created_by
                }
            ).ToListAsync();

            var roleIds = employees
                .Select(x => x.Created_by?.Split('-').LastOrDefault())
                .Where(x => !string.IsNullOrEmpty(x))
                .Select(x => int.TryParse(x, out var id) ? id : 0)
                .Where(x => x > 0)
                .Distinct()
                .ToList();

            var roles = await _context.Roles
                .Where(r => roleIds.Contains(r.Id))
                .ToDictionaryAsync(r => r.Id, r => r.RoleName);

            var result = employees.Select(x =>
            {
                var creatorRoleId = x.Created_by?
                    .Split('-')
                    .LastOrDefault();

                int.TryParse(creatorRoleId, out var roleId);

                return new
                {
                    x.UserId,
                    x.Name,
                    x.Email,
                    x.Department,
                    x.Role,
                    x.Status,

                    Created_by = roles.TryGetValue(roleId, out var roleName)
                        ? roleName
                        : ""
                };
            }).ToList();

            return Ok(new
            {
                department,
                totalCount = result.Count,
                employees = result
            });
        }

        

        [Authorize]
        [HttpGet("allStaffGoals/{department}")]
        public async Task<IActionResult> GetGoalsByDepartment(string department)
        {
            var denied = await ConsultantAccess.DenyDepartment(this, _context, department);
            if (denied != null) return denied;

            // =========================================================
            // 1. GET USERS IN DEPARTMENT
            // =========================================================

            var departmentUsers = await _context.Users
                .Where(u => u.Department == department)
                .ToListAsync();

            if (!departmentUsers.Any())
            {
                return Ok(new
                {
                    department,
                    totalGoals = 0,
                    goals = new List<object>()
                });
            }

            var departmentUserIds = departmentUsers
                .Select(u => u.UserId)
                .ToList();

            // =========================================================
            // 2. GET GOAL IDS ASSIGNED TO DEPARTMENT USERS
            // =========================================================

            var assignedGoalIds = await _context.GoalAssignment
                .Where(a => departmentUserIds.Contains(a.UserId))
                .Select(a => a.GoalId)
                .Distinct()
                .ToListAsync();

            if (!assignedGoalIds.Any())
            {
                return Ok(new
                {
                    department,
                    totalGoals = 0,
                    goals = new List<object>()
                });
            }

            // =========================================================
            // 3. GET GOALS
            // =========================================================

            var goals = await _context.Goal
                .Where(g => assignedGoalIds.Contains(g.Id))
                .OrderByDescending(g => g.Id)
                .ToListAsync();

            // =========================================================
            // 4. INCLUDE YEARLY PARENT GOALS
            // =========================================================

            var parentGoalIds = goals
                .Where(g => g.ParentGoalId.HasValue)
                .Select(g => g.ParentGoalId!.Value)
                .Distinct()
                .ToList();

            if (parentGoalIds.Any())
            {
                var parentGoals = await _context.Goal
                    .Where(g => parentGoalIds.Contains(g.Id))
                    .ToListAsync();

                goals.AddRange(parentGoals);
            }

            // Remove duplicates
            goals = goals
                .GroupBy(g => g.Id)
                .Select(g => g.First())
                .OrderByDescending(g => g.Id)
                .ToList();

            // =========================================================
            // 5. GET GOAL CODES
            // =========================================================

            var goalCodes = goals
                .Where(g => !string.IsNullOrWhiteSpace(g.GoalCode))
                .Select(g => g.GoalCode!)
                .ToList();

            // =========================================================
            // 6. GET TASKS
            // =========================================================

            var tasks = await _context.Tasks
                .Where(t => goalCodes.Contains(t.GoalCode))
                .OrderByDescending(t => t.Created_At)
                .ToListAsync();

            // =========================================================
            // 7. GET TASK MEMBERS
            // =========================================================

            var taskCodes = tasks
                .Select(t => t.TaskCode)
                .Distinct()
                .ToList();

            var taskMembers = await _context.TaskMembers
                .Where(tm => taskCodes.Contains(tm.TaskCode))
                .ToListAsync();

            // =========================================================
            // 8. GET ALL USERS
            // =========================================================

            var allUsers = await _context.Users
                .ToListAsync();

            // =========================================================
            // 9. BUILD RESULT
            // =========================================================

            var result = new List<object>();

            foreach (var goal in goals)
            {
                // =====================================================
                // ASSIGNED USERS FOR THIS GOAL
                // =====================================================

                var goalAssignments = await _context.GoalAssignment
                    .Where(a => a.GoalId == goal.Id)
                    .ToListAsync();

                var assignedUsers = goalAssignments
                    .Where(a => departmentUserIds.Contains(a.UserId))
                    .Select(a =>
                    {
                        var assignedUser = departmentUsers
                            .FirstOrDefault(u => u.UserId == a.UserId);

                        if (assignedUser == null)
                            return null;

                        return new
                        {
                            userId = assignedUser.UserId,
                            name = assignedUser.Name,
                            email = assignedUser.Email,
                            department = assignedUser.Department,
                            role = assignedUser.Role
                        };
                    })
                    .Where(x => x != null)
                    .ToList();

                // =====================================================
                // TASKS FOR THIS GOAL
                // =====================================================

                var goalTasks = tasks
                    .Where(t => t.GoalCode == goal.GoalCode)
                    .ToList();

                var taskResult = new List<object>();

                foreach (var task in goalTasks)
                {
                    // =================================================
                    // TASK ASSIGNED TO
                    // =================================================

                    var assignedToUsers = new List<object>();

                    var membersForTask = taskMembers
                        .Where(tm => tm.TaskCode == task.TaskCode)
                        .ToList();

                    foreach (var member in membersForTask)
                    {
                        if (string.IsNullOrWhiteSpace(member.Assign_To))
                            continue;

                        if (!member.Assign_To.Contains("-"))
                            continue;

                        var parts = member.Assign_To.Split('-');

                        if (!int.TryParse(parts[0], out int assignedUserId))
                            continue;

                        var assignedUser = allUsers
                            .FirstOrDefault(u => u.UserId == assignedUserId);

                        if (assignedUser == null)
                            continue;

                        if (!departmentUserIds.Contains(assignedUser.UserId))
                            continue;

                        assignedToUsers.Add(new
                        {
                            userId = assignedUser.UserId,
                            name = assignedUser.Name,
                            department = assignedUser.Department,
                            role = assignedUser.Role
                        });
                    }

                    // Remove duplicate task members
                    var uniqueAssignedToUsers = assignedToUsers
                        .GroupBy(x => x.GetType().GetProperty("userId")!.GetValue(x))
                        .Select(x => x.First())
                        .ToList();

                    // =================================================
                    // ASSIGNED BY
                    // =================================================

                    string assignerName = "N/A";
                    string assignerRole = "N/A";
                    string assignerDepartment = "N/A";

                    var assignerMember = membersForTask
                        .FirstOrDefault(tm =>
                            !string.IsNullOrWhiteSpace(tm.Assign_By) &&
                            tm.Assign_By.Contains("-"));

                    if (assignerMember != null)
                    {
                        var parts = assignerMember.Assign_By!.Split('-');

                        if (int.TryParse(parts[0], out int assignerId))
                        {
                            var assigner = allUsers
                                .FirstOrDefault(u => u.UserId == assignerId);

                            if (assigner != null)
                            {
                                assignerName = assigner.Name;
                                assignerRole = assigner.Role;
                                assignerDepartment = assigner.Department;
                            }
                        }
                    }

                    // =================================================
                    // ADD TASK
                    // =================================================

                    taskResult.Add(new
                    {
                        taskCode = task.TaskCode,
                        task = task.Task,
                        description = task.Description,
                        priority = task.Priority,
                        status = task.Status,
                        createdAt = task.Created_At,
                        dueDate = task.Due_Date,
                        totalMembers = task.Members,
                        performanceType = task.PerformanceType,
                        quantity = task.Quantity,
                        completedQuantity = task.CompletedQuantity,
                        targetPercent = task.TargetPercent,
                        percentDirection = task.PercentDirection,
                        achievedPercent = task.AchievedPercent,
                        percentResult = StaffWork_Track.Services.PercentPerformance.Result(task.PercentDirection, task.TargetPercent, task.AchievedPercent),
                        allowSubtasks = task.AllowSubtasks,

                        assignedBy = assignerName,
                        assignerRole = assignerRole,
                        assignerDepartment = assignerDepartment,

                        assignedTo = uniqueAssignedToUsers
                    });
                }

                // =====================================================
                // CREATOR
                // =====================================================

                var creator = allUsers
                    .FirstOrDefault(u => u.UserId == goal.CreatedBy);

                // =====================================================
                // PARENT GOAL
                // =====================================================

                string? parentGoalCode = null;
                string? parentGoalTitle = null;

                if (goal.ParentGoalId.HasValue)
                {
                    var parentGoal = goals
                        .FirstOrDefault(g => g.Id == goal.ParentGoalId.Value);

                    if (parentGoal != null)
                    {
                        parentGoalCode = parentGoal.GoalCode;
                        parentGoalTitle = parentGoal.Title;
                    }
                }

                // =====================================================
                // ADD GOAL
                // =====================================================

                result.Add(new
                {
                    id = goal.Id,

                    goalCode = goal.GoalCode,
                    goalType = goal.GoalType,

                    parentGoalId = goal.ParentGoalId,
                    parentGoalCode = parentGoalCode,
                    parentGoalTitle = parentGoalTitle,

                    title = goal.Title,
                    priority = goal.Priority,

                    startDate = goal.StartDate,
                    dueDate = goal.DueDate,
                    completedDate = goal.Completed_Date,

                    status = goal.Status,
                    progress = goal.Progress,
                    performanceType = goal.PerformanceType,
                    targetPercent = goal.TargetPercent,
                    percentDirection = goal.PercentDirection,
                    achievedPercent = goal.AchievedPercent,
                    goalpoints = goal.Goalpoints,

                    createdBy = goal.CreatedBy,
                    createdByName = creator?.Name ?? "N/A",
                    createdByDepartment = creator?.Department ?? "N/A",

                    assignedUsers = assignedUsers,

                    taskCount = taskResult.Count,
                    tasks = taskResult
                });
            }

            // =========================================================
            // 10. RESPONSE
            // =========================================================

            return Ok(new
            {
                department,
                totalGoals = result.Count,
                goals = result
            });
        }

        [HttpGet("userstaskslist/{adminId}")]
        public async Task<IActionResult> GetAdminTasks(int adminId)
        {
            var denied = await ConsultantAccess.DenyUser(this, _context, adminId);
            if (denied != null) return denied;

            var prefix = adminId + "-";
            var myTaskCodes = await _context.TaskMembers
                .Where(tm =>
                    tm.Assign_To != null &&
                    tm.Assign_To.StartsWith(prefix))
                .Select(tm => tm.TaskCode)
                .Distinct()
                .ToListAsync();

            var tasks = myTaskCodes.Count == 0
                ? new List<TaskTable>()
                : await _context.Tasks
                    .Where(t =>
                        t.ParentTaskCode == null &&
                        myTaskCodes.Contains(t.TaskCode))
                    .OrderByDescending(t => t.Created_At)
                    .ToListAsync();

            var taskCodes = tasks
                .Where(t => !string.IsNullOrEmpty(t.TaskCode))
                .Select(t => t.TaskCode)
                .ToList();

            var taskMembers = taskCodes.Count == 0
                ? new List<TaskMember>()
                : await _context.TaskMembers
                    .Where(tm => taskCodes.Contains(tm.TaskCode))
                    .ToListAsync();

            var userIds = new HashSet<int>();
            foreach (var member in taskMembers)
            {
                var assignedId = MemberUserId(member.Assign_To);
                var assignerId = MemberUserId(member.Assign_By);
                if (assignedId != null) userIds.Add(assignedId.Value);
                if (assignerId != null) userIds.Add(assignerId.Value);
            }

            var users = userIds.Count == 0
                ? new List<User>()
                : await _context.Users
                    .Where(u => userIds.Contains(u.UserId))
                    .ToListAsync();
            var usersById = users.ToDictionary(u => u.UserId);

            var splits = taskCodes.Count == 0
                ? new List<TaskQuantitySplit>()
                : await _context.TaskQuantitySplit
                    .Where(s => taskCodes.Contains(s.TaskCode))
                    .ToListAsync();

            var parentCodes = tasks
                .Where(t => t.AllowSubtasks)
                .Select(t => t.TaskCode)
                .ToList();

            var childRows = parentCodes.Count == 0
                ? new List<TaskTable>()
                : await _context.Tasks
                    .Where(t =>
                        t.ParentTaskCode != null &&
                        parentCodes.Contains(t.ParentTaskCode))
                    .ToListAsync();

            var result = tasks.Select(t =>
            {
                var members = taskMembers
                    .Where(tm => tm.TaskCode == t.TaskCode)
                    .ToList();
                var assignerId = members
                    .Select(tm => MemberUserId(tm.Assign_By))
                    .FirstOrDefault(id => id != null);
                usersById.TryGetValue(assignerId ?? 0, out var assigner);

                int subtasksTotal = t.AllowSubtasks
                    ? childRows.Count(c => c.ParentTaskCode == t.TaskCode)
                    : 0;
                int subtasksCompleted = t.AllowSubtasks
                    ? childRows.Count(c =>
                        c.ParentTaskCode == t.TaskCode &&
                        !string.IsNullOrWhiteSpace(c.Status) &&
                        c.Status.Trim().Equals(
                            "completed",
                            StringComparison.OrdinalIgnoreCase))
                    : 0;

                var mine = members.FirstOrDefault(tm =>
                    MemberUserId(tm.Assign_To) == adminId);

                return new
                {
                    taskCode = t.TaskCode,
                    task = t.Task,
                    description = t.Description,
                    priority = t.Priority,
                    status = t.Status,
                    userStatus = mine?.UserStatus,
                    createdAt = t.Created_At,
                    dueDate = t.Due_Date,
                    totalMembers = t.Members,

                    assignedBy = assigner?.Name ?? "N/A",
                    assignerRole = assigner?.Role ?? "N/A",
                    assignerDepartment = assigner?.Department ?? "N/A",

                    assignedTo = members
                        .Where(tm => !string.IsNullOrEmpty(tm.Assign_To))
                        .Select(tm =>
                        {
                            var id = MemberUserId(tm.Assign_To);
                            usersById.TryGetValue(id ?? 0, out var user);
                            return user == null ? null : new
                            {
                                user.UserId,
                                user.Name,
                                user.Role,
                                user.Department,
                                userStatus = tm.UserStatus,
                                splitId = tm.SplitId
                            };
                        })
                        .Where(x => x != null)
                        .ToList(),

                    performanceType = t.PerformanceType,
                    quantity = t.Quantity,
                    completedQuantity = t.CompletedQuantity,
                    targetPercent = t.TargetPercent,
                    percentDirection = t.PercentDirection,
                    achievedPercent = t.AchievedPercent,
                    percentResult =
                        StaffWork_Track.Services.PercentPerformance.Result(
                            t.PercentDirection,
                            t.TargetPercent,
                            t.AchievedPercent),
                    quantitySplits = splits
                        .Where(s => s.TaskCode == t.TaskCode)
                        .Select(s => new
                        {
                            id = s.Id,
                            quantity = s.Quantity,
                            completedQuantity = s.CompletedQuantity
                        })
                        .ToList(),
                    allowSubtasks = t.AllowSubtasks,
                    parentTaskCode = t.ParentTaskCode,
                    subtasksTotal,
                    subtasksCompleted,
                    canCompleteMain =
                        !t.AllowSubtasks ||
                        subtasksCompleted == subtasksTotal
                };
            }).ToList();

            return Ok(new
            {
                adminId,
                totalTasks = result.Count,
                result
            });
        }

        static int? MemberUserId(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;
            var first = value.Split('-', 2)[0].Trim();
            return int.TryParse(first, out var id) ? id : null;
        }

        /// <summary>
        /// Assignee creates a dated subtask under a main task that allows subtasks.
        /// </summary>
        [Authorize]
        [HttpPost("create-subtask")]
        public async Task<IActionResult> CreateSubTask([FromBody] CreateSubTaskDto dto)
        {
            try
            {
                var userIdClaim = User.FindFirst("UserId");
                if (userIdClaim == null ||
                    !int.TryParse(userIdClaim.Value, out int userId))
                {
                    return Unauthorized("Invalid token or UserId.");
                }

                var user = await _context.Users
                    .FirstOrDefaultAsync(u => u.UserId == userId);

                if (user == null)
                    return NotFound("User not found.");

                if (dto == null)
                    return BadRequest("Request data is required.");

                if (string.IsNullOrWhiteSpace(dto.ParentTaskCode))
                    return BadRequest("ParentTaskCode is required.");

                if (string.IsNullOrWhiteSpace(dto.Task))
                    return BadRequest("Subtask title is required.");

                if (dto.Due_Date.Date < dto.Start_date.Date)
                    return BadRequest("Due date cannot be before start date.");

                var parent = await _context.Tasks
                    .FirstOrDefaultAsync(t => t.TaskCode == dto.ParentTaskCode);

                if (parent == null)
                    return NotFound("Main task not found.");

                if (!parent.AllowSubtasks)
                {
                    return BadRequest(
                        "This task does not allow subtasks.");
                }

                if (!string.IsNullOrWhiteSpace(parent.ParentTaskCode))
                {
                    return BadRequest(
                        "Cannot add a subtask under another subtask.");
                }

                if (!string.IsNullOrWhiteSpace(parent.Status) &&
                    parent.Status.Trim().Equals(
                        "completed",
                        StringComparison.OrdinalIgnoreCase))
                {
                    return BadRequest(
                        "Cannot add subtasks to a completed main task.");
                }

                var parentMember = await _context.TaskMembers
                    .FirstOrDefaultAsync(tm =>
                        tm.TaskCode == parent.TaskCode &&
                        !string.IsNullOrWhiteSpace(tm.Assign_To) &&
                        tm.Assign_To.StartsWith(userId + "-"));

                if (parentMember == null)
                {
                    return BadRequest(
                        "Only assignees of the main task can add subtasks.");
                }

                var parentStart = parent.Created_At.Date;
                var parentDue = parent.Due_Date.Date;
                if (dto.Start_date.Date < parentStart ||
                    dto.Due_Date.Date > parentDue)
                {
                    return BadRequest(new
                    {
                        message =
                            "Subtask dates must fall within the main task date range.",
                        mainStart = parentStart,
                        mainDue = parentDue
                    });
                }

                int nextTaskId =
                    (await _context.Tasks.MaxAsync(t => (int?)t.Id) ?? 0) + 1;
                string taskCode = "T" + nextTaskId;

                var priority = string.IsNullOrWhiteSpace(dto.Priority)
                    ? parent.Priority
                    : dto.Priority.Trim();

                var subtask = new TaskTable
                {
                    TaskCode = taskCode,
                    Task = dto.Task.Trim(),
                    Description = dto.Description?.Trim() ?? "",
                    Priority = priority,
                    Status = "Not Started",
                    Created_At = dto.Start_date,
                    Due_Date = dto.Due_Date,
                    Members = 1,
                    PerformanceType = "Default",
                    Quantity = null,
                    CompletedQuantity = 0,
                    AllowSubtasks = false,
                    ParentTaskCode = parent.TaskCode,
                    GoalCode = null
                };

                _context.Tasks.Add(subtask);
                await _context.SaveChangesAsync();

                // Copy all main-task assignees so any of them can complete the subtask.
                var parentMembers = await _context.TaskMembers
                    .Where(tm =>
                        tm.TaskCode == parent.TaskCode &&
                        !string.IsNullOrWhiteSpace(tm.Assign_To))
                    .ToListAsync();

                int tmCounter =
                    (await _context.TaskMembers.MaxAsync(tm => (int?)tm.Id) ?? 0) + 1;

                var assignBy = parentMember.Assign_By;
                if (string.IsNullOrWhiteSpace(assignBy))
                    assignBy = $"{user.UserId}-{user.Name}";

                var seenAssignees = new HashSet<string>(
                    StringComparer.OrdinalIgnoreCase);

                foreach (var pm in parentMembers)
                {
                    var assignTo = pm.Assign_To!.Trim();
                    if (!seenAssignees.Add(assignTo))
                        continue;

                    _context.TaskMembers.Add(new TaskMember
                    {
                        TMCode = "TM" + tmCounter++,
                        TaskCode = taskCode,
                        Assign_To = assignTo,
                        Assign_By = assignBy,
                        UserStatus = "Not Started",
                        Assigned_At = DateTime.Now,
                        SplitId = null
                    });
                }

                subtask.Members = seenAssignees.Count;
                await _context.SaveChangesAsync();

                return Ok(new
                {
                    message = "Subtask created successfully.",
                    taskCode,
                    parentTaskCode = parent.TaskCode,
                    task = subtask.Task,
                    description = subtask.Description,
                    priority = subtask.Priority,
                    status = subtask.Status,
                    createdAt = subtask.Created_At,
                    dueDate = subtask.Due_Date
                });
            }
            catch (Exception ex)
            {
                return StatusCode(500, new
                {
                    message = "An error occurred while creating the subtask.",
                    error = ex.Message
                });
            }
        }


        [HttpGet("usersgoallist/{adminId}")]
        public async Task<IActionResult> GetManagerTasks(int adminId)
        {
            try
            {
                var denied = await ConsultantAccess.DenyUser(this, _context, adminId);
                if (denied != null) return denied;

                // =========================================================
                // 1. Check user exists
                // =========================================================

                var admin = await _context.Users
                    .FirstOrDefaultAsync(u => u.UserId == adminId);

                if (admin == null)
                {
                    return NotFound(new
                    {
                        message = "User not found."
                    });
                }

                // =========================================================
                // 2. Get Goal IDs assigned to this user
                //    New structure:
                //
                //    GoalAssignments
                //    GoalId
                //    UserId
                // =========================================================

                var assignedGoalIds = await _context.GoalAssignment
                    .Where(a => a.UserId == adminId)
                    .Select(a => a.GoalId)
                    .Distinct()
                    .ToListAsync();


                if (!assignedGoalIds.Any())
                {
                    return Ok(new List<object>());
                }


                // =========================================================
                // 3. Get assigned goals
                // =========================================================

                var goals = await _context.Goal
                    .Where(g => assignedGoalIds.Contains(g.Id))
                    .OrderByDescending(g => g.Id)
                    .ToListAsync();


                // =========================================================
                // 4. Include parent Yearly goals
                //    If assigned goal is Monthly, also include its Yearly goal
                // =========================================================

                var parentGoalIds = goals
                    .Where(g => g.ParentGoalId.HasValue)
                    .Select(g => g.ParentGoalId!.Value)
                    .Distinct()
                    .ToList();

                if (parentGoalIds.Any())
                {
                    var parentGoals = await _context.Goal
                        .Where(g => parentGoalIds.Contains(g.Id))
                        .ToListAsync();

                    goals = goals
                        .Concat(parentGoals)
                        .GroupBy(g => g.Id)
                        .Select(g => g.First())
                        .OrderByDescending(g => g.Id)
                        .ToList();
                }


                // =========================================================
                // 5. Get goal codes
                // =========================================================

                var goalCodes = goals
                    .Where(g => !string.IsNullOrEmpty(g.GoalCode))
                    .Select(g => g.GoalCode!)
                    .ToList();


                // =========================================================
                // 6. Get tasks under these goals
                // =========================================================

                var tasks = await _context.Tasks
                    .Where(t =>
                        t.GoalCode != null &&
                        goalCodes.Contains(t.GoalCode))
                    .OrderByDescending(t => t.Created_At)
                    .ToListAsync();


                // =========================================================
                // 7. Get task members and users
                // =========================================================

                var taskCodes = tasks
                    .Where(t => !string.IsNullOrEmpty(t.TaskCode))
                    .Select(t => t.TaskCode!)
                    .Distinct()
                    .ToList();

                var taskMembers = taskCodes.Count == 0
                    ? new List<TaskMember>()
                    : await _context.TaskMembers
                        .Where(tm => taskCodes.Contains(tm.TaskCode))
                        .ToListAsync();

                var goalIds = goals.Select(g => g.Id).ToList();
                var goalAssignments = goalIds.Count == 0
                    ? new List<GoalAssignment>()
                    : await _context.GoalAssignment
                        .Where(a => goalIds.Contains(a.GoalId))
                        .ToListAsync();

                var userIds = new HashSet<int> { adminId };
                foreach (var goal in goals)
                    userIds.Add(goal.CreatedBy);
                foreach (var assignment in goalAssignments)
                    userIds.Add(assignment.UserId);
                foreach (var member in taskMembers)
                {
                    var assignedId = MemberUserId(member.Assign_To);
                    var assignerId = MemberUserId(member.Assign_By);
                    if (assignedId != null) userIds.Add(assignedId.Value);
                    if (assignerId != null) userIds.Add(assignerId.Value);
                }

                var users = await _context.Users
                    .Where(u => userIds.Contains(u.UserId))
                    .ToListAsync();

                var quantitySplits = taskCodes.Count == 0
                    ? new List<TaskQuantitySplit>()
                    : await _context.TaskQuantitySplit
                        .Where(s => taskCodes.Contains(s.TaskCode))
                        .ToListAsync();


                // =========================================================
                // 8. Build response
                // =========================================================

                var result = goals.Select(g =>
                {
                    // -----------------------------------------------------
                    // Tasks belonging to this goal
                    // -----------------------------------------------------

                    var tasksForGoal = tasks
                        .Where(t => t.GoalCode == g.GoalCode)

                        // -------------------------------------------------
                        // Only tasks where this admin/user is assigned
                        // -------------------------------------------------

                        .Where(t =>
                            taskMembers.Any(tm =>
                                tm.TaskCode == t.TaskCode &&
                                !string.IsNullOrEmpty(tm.Assign_To) &&
                                tm.Assign_To
                                    .Split('-')[0]
                                    .Trim() == adminId.ToString()
                            )
                        )

                        .Select(t =>
                        {
                            // =================================================
                            // Find task assigner
                            // =================================================

                            var assigner = taskMembers
                                .Where(tm =>
                                    tm.TaskCode == t.TaskCode &&
                                    !string.IsNullOrEmpty(tm.Assign_By))
                                .Select(tm =>
                                {
                                    var parts = tm.Assign_By!
                                        .Split('-', 2);

                                    if (!int.TryParse(parts[0], out int userId))
                                        return null;

                                    return users.FirstOrDefault(
                                        u => u.UserId == userId
                                    );
                                })
                                .FirstOrDefault(u => u != null);


                            // =================================================
                            // Find all users assigned to task
                            // =================================================

                            var assignedUsers = taskMembers
                                .Where(tm =>
                                    tm.TaskCode == t.TaskCode &&
                                    !string.IsNullOrEmpty(tm.Assign_To))
                                .Select(tm =>
                                {
                                    var userId = MemberUserId(tm.Assign_To);
                                    var user = users.FirstOrDefault(
                                        u => u.UserId == userId);
                                    if (user == null) return null;
                                    return new
                                    {
                                        UserId = user.UserId,
                                        Name = user.Name,
                                        Role = user.Role,
                                        Department = user.Department,
                                        userStatus = tm.UserStatus,
                                        splitId = tm.SplitId
                                    };
                                })
                                .Where(u => u != null)
                                .ToList();


                            // =================================================
                            // Task response
                            // =================================================

                            return new
                            {
                                taskCode = t.TaskCode,
                                task = t.Task,
                                description = t.Description,
                                priority = t.Priority,
                                status = t.Status,
                                createdAt = t.Created_At,
                                dueDate = t.Due_Date,
                                totalMembers = t.Members,
                                performanceType = t.PerformanceType,
                                quantity = t.Quantity,
                                completedQuantity = t.CompletedQuantity,
                                targetPercent = t.TargetPercent,
                                percentDirection = t.PercentDirection,
                                achievedPercent = t.AchievedPercent,
                                percentResult = StaffWork_Track.Services.PercentPerformance.Result(t.PercentDirection, t.TargetPercent, t.AchievedPercent),
                                allowSubtasks = t.AllowSubtasks,
                                quantitySplits = quantitySplits
                                    .Where(s => s.TaskCode == t.TaskCode)
                                    .Select(s => new
                                    {
                                        id = s.Id,
                                        quantity = s.Quantity,
                                        completedQuantity = s.CompletedQuantity
                                    })
                                    .ToList(),

                                assignedBy = assigner?.Name ?? "N/A",
                                assignerRole = assigner?.Role ?? "N/A",
                                assignerDepartment =
                                    assigner?.Department ?? "N/A",

                                assignedTo = assignedUsers
                            };
                        })
                        .ToList();


                    // =====================================================
                    // Get goal creator
                    // =====================================================

                    var creator = users.FirstOrDefault(
                        u => u.UserId == g.CreatedBy
                    );


                    // =====================================================
                    // Get assigned users for this goal
                    // =====================================================

                    var goalAssignedUsers = goalAssignments
                        .Where(a => a.GoalId == g.Id)
                        .Select(a =>
                            users.FirstOrDefault(
                                u => u.UserId == a.UserId
                            )
                        )
                        .Where(u => u != null)
                        .Select(u => new
                        {
                            UserId = u!.UserId,
                            Name = u.Name,
                            Role = u.Role,
                            Department = u.Department
                        })
                        .ToList();


                    // =====================================================
                    // Goal response
                    // =====================================================

                    return new
                    {
                        id = g.Id,
                        goalCode = g.GoalCode,
                        goalType = g.GoalType,
                        parentGoalId = g.ParentGoalId,

                        title = g.Title,
                        priority = g.Priority,

                        startDate = g.StartDate,
                        dueDate = g.DueDate,
                        completedDate = g.Completed_Date,

                        status = g.Status,
                        progress = g.Progress,
                    performanceType = g.PerformanceType,
                    targetPercent = g.TargetPercent,
                    percentDirection = g.PercentDirection,
                    achievedPercent = g.AchievedPercent,
                        goalpoints = g.Goalpoints,

                        createdBy = g.CreatedBy,
                        createdByName = creator?.Name ?? "N/A",
                        createdByDepartment =
                            creator?.Department ?? "N/A",

                        assignedUsers = goalAssignedUsers,

                        taskCount = tasksForGoal.Count,
                        tasks = tasksForGoal
                    };
                }).ToList();


                return Ok(result);
            }
            catch (Exception ex)
            {
                return StatusCode(500, new
                {
                    message = "An error occurred while getting assigned goals.",
                    error = ex.Message
                });
            }
        }


        [HttpGet("Managergoalsassigned/{adminId}")]
        public async Task<IActionResult> GetTasksAssignedByAdmin(int adminId)
        {
            try
            {
                // =========================================================
                // 1. Validate admin/manager
                // =========================================================

                var admin = await _context.Users
                    .FirstOrDefaultAsync(u => u.UserId == adminId);

                if (admin == null)
                    return NotFound(new
                    {
                        message = "Admin/Manager not found."
                    });


                // =========================================================
                // 2. Get goals CREATED BY this admin/manager
                //    New Goal table uses CreatedBy instead of Assign_By
                // =========================================================

                var goals = await _context.Goal
                    .Where(g => g.CreatedBy == adminId)
                    .OrderByDescending(g => g.Id)
                    .ToListAsync();

                if (!goals.Any())
                {
                    return Ok(new List<object>());
                }


                // =========================================================
                // 3. Get goal codes
                // =========================================================

                var goalCodes = goals
                    .Where(g => !string.IsNullOrEmpty(g.GoalCode))
                    .Select(g => g.GoalCode!)
                    .ToList();


                // =========================================================
                // 4. Get tasks under these goals
                // =========================================================

                var tasks = await _context.Tasks
                    .Where(t => t.GoalCode != null &&
                                goalCodes.Contains(t.GoalCode))
                    .OrderByDescending(t => t.Created_At)
                    .ToListAsync();


                // =========================================================
                // 5. Get TaskMembers
                // =========================================================

                var taskMembers = await _context.TaskMembers
                    .ToListAsync();


                // =========================================================
                // 6. Get users
                // =========================================================

                var users = await _context.Users
                    .ToListAsync();


                // =========================================================
                // 7. Build response
                // =========================================================

                var result = goals.Select(g =>
                {
                    // -----------------------------------------------------
                    // Tasks belonging to this goal
                    // -----------------------------------------------------

                    var tasksForGoal = tasks
                        .Where(t => t.GoalCode == g.GoalCode)

                        // Only tasks assigned BY this admin/manager
                        .Where(t =>
                            taskMembers.Any(tm =>
                                tm.TaskCode == t.TaskCode &&
                                !string.IsNullOrEmpty(tm.Assign_By) &&
                                tm.Assign_By
                                    .Split('-')[0]
                                    .Trim() == adminId.ToString()
                            )
                        )

                        .Select(t =>
                        {
                            // =================================================
                            // Find who assigned this task
                            // =================================================

                            var assigner = taskMembers
                                .Where(tm =>
                                    tm.TaskCode == t.TaskCode &&
                                    !string.IsNullOrEmpty(tm.Assign_By))
                                .Select(tm =>
                                {
                                    var parts = tm.Assign_By!
                                        .Split('-', 2);

                                    if (!int.TryParse(parts[0], out int userId))
                                        return null;

                                    return users.FirstOrDefault(
                                        u => u.UserId == userId
                                    );
                                })
                                .FirstOrDefault(u => u != null);


                            // =================================================
                            // Find users assigned to this task
                            // =================================================

                            var assignedTo = taskMembers
                                .Where(tm =>
                                    tm.TaskCode == t.TaskCode &&
                                    !string.IsNullOrEmpty(tm.Assign_To))
                                .SelectMany(tm =>
                                {
                                    var parts = tm.Assign_To!
                                        .Split('-', 2);

                                    if (!int.TryParse(parts[0], out int userId))
                                        return Enumerable.Empty<int>();

                                    return new[] { userId };
                                })
                                .Distinct()
                                .Select(userId =>
                                    users.FirstOrDefault(
                                        u => u.UserId == userId
                                    )
                                )
                                .Where(u => u != null)
                                .Select(u => new
                                {
                                    UserId = u!.UserId,
                                    Name = u.Name,
                                    Role = u.Role,
                                    Department = u.Department
                                })
                                .ToList();


                            // =================================================
                            // Task response
                            // =================================================

                            return new
                            {
                                taskCode = t.TaskCode,
                                task = t.Task,
                                description = t.Description,
                                priority = t.Priority,
                                status = t.Status,
                                createdAt = t.Created_At,
                                dueDate = t.Due_Date,
                                totalMembers = t.Members,
                                performanceType = t.PerformanceType,
                                quantity = t.Quantity,
                                completedQuantity = t.CompletedQuantity,
                                targetPercent = t.TargetPercent,
                                percentDirection = t.PercentDirection,
                                achievedPercent = t.AchievedPercent,
                                percentResult = StaffWork_Track.Services.PercentPerformance.Result(t.PercentDirection, t.TargetPercent, t.AchievedPercent),
                                allowSubtasks = t.AllowSubtasks,

                                assignedBy = assigner?.Name ?? "N/A",
                                assignerRole = assigner?.Role ?? "N/A",
                                assignerDepartment = assigner?.Department ?? "N/A",

                                assignedTo
                            };
                        })
                        .ToList();


                    // =====================================================
                    // Goal response
                    // =====================================================

                    return new
                    {
                        id = g.Id,
                        goalCode = g.GoalCode,
                        goalType = g.GoalType,
                        parentGoalId = g.ParentGoalId,

                        title = g.Title,
                        priority = g.Priority,

                        startDate = g.StartDate,
                        dueDate = g.DueDate,
                        completedDate = g.Completed_Date,

                        status = g.Status,
                        progress = g.Progress,
                    performanceType = g.PerformanceType,
                    targetPercent = g.TargetPercent,
                    percentDirection = g.PercentDirection,
                    achievedPercent = g.AchievedPercent,
                        goalpoints = g.Goalpoints,

                        // New Goal table
                        createdBy = g.CreatedBy,

                        createdByName = admin.Name,
                        createdByDepartment = admin.Department,

                        taskCount = tasksForGoal.Count,
                        tasks = tasksForGoal
                    };
                }).ToList();


                return Ok(result);
            }
            catch (Exception ex)
            {
                return StatusCode(500, new
                {
                    message = "An error occurred while getting manager goals and tasks.",
                    error = ex.Message
                });
            }
        }


[Authorize]
[HttpPut("update-task-status")]
public async Task<IActionResult> UpdateTaskStatus(
    [FromBody] UpdateTaskStatusDto dto)
        {
            try
            {
                // 1. GET CURRENT USER
                var userIdClaim = User.FindFirst("UserId");

                if (userIdClaim == null ||
                    !int.TryParse(userIdClaim.Value, out int userId))
                {
                    return Unauthorized("Invalid token or UserId.");
                }

                var user = await _context.Users
                    .FirstOrDefaultAsync(u => u.UserId == userId);

                if (user == null)
                    return NotFound("User not found.");

                // 2. VALIDATE REQUEST
                if (dto == null)
                    return BadRequest("Request data is required.");

                if (string.IsNullOrWhiteSpace(dto.TaskCode))
                    return BadRequest("TaskCode is required.");

                if (string.IsNullOrWhiteSpace(dto.Status))
                    return BadRequest("Status is required.");

                var requestedStatus = dto.Status.Trim().ToLowerInvariant();

                bool isCompleting = requestedStatus == "completed";

                // 3. GET TASK
                var task = await _context.Tasks
                    .FirstOrDefaultAsync(t => t.TaskCode == dto.TaskCode);

                if (task == null)
                    return NotFound("Task not found.");

                // Main task with AllowSubtasks: complete only after all children done.
                if (isCompleting && task.AllowSubtasks)
                {
                    var children = await _context.Tasks
                        .AsNoTracking()
                        .Where(t => t.ParentTaskCode == task.TaskCode)
                        .ToListAsync();

                    // No subtasks added: main task can be completed directly.
                    bool allChildrenDone = children.All(c =>
                        !string.IsNullOrWhiteSpace(c.Status) &&
                        c.Status.Trim().Equals(
                            "completed",
                            StringComparison.OrdinalIgnoreCase));

                    if (!allChildrenDone)
                    {
                        return BadRequest(new
                        {
                            message =
                                "Complete all subtasks before completing the main task."
                        });
                    }
                }

                // 4. GET CURRENT USER'S TASK MEMBER
                var taskMember = await _context.TaskMembers
                    .FirstOrDefaultAsync(tm =>
                        tm.TaskCode == task.TaskCode &&
                        !string.IsNullOrWhiteSpace(tm.Assign_To) &&
                        tm.Assign_To.StartsWith(userId + "-"));

                if (taskMember == null)
                    return BadRequest("User is not assigned to this task.");

                // 5. GET ALL TASK MEMBERS
                var allTaskMembers = await _context.TaskMembers
                    .Where(m => m.TaskCode == task.TaskCode)
                    .ToListAsync();

                // 6. CHECK WHETHER THIS IS A SPLIT TASK
                bool hasSplit = allTaskMembers.Any(m => m.SplitId.HasValue);

                // =========================================================
                // 7. SPLIT TASK
                // =========================================================
                if (hasSplit)
                {
                    // Require quantity ONLY when completing the task.
                    if (isCompleting)
                    {
                        if (!dto.CompletedQuantity.HasValue)
                        {
                            return BadRequest(new
                            {
                                message = "Completed quantity is required when completing the task.",
                                quantity = task.Quantity,
                                completedQuantity = task.CompletedQuantity
                            });
                        }

                        if (dto.CompletedQuantity.Value < 0)
                        {
                            return BadRequest(
                                "Completed quantity cannot be negative.");
                        }
                    }

                    // GET QUANTITY SHARES
                    var shares = await _context.TaskQuantitySplit
                        .Where(s => s.TaskCode == task.TaskCode)
                        .ToListAsync();

                    if (!shares.Any())
                    {
                        return BadRequest(
                            "Split task has no quantity shares.");
                    }

                    // CURRENT MEMBER MUST HAVE A SPLIT ID
                    if (!taskMember.SplitId.HasValue)
                    {
                        return BadRequest(
                            "This member is not assigned to a quantity share.");
                    }

                    // GET CURRENT MEMBER'S SPLIT
                    var currentSplit = shares.FirstOrDefault(s =>
                        s.Id == taskMember.SplitId.Value);

                    if (currentSplit == null)
                    {
                        return BadRequest(
                            "Quantity share not found for this member.");
                    }

                    // Extra over the assigned share is allowed (shown as extra on the goal).

                    // UPDATE MEMBER STATUS
                    taskMember.UserStatus = requestedStatus;

                    // Update quantity only when provided.
                    // For non-completion status changes, null means keep
                    // the existing completed quantity.
                    if (dto.CompletedQuantity.HasValue)
                    {
                        currentSplit.CompletedQuantity =
                            dto.CompletedQuantity.Value;
                    }

                    // CHECK WHETHER ALL SPLITS ARE COMPLETED
                    bool allSplitsCompleted = true;

                    foreach (var share in shares)
                    {
                        var shareMembers = allTaskMembers
                            .Where(m => m.SplitId == share.Id)
                            .ToList();

                        if (!shareMembers.Any())
                        {
                            allSplitsCompleted = false;
                            break;
                        }

                        bool allMembersCompleted = shareMembers.All(m =>
                            !string.IsNullOrWhiteSpace(m.UserStatus) &&
                            m.UserStatus.Trim().Equals(
                                "completed",
                                StringComparison.OrdinalIgnoreCase));

                        if (!allMembersCompleted)
                        {
                            allSplitsCompleted = false;
                            break;
                        }
                    }

                    // UPDATE MAIN TASK COMPLETED QUANTITY
                    task.CompletedQuantity = shares
                        .Sum(s => s.CompletedQuantity);

                    // UPDATE MAIN TASK STATUS
                    task.Status = allSplitsCompleted
                        ? "completed"
                        : "inprogress";
                }

                // =========================================================
                // 8. NORMAL TASK (NO SPLIT)
                // =========================================================
                else
                {
                    // Require quantity only when completing a task
                    // that has a defined quantity.
                    if (isCompleting && task.Quantity.HasValue)
                    {
                        if (!dto.CompletedQuantity.HasValue)
                        {
                            return BadRequest(new
                            {
                                message = "Completed quantity is required when completing the task.",
                                quantity = task.Quantity,
                                completedQuantity = task.CompletedQuantity
                            });
                        }

                        if (dto.CompletedQuantity.Value < 0)
                        {
                            return BadRequest(
                                "Completed quantity cannot be negative.");
                        }

                        // Extra over the task quantity is allowed.
                    }

                    // PERCENT TASK: achieved % is required on completion.
                    if (StaffWork_Track.Services.PercentPerformance
                            .IsPercent(task.PerformanceType) &&
                        task.TargetPercent.HasValue)
                    {
                        if (isCompleting)
                        {
                            if (!dto.CompletedPercent.HasValue)
                            {
                                return BadRequest(new
                                {
                                    message =
                                        "Achieved percentage is required when completing the task.",
                                    targetPercent = task.TargetPercent,
                                    percentDirection = task.PercentDirection
                                });
                            }

                            if (dto.CompletedPercent.Value < 0 ||
                                dto.CompletedPercent.Value > 100000)
                            {
                                return BadRequest(
                                    "Achieved percentage must be between 0 and 100000.");
                            }
                        }

                        if (dto.CompletedPercent.HasValue)
                        {
                            task.AchievedPercent =
                                Math.Round(dto.CompletedPercent.Value, 2);
                        }
                    }

                    // UPDATE CURRENT MEMBER STATUS
                    taskMember.UserStatus = requestedStatus;

                    // Update quantity only when provided.
                    // Status-only updates leave the existing quantity unchanged.
                    if (dto.CompletedQuantity.HasValue)
                    {
                        if (!task.Quantity.HasValue)
                        {
                            return BadRequest(
                                "This task does not have a defined quantity.");
                        }

                        if (dto.CompletedQuantity.Value < 0)
                        {
                            return BadRequest(
                                "Completed quantity cannot be negative.");
                        }

                        task.CompletedQuantity = dto.CompletedQuantity.Value;
                    }

                    if (isCompleting)
                    {
                        // Main task completed
                        task.Status = "completed";

                        // Complete the task for all assigned members
                        foreach (var member in allTaskMembers)
                        {
                            member.UserStatus = "completed";
                        }
                    }
                    else
                    {
                        // Other statuses do not require completed quantity
                        task.Status = requestedStatus;
                    }
                }

                // =========================================================
                // 9. UPDATE TASK COMPLETED DATE
                // =========================================================
                if (!string.IsNullOrWhiteSpace(task.Status) &&
                    task.Status.Trim().Equals(
                        "completed",
                        StringComparison.OrdinalIgnoreCase))
                {
                    var indiaTimeZone =
                        TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");

                    // Preserve the original completion date if already set.
                    if (task.Completed_Date == default(DateTime))
                    {
                        task.Completed_Date =
                            TimeZoneInfo.ConvertTimeFromUtc(
                                DateTime.UtcNow,
                                indiaTimeZone);
                    }
                }
                else
                {
                    task.Completed_Date = default(DateTime);
                }

                // =========================================================
                // 10. SAVE TASK, MEMBERS AND SPLITS
                // =========================================================
                await _context.SaveChangesAsync();

                // =========================================================
                // 11. UPDATE GOAL
                // =========================================================
                // Subtasks do not drive goal rollup; only top-level tasks.
                if (!string.IsNullOrWhiteSpace(task.GoalCode) &&
                    string.IsNullOrWhiteSpace(task.ParentTaskCode))
                {
                    var goal = await _context.Goal
                        .FirstOrDefaultAsync(g =>
                            g.GoalCode == task.GoalCode);

                    if (goal != null)
                    {
                        var goalTasks = await _context.Tasks
                            .Where(t =>
                                t.GoalCode == goal.GoalCode &&
                                t.ParentTaskCode == null)
                            .ToListAsync();

                        int total = goalTasks.Count;

                        int completed = goalTasks.Count(t =>
                            !string.IsNullOrWhiteSpace(t.Status) &&
                            t.Status.Trim().Equals(
                                "completed",
                                StringComparison.OrdinalIgnoreCase));

                        int notStarted = goalTasks.Count(t =>
                            !string.IsNullOrWhiteSpace(t.Status) &&
                            (
                                t.Status.Trim().Equals(
                                    "not started",
                                    StringComparison.OrdinalIgnoreCase)
                                ||
                                t.Status.Trim().Equals(
                                    "notstarted",
                                    StringComparison.OrdinalIgnoreCase)
                            ));

                        // UPDATE GOAL STATUS
                        if (total > 0 && completed == total)
                        {
                            goal.Status = "completed";

                            var indiaTimeZone =
                                TimeZoneInfo.FindSystemTimeZoneById(
                                    "Asia/Kolkata");

                            if (!goal.Completed_Date.HasValue)
                            {
                                goal.Completed_Date =
                                    TimeZoneInfo.ConvertTimeFromUtc(
                                        DateTime.UtcNow,
                                        indiaTimeZone);
                            }
                        }
                        else if (total > 0 && notStarted == total)
                        {
                            goal.Status = "not started";
                            goal.Completed_Date = null;
                        }
                        else
                        {
                            goal.Status = "inprogress";
                            goal.Completed_Date = null;
                        }

                        // UPDATE GOAL PROGRESS
                        goal.Progress = total == 0
                            ? 0
                            : (int)(((double)completed / total) * 100);

                        // UPDATE GOAL COMPLETED QUANTITY
                        if (goal.TargetQuantity.HasValue)
                        {
                            int completedQuantity = goalTasks
                                .Where(t => t.CompletedQuantity.HasValue)
                                .Sum(t => t.CompletedQuantity!.Value);

                            goal.CompletedQuantity = completedQuantity;
                        }
                        else
                        {
                            goal.CompletedQuantity = null;
                        }

                        // UPDATE GOAL ACHIEVED % (sum of its tasks' achieved %)
                        var percentValues = goalTasks
                            .Where(t =>
                                t.AchievedPercent.HasValue &&
                                StaffWork_Track.Services.PercentPerformance
                                    .IsPercent(t.PerformanceType))
                            .Select(t => t.AchievedPercent!.Value)
                            .ToList();

                        goal.AchievedPercent = percentValues.Count == 0
                            ? null
                            : Math.Round(percentValues.Sum(), 2);

                        await _context.SaveChangesAsync();
                    }
                }

                // =========================================================
                // 12. RESPONSE
                // =========================================================
                return Ok(new
                {
                    message = "Task status updated successfully.",
                    taskCode = task.TaskCode,
                    userId = userId,
                    status = task.Status,
                    targetPercent = task.TargetPercent,
                    percentDirection = task.PercentDirection,
                    achievedPercent = task.AchievedPercent,
                    percentResult =
                        StaffWork_Track.Services.PercentPerformance.Result(
                            task.PercentDirection,
                            task.TargetPercent,
                            task.AchievedPercent),
                    quantity = task.Quantity,
                    completedQuantity = task.CompletedQuantity,
                    pendingQuantity = task.Quantity.HasValue
                        ? Math.Max(
                            0,
                            task.Quantity.Value -
                            (task.CompletedQuantity ?? 0))
                        : (int?)null,
                    completedDate =
                        task.Completed_Date == default(DateTime)
                            ? (DateTime?)null
                            : task.Completed_Date
                });
            }
            catch (Exception ex)
            {
                return StatusCode(500, new
                {
                    message = "An error occurred while updating task status.",
                    error = ex.Message
                });
            }
        }


        [Authorize]
        [HttpPost("review-task")]
        public async Task<IActionResult> SubmitReview([FromBody] ReviewTaskDto dto)
        {
            if (dto == null)
                return BadRequest("Review data is required.");

            if (string.IsNullOrWhiteSpace(dto.TaskCode))
                return BadRequest("TaskCode is required.");

            if (dto.StaffId <= 0)
                return BadRequest("StaffId is required.");

            // Manager points are required for every review
            if (!dto.ManagerPoints.HasValue)
                return BadRequest("Manager Points are required.");

            if (dto.ManagerPoints.Value < 0 || dto.ManagerPoints.Value > 100)
                return BadRequest("Manager Points must be between 0 and 100.");

            if (dto.IsDelayJustified &&
                string.IsNullOrWhiteSpace(dto.DelayReason))
            {
                return BadRequest(
                    "Delay reason is required when delay is justified.");
            }

            var userIdClaim = User.FindFirst("UserId")?.Value;

            if (string.IsNullOrWhiteSpace(userIdClaim) ||
                !int.TryParse(userIdClaim, out int reviewerId))
            {
                return Unauthorized("Invalid User ID in token.");
            }

            var reviewer = await _context.Users
                .FirstOrDefaultAsync(u => u.UserId == reviewerId);

            if (reviewer == null)
                return BadRequest("Reviewer not found.");

            var task = await _context.Tasks
                .FirstOrDefaultAsync(t => t.TaskCode == dto.TaskCode);

            if (task == null)
                return NotFound("Task not found.");

            if (!string.IsNullOrWhiteSpace(task.ParentTaskCode))
            {
                return BadRequest(
                    "Subtasks are not reviewed. Review the main task only.");
            }

            if (!string.Equals(
                task.Status,
                "completed",
                StringComparison.OrdinalIgnoreCase))
            {
                return BadRequest("Task is not completed yet.");
            }

            // Find the staff member's task assignment
            var taskMember = await _context.TaskMembers
                .FirstOrDefaultAsync(tm =>
                    tm.TaskCode == dto.TaskCode &&
                    tm.Assign_To != null &&
                    tm.Assign_To.StartsWith(dto.StaffId.ToString() + "-"));

            if (taskMember == null)
            {
                return BadRequest(
                    "This staff member is not assigned to this task.");
            }

            // Prevent duplicate reviews for this staff member and task
            var alreadyReviewed = await _context.TaskReview
                .AnyAsync(r =>
                    r.TaskCode == dto.TaskCode &&
                    r.StaffId == dto.StaffId);

            if (alreadyReviewed)
            {
                return BadRequest(
                    "This task has already been reviewed for this staff member.");
            }

            // Default quantities for a non-split task
            int? assignedQuantity = task.Quantity;
            int? completedQuantity = task.CompletedQuantity;

            // Use this member's own quantities for a split task
            if (taskMember.SplitId.HasValue)
            {
                var split = await _context.TaskQuantitySplit
                    .FirstOrDefaultAsync(s =>
                        s.Id == taskMember.SplitId.Value &&
                        s.TaskCode == task.TaskCode);

                if (split != null)
                {
                    assignedQuantity = split.Quantity;
                    completedQuantity = split.CompletedQuantity;
                }
            }

            // Calculate system points separately
            int systemPoints = CalculateTaskScore(
                task.Due_Date,
                task.Completed_Date,
                task.Priority,
                task.EndTime,
                task.Created_At,
                assignedQuantity,
                completedQuantity,
                task.TargetPercent,
                task.PercentDirection,
                task.AchievedPercent
            );

            // System points maximum is 90
            systemPoints = Math.Clamp(systemPoints, 0, 90);

            // Manager points are ALWAYS the final points
            int finalPoints = dto.ManagerPoints.Value;

            var review = new TaskReview
            {
                TaskCode = dto.TaskCode,
                StaffId = dto.StaffId,

                ReviewedById = $"{reviewer.UserId}-{reviewer.Name}",

                SystemPoints = systemPoints,
                FinalPoints = finalPoints,

                IsDelayJustified = dto.IsDelayJustified,

                DelayReason = dto.IsDelayJustified
                    ? dto.DelayReason?.Trim()
                    : null,

                Comment = string.IsNullOrWhiteSpace(dto.Comment)
                    ? null
                    : dto.Comment.Trim(),

                ReviewedAt = DateTime.Now
            };

            _context.TaskReview.Add(review);
            await _context.SaveChangesAsync();

            // Update goal points when all assigned staff have been reviewed
            if (!string.IsNullOrWhiteSpace(task.GoalCode))
            {
                var goal = await _context.Goal
                    .FirstOrDefaultAsync(g => g.GoalCode == task.GoalCode);

                if (goal != null)
                {
                    var goalTasks = await _context.Tasks
                        .Where(t => t.GoalCode == goal.GoalCode)
                        .ToListAsync();

                    var goalTaskCodes = goalTasks
                        .Select(t => t.TaskCode)
                        .ToList();

                    var goalReviews = await _context.TaskReview
                        .Where(r => goalTaskCodes.Contains(r.TaskCode!))
                        .ToListAsync();

                    var goalMembers = await _context.TaskMembers
                        .Where(tm => goalTaskCodes.Contains(tm.TaskCode))
                        .ToListAsync();

                    bool allReviewed = true;

                    foreach (var member in goalMembers)
                    {
                        if (string.IsNullOrWhiteSpace(member.Assign_To))
                            continue;

                        var parts = member.Assign_To.Split(
                            '-',
                            StringSplitOptions.RemoveEmptyEntries);

                        if (parts.Length == 0 ||
                            !int.TryParse(parts[0].Trim(), out int memberStaffId))
                        {
                            continue;
                        }

                        bool reviewed = goalReviews.Any(r =>
                            r.TaskCode == member.TaskCode &&
                            r.StaffId == memberStaffId);

                        if (!reviewed)
                        {
                            allReviewed = false;
                            break;
                        }
                    }

                    if (allReviewed)
                    {
                        var taskAveragePoints = new List<int>();

                        foreach (var goalTask in goalTasks)
                        {
                            var taskReviews = goalReviews
                                .Where(r => r.TaskCode == goalTask.TaskCode)
                                .ToList();

                            if (taskReviews.Count == 0)
                                continue;

                            int average = (int)Math.Round(
                                taskReviews.Average(r => r.FinalPoints));

                            taskAveragePoints.Add(average);
                        }

                        if (taskAveragePoints.Count > 0)
                        {
                            int goalScore = CalculateGoalPoints(
                                taskAveragePoints,
                                goal.Priority,
                                goal.DueDate);

                            if (StaffWork_Track.Services.PercentPerformance
                                    .IsPercent(goal.PerformanceType) &&
                                goal.TargetPercent.HasValue)
                            {
                                goalScore = StaffWork_Track.Services
                                    .PercentPerformance.ApplyScore(
                                        goalScore,
                                        goal.PercentDirection,
                                        goal.TargetPercent,
                                        goal.AchievedPercent);
                            }

                            goal.Goalpoints = goalScore;

                            await _context.SaveChangesAsync();
                        }
                    }
                }
            }

            return Ok(new
            {
                message = "Review submitted successfully.",
                taskCode = dto.TaskCode,
                staffId = dto.StaffId,
                systemPoints = systemPoints,
                managerPoints = dto.ManagerPoints.Value,
                finalPoints = finalPoints,
                isDelayJustified = dto.IsDelayJustified,
                delayReason = dto.IsDelayJustified
                    ? dto.DelayReason?.Trim()
                    : null,
                comment = review.Comment,
                reviewedBy = $"{reviewer.UserId}-{reviewer.Name}"
            });
        }


        [Authorize]
        [HttpGet("completed-task")]
        public async Task<IActionResult> GetCompletedTaskPoints()
        {
            try
            {
                var userIdClaim = User.FindFirst("UserId")?.Value;

                if (!int.TryParse(userIdClaim, out int loggedInUserId))
                    return Unauthorized("Invalid UserId in token.");

                var loggedInUser = await _context.Users
                    .FirstOrDefaultAsync(u => u.UserId == loggedInUserId);

                if (loggedInUser == null)
                    return NotFound("User not found.");

                var roles = await _context.Roles.ToListAsync();

                var directorRole = roles.FirstOrDefault(r => r.Position == 1);
                var divisionHeadRole = roles.FirstOrDefault(r => r.Position == 2);
                var managerRole = roles.FirstOrDefault(r => r.Position == 3);

                if (directorRole == null ||
                    divisionHeadRole == null ||
                    managerRole == null)
                {
                    return BadRequest(
                        "Director, Operation Head, or Manager role is not configured.");
                }

                string directorRoleId = directorRole.Position.ToString();
                string divisionHeadRoleId = divisionHeadRole.Position.ToString();
                string managerRoleId = managerRole.Position.ToString();

                string loggedInRole = loggedInUser.Role?.Trim() ?? "";

                var allUsers = await _context.Users.ToListAsync();
                var departments = await _context.Departments.ToListAsync();
                var departmentAccess = await _context.DepartmentAccess.ToListAsync();

                var allowedUserIds = new HashSet<int>();

                // =====================================================
                // POSITION 1: DIRECTOR
                // Operation Heads + standalone Managers only.
                // Exclude Managers under any Operation Head.
                // =====================================================
                if (loggedInRole == directorRoleId)
                {
                    var divisionHeadIds = allUsers
                        .Where(u => u.Role?.Trim() == divisionHeadRoleId)
                        .Select(u => u.UserId)
                        .ToHashSet();

                    // Include Operation Heads themselves.
                    allowedUserIds.UnionWith(divisionHeadIds);

                    // Departments assigned to any Operation Head.
                    var divisionDepartmentIds = departmentAccess
                        .Where(a =>
                            divisionHeadIds.Contains(a.UserId) &&
                            a.SubDepartmentId > 0)
                        .Select(a => a.SubDepartmentId)
                        .ToHashSet();

                    var divisionDepartmentNames = departments
                        .Where(d => divisionDepartmentIds.Contains(d.Id))
                        .Select(d => d.DepartmentName?.Trim())
                        .Where(n => !string.IsNullOrWhiteSpace(n))
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);

                    // Only Managers whose departments are NOT assigned
                    // to a Operation Head.
                    var standaloneManagers = allUsers.Where(u =>
                        u.Role?.Trim() == managerRoleId &&
                        !string.IsNullOrWhiteSpace(u.Department) &&
                        !divisionDepartmentNames.Contains(u.Department.Trim()));

                    allowedUserIds.UnionWith(
                        standaloneManagers.Select(u => u.UserId));
                }

                // =====================================================
                // POSITION 2: Operation Head
                // Users belonging to departments assigned to this
                // Operation Head through DepartmentAccess.
                // =====================================================
                else if (loggedInRole == divisionHeadRoleId)
                {
                    var myDepartmentIds = departmentAccess
                        .Where(a =>
                            a.UserId == loggedInUserId &&
                            a.SubDepartmentId > 0)
                        .Select(a => a.SubDepartmentId)
                        .Distinct()
                        .ToHashSet();

                    var myDepartmentNames = departments
                        .Where(d => myDepartmentIds.Contains(d.Id))
                        .Select(d => d.DepartmentName?.Trim())
                        .Where(n => !string.IsNullOrWhiteSpace(n))
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);

                    var departmentUsers = allUsers.Where(u =>
                        u.UserId != loggedInUserId &&
                        !string.IsNullOrWhiteSpace(u.Department) &&
                        myDepartmentNames.Contains(u.Department.Trim()));

                    allowedUserIds.UnionWith(
                        departmentUsers.Select(u => u.UserId));
                }

                // =====================================================
                // POSITION 3: MANAGER
                // All other users in the Manager's department.
                // =====================================================
                else if (loggedInRole == managerRoleId)
                {
                    var departmentUsers = allUsers.Where(u =>
                        u.UserId != loggedInUserId &&
                        !string.IsNullOrWhiteSpace(loggedInUser.Department) &&
                        !string.IsNullOrWhiteSpace(u.Department) &&
                        string.Equals(
                            u.Department.Trim(),
                            loggedInUser.Department.Trim(),
                            StringComparison.OrdinalIgnoreCase));

                    allowedUserIds.UnionWith(
                        departmentUsers.Select(u => u.UserId));
                }
                else
                {
                    return Forbid();
                }

                // =====================================================
                // GET COMPLETED TASKS (main tasks only — not subtasks)
                // =====================================================
                var tasks = await _context.Tasks
                    .Where(t =>
                        t.ParentTaskCode == null &&
                        t.Status != null &&
                        t.Status.ToLower() == "completed")
                    .OrderByDescending(t => t.Completed_Date)
                    .ToListAsync();

                var taskMembers = await _context.TaskMembers.ToListAsync();
                var taskQuantitySplits =
                    await _context.TaskQuantitySplit.ToListAsync();
                var reviews = await _context.TaskReview.ToListAsync();

                var result = new List<object>();

                foreach (var task in tasks)
                {
                    var members = taskMembers
                        .Where(tm => tm.TaskCode == task.TaskCode)
                        .ToList();

                    foreach (var member in members)
                    {
                        if (string.IsNullOrWhiteSpace(member.Assign_To))
                            continue;

                        var parts = member.Assign_To.Split(
                            '-',
                            StringSplitOptions.RemoveEmptyEntries);

                        if (parts.Length == 0 ||
                            !int.TryParse(parts[0].Trim(), out int staffId))
                        {
                            continue;
                        }

                        // Return only tasks belonging to permitted users.
                        if (!allowedUserIds.Contains(staffId))
                            continue;

                        var user = allUsers.FirstOrDefault(
                            u => u.UserId == staffId);

                        if (user == null)
                            continue;

                        var review = reviews.FirstOrDefault(r =>
                            r.TaskCode == task.TaskCode &&
                            r.StaffId == staffId);

                        int? assignedQuantity = task.Quantity;
                        int? memberCompletedQuantity = task.CompletedQuantity;

                        // Use the member's quantities for split tasks.
                        if (member.SplitId.HasValue)
                        {
                            var split = taskQuantitySplits.FirstOrDefault(s =>
                                s.Id == member.SplitId.Value &&
                                s.TaskCode == task.TaskCode);

                            if (split != null)
                            {
                                assignedQuantity = split.Quantity;
                                memberCompletedQuantity = split.CompletedQuantity;
                            }
                        }

                        int systemPoints = CalculateTaskScore(
                            task.Due_Date,
                            task.Completed_Date,
                            task.Priority,
                            task.EndTime,
                            task.Created_At,
                            assignedQuantity,
                            memberCompletedQuantity,
                            task.TargetPercent,
                            task.PercentDirection,
                            task.AchievedPercent);

                        result.Add(new
                        {
                            taskCode = task.TaskCode,
                            task = task.Task,
                            description = task.Description,
                            priority = task.Priority,
                            status = task.Status,

                            createdAt = task.Created_At,
                            dueDate = task.Due_Date,

                            completedDate =
                                task.Completed_Date == default(DateTime)
                                    ? (DateTime?)null
                                    : task.Completed_Date,

                            staffId = user.UserId,
                            staffName = user.Name,
                            staffEmail = user.Email,
                            staffDepartment = user.Department,
                            staffRole = user.Role,

                            totalMembers = task.Members,
                            assignedTo = member.Assign_To,
                            taskMemberCode = member.TMCode,
                            userStatus = member.UserStatus,
                            splitId = member.SplitId,

                            quantity = assignedQuantity,
                            completedQuantity = memberCompletedQuantity,

                            pendingQuantity = assignedQuantity.HasValue
                                ? Math.Max(
                                    0,
                                    assignedQuantity.Value -
                                    (memberCompletedQuantity ?? 0))
                                : (int?)null,

                            performanceType = task.PerformanceType,
                            targetPercent = task.TargetPercent,
                            percentDirection = task.PercentDirection,
                            achievedPercent = task.AchievedPercent,
                            percentResult =
                                StaffWork_Track.Services.PercentPerformance.Result(
                                    task.PercentDirection,
                                    task.TargetPercent,
                                    task.AchievedPercent),
                            systemPoints = systemPoints,

                            reviewed = review != null,
                            finalPoints = review?.FinalPoints,
                            isDelayJustified = review?.IsDelayJustified ?? false,
                            delayReason = review?.DelayReason,
                            comment = review?.Comment,
                            reviewedAt = review?.ReviewedAt
                        });
                    }
                }

                return Ok(result);
            }
            catch (Exception ex)
            {
                return StatusCode(500, new
                {
                    message = "Failed to retrieve completed tasks.",
                    error = ex.Message
                });
            }
        }


        [HttpGet("getreview/{taskCode}")]
        public async Task<IActionResult> GetTaskReview(string taskCode)
        {
            try
            {
                var denied = await ConsultantAccess.DenyTask(this, _context, taskCode);
                if (denied != null) return denied;

                var reviews = await _context.TaskReview
                    .Where(r => r.TaskCode == taskCode)
                    .ToListAsync();

                if (reviews.Count == 0)
                {
                    return Ok(new List<object>());
                }

                // Get all staff IDs
                var staffIds = reviews
                    .Select(r => r.StaffId)
                    .Distinct()
                    .ToList();

                // Get all reviewer IDs
                var reviewerIds = reviews
                    .Where(r => !string.IsNullOrWhiteSpace(r.ReviewedById))
                    .Select(r =>
                    {
                        var parts = r.ReviewedById!.Split('-');

                        if (parts.Length > 0 &&
                            int.TryParse(parts[0], out int id))
                        {
                            return (int?)id;
                        }

                        return null;
                    })
                    .Where(id => id.HasValue)
                    .Select(id => id!.Value)
                    .Distinct()
                    .ToList();

                var userIds = staffIds
                    .Concat(reviewerIds)
                    .Distinct()
                    .ToList();

                var users = await _context.Users
                    .Where(u => userIds.Contains(u.UserId))
                    .ToDictionaryAsync(u => u.UserId, u => u.Name);

                var result = reviews.Select(review =>
                {
                    // Staff name
                    string staffName = "Unknown Staff";

                    if (users.TryGetValue(review.StaffId, out var name))
                    {
                        staffName = name;
                    }

                    // Reviewer name
                    string reviewedByName = "";

                    if (!string.IsNullOrWhiteSpace(review.ReviewedById))
                    {
                        var parts = review.ReviewedById.Split('-');

                        if (parts.Length > 0 &&
                            int.TryParse(parts[0], out int reviewerId))
                        {
                            if (users.TryGetValue(reviewerId, out var reviewerName))
                            {
                                reviewedByName = reviewerName;
                            }
                        }
                    }

                    return new
                    {
                        taskCode = review.TaskCode,

                        staffId = review.StaffId,
                        staffName = staffName,

                        systemPoints = review.SystemPoints,
                        finalPoints = review.FinalPoints,

                        isDelayJustified = review.IsDelayJustified,

                        delayReason = review.DelayReason,

                        comment = review.Comment,

                        reviewedBy = reviewedByName,

                        reviewedAt = review.ReviewedAt
                    };
                }).ToList();

                return Ok(result);
            }
            catch (Exception ex)
            {
                return StatusCode(
                    500,
                    new
                    {
                        message = "Failed to get task reviews",
                        error = ex.Message
                    }
                );
            }
        }


        /// //<summary>
        /// 5S points/groups are Auditor-only (Flutter role id 50).
        /// Users.Role may store the role id ("50") or a role name ("Auditor" / "FiveS").
        /// </summary>
        private async Task<IActionResult?> EnsureAuditorAsync()
        {
            // Prefer JWT Role claim (same value Flutter uses), fall back to DB.
            var roleValue = User.FindFirst("Role")?.Value?.Trim();

            var userIdClaim = User.FindFirst("UserId")?.Value;
            if (string.IsNullOrEmpty(userIdClaim) ||
                !int.TryParse(userIdClaim, out int userId))
            {
                return Unauthorized(new { message = "User ID not found in token." });
            }

            var user = await _context.Users
                .AsNoTracking()
                .FirstOrDefaultAsync(u => u.UserId == userId);

            if (user == null)
                return Unauthorized(new { message = "User not found." });

            if (string.IsNullOrWhiteSpace(roleValue))
                roleValue = user.Role?.Trim();

            if (string.IsNullOrEmpty(roleValue))
            {
                return StatusCode(403, new
                {
                    message = "Only Auditor can manage 5S points."
                });
            }

            // Resolve Roles row by id first (Users.Role is often "50"), then by name.
            Roles? role = null;
            if (int.TryParse(roleValue, out int roleId))
            {
                role = await _context.Roles
                    .AsNoTracking()
                    .FirstOrDefaultAsync(r => r.Id == roleId && r.Status == true);
            }

            if (role == null)
            {
                role = await _context.Roles
                    .AsNoTracking()
                    .FirstOrDefaultAsync(r =>
                        r.RoleName.ToLower() == roleValue.ToLower() &&
                        r.Status == true);
            }

            static bool NameLooksLikeAuditor(string? name)
            {
                if (string.IsNullOrWhiteSpace(name)) return false;
                var n = name.Trim().ToLowerInvariant();
                return n == "auditor"
                    || n == "fives"
                    || n == "five s"
                    || n == "5s"
                    || n == "5s auditor"
                    || n.Contains("auditor")
                    || n.Contains("5s");
            }

            // Auditor-only: role id 50 (app constant) or Auditor/FiveS naming.
            var isAuditor =
                roleValue == "50" ||
                (role != null && role.Id == 50) ||
                NameLooksLikeAuditor(roleValue) ||
                NameLooksLikeAuditor(role?.RoleName);

            if (!isAuditor)
            {
                return StatusCode(403, new
                {
                    message = "Only Auditor can manage 5S points."
                });
            }

            return null;
        }

        private static string FiveSDbErrorMessage(Exception ex)
        {
            // Always prefer the real MySQL/EF message — do not hide it behind a wrong "tables missing" text.
            var text = (ex.InnerException?.Message ?? ex.Message) ?? string.Empty;
            if (string.IsNullOrWhiteSpace(text))
                return "5S operation failed.";

            if (text.Contains("Unknown column", StringComparison.OrdinalIgnoreCase) &&
                text.Contains("GroupId", StringComparison.OrdinalIgnoreCase))
            {
                return "FiveSPoints is missing column GroupId. Run: ALTER TABLE FiveSPoints ADD COLUMN GroupId INT NULL;";
            }

            if (text.Contains("Unknown column", StringComparison.OrdinalIgnoreCase) &&
                (text.Contains("ZoneNo", StringComparison.OrdinalIgnoreCase) ||
                 text.Contains("Floor", StringComparison.OrdinalIgnoreCase) ||
                 text.Contains("TeamName", StringComparison.OrdinalIgnoreCase) ||
                 text.Contains("AuditorId", StringComparison.OrdinalIgnoreCase) ||
                 text.Contains("LeaderId", StringComparison.OrdinalIgnoreCase)))
            {
                return "FiveSGroups is missing the new group columns. Run the ALTER TABLE for ZoneNo, Floor, TeamName, AuditorId and LeaderId.";
            }

            if (text.Contains("Unknown table", StringComparison.OrdinalIgnoreCase) ||
                (text.Contains("doesn't exist", StringComparison.OrdinalIgnoreCase) &&
                 text.Contains("Table", StringComparison.OrdinalIgnoreCase)))
            {
                return $"Database object missing: {text}";
            }

            return text;
        }

        [Authorize]
        [HttpGet("fives-groups")]
        public async Task<IActionResult> GetFiveSGroups([FromQuery] string department)
        {
            try
            {
                var denied = await EnsureAuditorAsync();
                if (denied != null) return denied;

                if (string.IsNullOrWhiteSpace(department))
                    return BadRequest(new { message = "Department is required." });

                var dept = department.Trim();
                var allActive = await _context.FiveSGroups
                    .AsNoTracking()
                    .Where(g => g.IsActive)
                    .OrderBy(g => g.Name)
                    .ToListAsync();
                var groups = allActive
                    .Where(g => string.Equals(
                        g.Department?.Trim(),
                        dept,
                        StringComparison.OrdinalIgnoreCase))
                    .ToList();

                var groupIds = groups.Select(g => g.Id).ToList();
                var members = groupIds.Count == 0
                    ? new List<FiveSGroupMember>()
                    : await _context.FiveSGroupMembers
                        .AsNoTracking()
                        .Where(m => groupIds.Contains(m.GroupId))
                        .ToListAsync();

                var userIds = members.Select(m => m.UserId)
                    .Concat(groups.Where(g => g.AuditorId.HasValue).Select(g => g.AuditorId!.Value))
                    .Concat(groups.Where(g => g.LeaderId.HasValue).Select(g => g.LeaderId!.Value))
                    .Distinct()
                    .ToList();
                Dictionary<int, string> userNames;
                if (userIds.Count == 0)
                {
                    userNames = new Dictionary<int, string>();
                }
                else
                {
                    userNames = await _context.Users
                        .AsNoTracking()
                        .Where(u => userIds.Contains(u.UserId))
                        .ToDictionaryAsync(
                            u => u.UserId,
                            u => u.Name ?? string.Empty);
                }

                string NameOf(int? id) =>
                    id.HasValue && userNames.TryGetValue(id.Value, out var n) ? n : string.Empty;

                var result = groups.Select(g =>
                {
                    var memberIds = members
                        .Where(m => m.GroupId == g.Id)
                        .Select(m => m.UserId)
                        .ToList();
                    var memberPeople = memberIds
                        .Select(id => new
                        {
                            userId = id,
                            name = userNames.TryGetValue(id, out var n) ? n : string.Empty
                        })
                        .ToList();

                    var team = string.IsNullOrWhiteSpace(g.TeamName) ? g.Name : g.TeamName;
                    return new
                    {
                        id = g.Id,
                        department = g.Department,
                        name = team,
                        teamName = team,
                        zoneNo = g.ZoneNo,
                        floor = g.Floor,
                        auditorId = g.AuditorId,
                        auditorName = NameOf(g.AuditorId),
                        leaderId = g.LeaderId,
                        leaderName = NameOf(g.LeaderId),
                        memberIds,
                        members = memberPeople,
                        memberCount = memberPeople.Count
                    };
                });

                return Ok(result);
            }
            catch (Exception ex)
            {
                return StatusCode(500, new { message = FiveSDbErrorMessage(ex) });
            }
        }

        [Authorize]
        [HttpPost("fives-groups")]
        public async Task<IActionResult> CreateFiveSGroup([FromBody] CreateFiveSGroupDto dto)
        {
            try
            {
                var denied = await EnsureAuditorAsync();
                if (denied != null) return denied;

                if (dto == null)
                    return BadRequest(new { message = "Request body is required." });

                var teamName = (dto.TeamName ?? dto.Name ?? string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(dto.Department) ||
                    string.IsNullOrWhiteSpace(teamName))
                {
                    return BadRequest(new { message = "Area / department and team name are required." });
                }

                if (string.IsNullOrWhiteSpace(dto.ZoneNo) ||
                    string.IsNullOrWhiteSpace(dto.Floor))
                {
                    return BadRequest(new { message = "Zone no and floor are required." });
                }

                if (!dto.AuditorId.HasValue || dto.AuditorId.Value <= 0)
                    return BadRequest(new { message = "Select an auditor." });

                if (!dto.LeaderId.HasValue || dto.LeaderId.Value <= 0)
                    return BadRequest(new { message = "Select a leader." });

                if (dto.MemberIds == null || dto.MemberIds.Count == 0)
                {
                    return BadRequest(new { message = "Select at least one staff member." });
                }

                var department = dto.Department.Trim();
                var memberIds = dto.MemberIds
                    .Append(dto.LeaderId.Value)
                    .Distinct()
                    .ToList();

                var peopleIds = memberIds
                    .Append(dto.AuditorId.Value)
                    .Distinct()
                    .ToList();

                var validUsers = await _context.Users
                    .AsNoTracking()
                    .Where(u => peopleIds.Contains(u.UserId))
                    .Select(u => u.UserId)
                    .ToListAsync();

                if (validUsers.Count != peopleIds.Count)
                {
                    return BadRequest(new
                    {
                        message = "Auditor, leader or a member was not found."
                    });
                }

                var group = new FiveSGroup
                {
                    Department = department,
                    Name = teamName,
                    TeamName = teamName,
                    ZoneNo = dto.ZoneNo!.Trim(),
                    Floor = dto.Floor!.Trim(),
                    AuditorId = dto.AuditorId,
                    LeaderId = dto.LeaderId,
                    CreatedAt = DateTime.UtcNow,
                    IsActive = true
                };

                _context.FiveSGroups.Add(group);
                await _context.SaveChangesAsync();

                foreach (var id in memberIds)
                {
                    _context.FiveSGroupMembers.Add(new FiveSGroupMember
                    {
                        GroupId = group.Id,
                        UserId = id
                    });
                }

                await _context.SaveChangesAsync();

                return Ok(new
                {
                    message = "Group created successfully.",
                    id = group.Id
                });
            }
            catch (Exception ex)
            {
                return StatusCode(500, new { message = FiveSDbErrorMessage(ex) });
            }
        }

        [Authorize]
        [HttpDelete("fives-groups/{id}")]
        public async Task<IActionResult> DeactivateFiveSGroup(int id)
        {
            var denied = await EnsureAuditorAsync();
            if (denied != null) return denied;

            var group = await _context.FiveSGroups.FirstOrDefaultAsync(g => g.Id == id);
            if (group == null)
                return NotFound(new { message = "Group not found." });

            group.IsActive = false;
            await _context.SaveChangesAsync();

            return Ok(new { message = "Group deactivated." });
        }

        [Authorize]
        [HttpGet("fives-history")]
        public async Task<IActionResult> GetFiveSHistory(
            [FromQuery] string? department,
            [FromQuery] int? year,
            [FromQuery] int? month)
        {
            try
            {
                var denied = await EnsureAuditorAsync();
                if (denied != null) return denied;

                var query = _context.FiveSPoints.AsNoTracking().AsQueryable();

                if (year.HasValue)
                    query = query.Where(x => x.Year == year.Value);

                // month is optional — omit it to return every month for the year.
                if (month.HasValue && month.Value >= 1 && month.Value <= 12)
                    query = query.Where(x => x.Month == month.Value);

                var rows = await query
                    .OrderByDescending(x => x.Year)
                    .ThenByDescending(x => x.Month)
                    .ThenBy(x => x.GroupId)
                    .ThenBy(x => x.Id)
                    .ToListAsync();

                // Case-insensitive department filter in memory (MySQL EF safe).
                if (!string.IsNullOrWhiteSpace(department))
                {
                    var dept = department.Trim();
                    rows = rows
                        .Where(x => string.Equals(
                            x.Department?.Trim(),
                            dept,
                            StringComparison.OrdinalIgnoreCase))
                        .ToList();
                }

                var groupIds = rows
                    .Where(r => r.GroupId.HasValue)
                    .Select(r => r.GroupId!.Value)
                    .Distinct()
                    .ToList();

                Dictionary<int, string> groups;
                if (groupIds.Count == 0)
                {
                    groups = new Dictionary<int, string>();
                }
                else
                {
                    groups = await _context.FiveSGroups
                        .AsNoTracking()
                        .Where(g => groupIds.Contains(g.Id))
                        .ToDictionaryAsync(g => g.Id, g => g.Name);
                }

                // Per month: department average = avg of each group's points.
                var monthAvg = rows
                    .GroupBy(r => new { r.Year, r.Month })
                    .ToDictionary(
                        g => (g.Key.Year, g.Key.Month),
                        g =>
                        {
                            var byGroup = g
                                .GroupBy(x => x.GroupId ?? x.Id)
                                .Select(gg => gg.Average(x => x.Points))
                                .ToList();
                            return byGroup.Count == 0
                                ? 0m
                                : Math.Round(byGroup.Average(), 2);
                        });

                var result = rows.Select(r => new
                {
                    id = r.Id,
                    department = r.Department,
                    year = r.Year,
                    month = r.Month,
                    groupId = r.GroupId,
                    groupName = r.GroupId.HasValue && groups.ContainsKey(r.GroupId.Value)
                        ? groups[r.GroupId.Value]
                        : "Department",
                    points = r.Points,
                    departmentAverage = monthAvg.TryGetValue((r.Year, r.Month), out var avg)
                        ? avg
                        : 0m
                });

                return Ok(result);
            }
            catch (Exception ex)
            {
                return StatusCode(500, new { message = FiveSDbErrorMessage(ex) });
            }
        }

        [Authorize]
        [HttpPost("fiveSpoints")]
        public async Task<IActionResult> SaveWeekly5S([FromBody] SaveFiveSPointsDto model)
        {
            try
            {
                var denied = await EnsureAuditorAsync();
                if (denied != null) return denied;

                if (model == null)
                    return BadRequest(new { message = "Request body is required." });

                if (string.IsNullOrWhiteSpace(model.Department))
                    return BadRequest(new { message = "Department is required." });

                if (model.Month < 1 || model.Month > 12)
                    return BadRequest(new { message = "Invalid month." });

                if (model.GroupId <= 0)
                    return BadRequest(new { message = "Select a department group." });

                if (model.Points < 0 || model.Points > 100)
                    return BadRequest(new { message = "Points must be between 0 and 100." });

                var year = model.Year > 0 ? model.Year : DateTime.Now.Year;
                var department = model.Department.Trim();

                // Avoid MySQL EF ToLower() translation issues — filter in memory.
                var group = await _context.FiveSGroups
                    .AsNoTracking()
                    .FirstOrDefaultAsync(g => g.Id == model.GroupId && g.IsActive);

                if (group == null ||
                    !string.Equals(group.Department?.Trim(), department, StringComparison.OrdinalIgnoreCase))
                {
                    return BadRequest(new
                    {
                        message = "Group not found for this department."
                    });
                }

                // One row per department + year + month + group.
                var candidates = await _context.FiveSPoints
                    .Where(x =>
                        x.Year == year &&
                        x.Month == model.Month &&
                        x.GroupId == model.GroupId)
                    .OrderBy(x => x.Id)
                    .ToListAsync();

                var existing = candidates.FirstOrDefault(x =>
                    string.Equals(x.Department?.Trim(), department, StringComparison.OrdinalIgnoreCase));

                if (existing != null)
                {
                    existing.Points = model.Points;
                    existing.Department = department;
                }
                else
                {
                    _context.FiveSPoints.Add(new FiveSPoints
                    {
                        Department = department,
                        Year = year,
                        Month = model.Month,
                        GroupId = model.GroupId,
                        Points = model.Points
                    });
                }

                // The score also goes to the department of the leader and members,
                // so those departments receive this group's monthly 5S points.
                var memberIds = await _context.FiveSGroupMembers
                    .AsNoTracking()
                    .Where(m => m.GroupId == model.GroupId)
                    .Select(m => m.UserId)
                    .ToListAsync();

                if (group.LeaderId.HasValue && !memberIds.Contains(group.LeaderId.Value))
                    memberIds.Add(group.LeaderId.Value);

                var memberDepartments = memberIds.Count == 0
                    ? new List<string>()
                    : await _context.Users
                        .AsNoTracking()
                        .Where(u => memberIds.Contains(u.UserId) && u.Department != null)
                        .Select(u => u.Department!)
                        .ToListAsync();

                var targetDepartments = memberDepartments
                    .Append(department)
                    .Select(d => d.Trim())
                    .Where(d => d.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                foreach (var target in targetDepartments)
                {
                    if (string.Equals(target, department, StringComparison.OrdinalIgnoreCase))
                        continue;

                    var otherRows = await _context.FiveSPoints
                        .Where(x =>
                            x.Year == year &&
                            x.Month == model.Month &&
                            x.GroupId == model.GroupId)
                        .ToListAsync();

                    var other = otherRows.FirstOrDefault(x =>
                        string.Equals(x.Department?.Trim(), target, StringComparison.OrdinalIgnoreCase));

                    if (other != null)
                    {
                        other.Points = model.Points;
                        other.Department = target;
                    }
                    else
                    {
                        _context.FiveSPoints.Add(new FiveSPoints
                        {
                            Department = target,
                            Year = year,
                            Month = model.Month,
                            GroupId = model.GroupId,
                            Points = model.Points
                        });
                    }
                }

                await _context.SaveChangesAsync();

                // Department 5S = average of each group's points for this month.
                var monthRows = await _context.FiveSPoints
                    .AsNoTracking()
                    .Where(x => x.Year == year && x.Month == model.Month)
                    .ToListAsync();

                var groupScores = monthRows
                    .Where(x =>
                        x.GroupId.HasValue &&
                        string.Equals(
                            x.Department?.Trim(),
                            department,
                            StringComparison.OrdinalIgnoreCase))
                    .GroupBy(x => x.GroupId!.Value)
                    .Select(g => g.Average(x => x.Points))
                    .ToList();

                var departmentAverage = groupScores.Count == 0
                    ? 0m
                    : Math.Round(groupScores.Average(), 2);

                return Ok(new
                {
                    message = "5S points saved successfully.",
                    groupPoints = model.Points,
                    departmentAverage,
                    groupsScored = groupScores.Count,
                    departmentsUpdated = targetDepartments
                });
            }
            catch (Exception ex)
            {
                return StatusCode(500, new
                {
                    message = FiveSDbErrorMessage(ex),
                    detail = ex.InnerException?.Message ?? ex.Message
                });
            }
        }


        [Authorize]
        [HttpPost("apply-leave")]
        public async Task<IActionResult> ApplyLeave([FromBody] LeaveForm model)
        {
            if (!ModelState.IsValid)
                return BadRequest(ModelState);
            try
            {
                // ==============================
                // 1. Get logged-in user from JWT
                // ==============================
                var userIdClaim = User.FindFirst("UserId");
                var roleClaim = User.FindFirst("Role");
                if (userIdClaim == null)
                    return Unauthorized("User ID not found in token.");
                if (!int.TryParse(userIdClaim.Value, out int loggedInUserId))
                    return Unauthorized("Invalid User ID.");
                if (roleClaim == null)
                    return Unauthorized("Role not found in token.");
                string loggedInRole = roleClaim.Value;
                // ==============================
                // 2. Get sender
                // ==============================
                var sender = await _context.Users
                    .FirstOrDefaultAsync(u => u.UserId == model.SenderId);

                if (sender == null)
                    return NotFound("Sender not found");

                string senderRole = sender.Role;

                // ==============================
                // 4. Determine receiver
                // ==============================

                int receiverId;

                var senderDepartment = await _context.Departments
                    .FirstOrDefaultAsync(d => d.DepartmentName == sender.Department);

                if (senderDepartment == null)
                    return BadRequest($"Department '{sender.Department}' not found.");

                if (senderRole == "2")
                {
                    var director = await _context.Users
                        .FirstOrDefaultAsync(u => u.Role == "1");
                    if (director == null)
                        return BadRequest("Director not found.");
                    receiverId = director.UserId;
                }
                else if (senderRole == "3")
                {
                    var divisionHeadAccess = await _context.DepartmentAccess
                        .FirstOrDefaultAsync(x => x.SubDepartmentId == senderDepartment.Id);

                    if (divisionHeadAccess != null)
                    {
                        var divisionHead = await _context.Users
                            .FirstOrDefaultAsync(u =>
                                u.UserId == divisionHeadAccess.UserId &&
                                u.Role == divisionHeadAccess.RoleId.ToString());
                        if (divisionHead == null)
                            return BadRequest("Operation Head assigned to this department was not found.");
                        receiverId = divisionHead.UserId;
                    }
                    else
                    {
                        var director = await _context.Users
                            .FirstOrDefaultAsync(u => u.Role == "1");
                        if (director == null)
                            return BadRequest("Director not found.");
                        receiverId = director.UserId;
                    }
                }
                else
                {
                    var manager = await _context.Users
                        .FirstOrDefaultAsync(u =>
                            u.Department == sender.Department &&
                            u.Role == "3");
                    if (manager == null)
                        return BadRequest("Manager not found for this department.");
                    receiverId = manager.UserId;
                }

                // ==============================
                // 5. Leave types/categories
                // ==============================
                var types = model.LeaveType?
                    .Split(',')
                    .Select(x => x.Trim())
                    .ToList();
                var categories = model.LeaveTyp?
                    .Split(',')
                    .Select(x => x.Trim())
                    .ToList();
                int compensationDayCount =
                    categories?.Count(c => c == "Compensation") ?? 0;
                if (compensationDayCount > 1)
                    return BadRequest(
                        "Only one Compensation day is allowed per leave request"
                    );
                // ==============================
                // 6. Compensation validation
                // ==============================
                ExtraWork? matchedExtraWork = null;
                if (compensationDayCount == 1)
                {
                    if (model.CompensationExtraWorkId == null)
                        return BadRequest("Please select a compensation day");
                    matchedExtraWork = await _context.ExtraWork
                        .FirstOrDefaultAsync(e =>
                            e.Id == model.CompensationExtraWorkId &&
                            e.StaffId == model.SenderId &&
                            e.Status == "Approved" &&
                            !e.IsCompensationUsed);
                    if (matchedExtraWork == null)
                        return BadRequest(
                            "Selected compensation day is invalid or already used"
                        );
                }
                // ==============================
                // 7. Create leave rows
                // ==============================
                DateTime currentDate = model.FromDate;
                int index = 0;
                var leaveList = new List<LeaveForm>();
                LeaveForm? compensationLeaveRow = null;
                while (currentDate <= model.ToDate)
                {
                    string type = "Full Day";
                    if (types != null && index < types.Count)
                        type = types[index];
                    string category = "CL";
                    if (categories != null &&
                        index < categories.Count &&
                        !string.IsNullOrWhiteSpace(categories[index]))
                    {
                        category = categories[index];
                    }
                    decimal dayValue =
                        type.ToLower().Contains("half")
                            ? 0.5m
                            : 1m;
                    var leaveRow = new LeaveForm
                    {
                        SenderId = model.SenderId,
                        ReceiverId = receiverId,
                        Name = model.Name,
                        Designation = model.Designation,
                        Reason = model.Reason,
                        FromDate = currentDate,
                        ToDate = currentDate,
                        LeaveTyp = category,
                        LeaveType = type,
                        TotalDays = dayValue,
                        ContactNumber = model.ContactNumber,
                        Status = "Pending",
                        SubmittedDate = DateTime.Now,
                        ApprovedDate = null,
                        RejectionReason = null
                    };
                    leaveList.Add(leaveRow);
                    if (category == "Compensation")
                        compensationLeaveRow = leaveRow;
                    currentDate = currentDate.AddDays(1);
                    index++;
                }
                // ==============================
                // 8. Save leave
                // ==============================
                await _context.LeaveForm.AddRangeAsync(leaveList);
                await _context.SaveChangesAsync();
                // ==============================
                // 9. Mark compensation used
                // ==============================
                if (matchedExtraWork != null &&
                    compensationLeaveRow != null)
                {
                    compensationLeaveRow.CompensationExtraWorkId =
                        matchedExtraWork.Id;
                    matchedExtraWork.IsCompensationUsed = true;
                    await _context.SaveChangesAsync();
                }
                // ==============================
                // 10. Send notification
                // ==============================
                var receiver = await _context.Users
                    .FirstOrDefaultAsync(u => u.UserId == receiverId);
                if (receiver != null &&
                    !string.IsNullOrWhiteSpace(receiver.FcmToken))
                {
                    try
                    {
                        await _firebaseNotificationService.SendNotificationAsync(
                            receiver.FcmToken,
                            "Leave Request",
                            $"You received a leave request from {model.Name}"
                        );
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"FCM Error: {ex.Message}");
                    }
                }
                // ==============================
                // 11. Response
                // ==============================
                return Ok(new
                {
                    message = "Leave applied (split per day)",
                    receiverId = receiverId,
                    data = leaveList
                });
            }
            catch (Exception ex)
            {
                return StatusCode(500, new
                {
                    message = ex.Message
                });
            }
        }


        [Authorize]
        [HttpGet("leave-list")]
        public async Task<IActionResult> GetLeaveList()
        {
            try
            {

                var userIdClaim = User.FindFirst("UserId");

                if (userIdClaim == null)
                    return Unauthorized("User ID not found in token.");

                if (!int.TryParse(userIdClaim.Value, out int loggedInUserId))
                    return Unauthorized("Invalid User ID.");
                var currentUser = await _context.Users
                    .FirstOrDefaultAsync(u => u.UserId == loggedInUserId);

                if (currentUser == null)
                    return Unauthorized("User not found.");

                var leaves = await _context.LeaveForm
                    .Where(x => x.ReceiverId == loggedInUserId)
                    .OrderByDescending(x => x.SubmittedDate)
                    .ToListAsync();

                var senderIds = leaves
                    .Select(x => x.SenderId)
                    .Distinct()
                    .ToList();

                var users = await _context.Users
                    .Where(u => senderIds.Contains(u.UserId))
                    .ToDictionaryAsync(u => u.UserId);

                var result = leaves.Select(leave =>
                {
                    users.TryGetValue(leave.SenderId, out var sender);

                    return new
                    {
                        leave.Id,
                        leave.SenderId,
                        SenderName = sender?.Name ?? leave.Name,
                        SenderDepartment = sender?.Department,
                        leave.ReceiverId,
                        leave.Designation,
                        leave.Reason,
                        leave.FromDate,
                        leave.ToDate,
                        leave.LeaveTyp,
                        leave.LeaveType,
                        leave.TotalDays,
                        leave.ContactNumber,
                        leave.Status,
                        leave.SubmittedDate,
                        leave.ApprovedDate,
                        leave.RejectionReason,
                        leave.CompensationExtraWorkId
                    };
                }).ToList();

                return Ok(new
                {
                    message = "Leave list retrieved successfully.",
                    userId = loggedInUserId,
                    count = result.Count,
                    data = result
                });
            }
            catch (Exception ex)
            {
                return StatusCode(500, new
                {
                    message = "Error retrieving leave list.",
                    error = ex.Message
                });
            }
        }

        [Authorize]
        [HttpGet("get-leaves")]
        public async Task<IActionResult> GetLeaves()
        {
            var userIdClaim = User.Claims.FirstOrDefault(c => c.Type == "UserId")?.Value;
            var roleClaim = User.Claims.FirstOrDefault(c => c.Type == "Role")?.Value;

            if (userIdClaim == null || roleClaim == null)
                return Unauthorized("Invalid token");

            int userId = int.Parse(userIdClaim);
            string role = roleClaim;
            IQueryable<LeaveForm> query = _context.LeaveForm
     .Where(l => l.LeaveType != "Holiday"); 

            if (role == "1")
            {
            }
            else
            {    
                query = query.Where(l => l.SenderId == userId);
            }

            var result = await query
                .OrderByDescending(l => l.SubmittedDate)
                .ToListAsync();

            return Ok(result);
        }


        [Authorize]
        [HttpGet("get-department-leaves")]
        public async Task<IActionResult> GetDepartmentLeaves()
        {
            var userIdClaim = User.Claims
                .FirstOrDefault(c => c.Type == "UserId")?.Value;

            var roleClaim = User.Claims
                .FirstOrDefault(c => c.Type == "Role")?.Value;

            if (userIdClaim == null || roleClaim == null)
                return Unauthorized("Invalid token");

            if (roleClaim != "3" && roleClaim != "1")
                return Forbid("Access denied");

            if (!int.TryParse(userIdClaim, out int userId))
                return Unauthorized("Invalid user ID");

            var user = await _context.Users
                .FirstOrDefaultAsync(u => u.UserId == userId);

            if (user == null)
                return NotFound("User not found");

            // =====================================================
            // GET DEPARTMENT LEAVES
            // =====================================================

            var leaves = await _context.LeaveForm
                .Where(l =>
                    _context.Users.Any(u =>
                        u.UserId == l.SenderId &&
                        u.Department == user.Department
                    )
                    &&
                    (
                        l.LeaveType == null ||
                        !l.LeaveType.Trim().ToLower().Equals("holiday")
                    )
                )
                .OrderByDescending(l => l.SubmittedDate)
                .ToListAsync();

            // =====================================================
            // GET COMPENSATION EXTRA WORK IDs
            // =====================================================

            var compensationIds = leaves
                .Where(l => l.CompensationExtraWorkId.HasValue)
                .Select(l => l.CompensationExtraWorkId!.Value)
                .Distinct()
                .ToList();

            var extraWorks = await _context.ExtraWork
                .Where(e => compensationIds.Contains(e.Id))
                .ToDictionaryAsync(
                    e => e.Id,
                    e => e.WorkDate
                );

            // =====================================================
            // RETURN RESULT
            // =====================================================

            var result = leaves.Select(l => new
            {
                l.Id,
                l.SenderId,
                l.ReceiverId,
                l.Name,
                l.Designation,
                l.Reason,
                l.FromDate,
                l.ToDate,
                l.LeaveType,
                l.TotalDays,
                l.ContactNumber,
                l.Status,
                l.ApprovedDate,
                l.RejectionReason,
                l.SubmittedDate,
                l.ApplicationSource,
                l.LeaveTyp,
                l.CompensationExtraWorkId,

                // Compensation worked date
                CompensationWorkedDate =
                    l.CompensationExtraWorkId.HasValue &&
                    extraWorks.ContainsKey(l.CompensationExtraWorkId.Value)
                        ? extraWorks[l.CompensationExtraWorkId.Value]
                        : (DateTime?)null
            });

            return Ok(result);
        }

        [HttpPost("update-leave-status")]
        public async Task<IActionResult> UpdateLeaveStatus(
      [FromQuery] int id,
      [FromQuery] string status,
      [FromQuery] string? reason)
        {
            try
            {
                var leave = await _context.LeaveForm
                    .FirstOrDefaultAsync(l => l.Id == id);

                if (leave == null)
                    return NotFound("Leave not found");

                if (leave.Status != "Pending")
                    return BadRequest("Already processed");

                if (status == "Approved")
                {
                    leave.Status = "Approved";
                    leave.ApprovedDate = DateTime.Now;
                    leave.RejectionReason = null;
                }
                else if (status == "Rejected")
                {
                    if (string.IsNullOrEmpty(reason))
                        return BadRequest("Rejection reason required");

                    leave.Status = "Rejected";
                    leave.RejectionReason = reason;
                    leave.ApprovedDate = null;
                }
                else
                {
                    return BadRequest("Invalid status");
                }

                await _context.SaveChangesAsync();
                // ✅ Send notification to employee (who applied leave)
                var receiverId = leave.SenderId;

                // Get manager name (optional but better message)
                var manager = await _context.Users
                    .FirstOrDefaultAsync(u => u.UserId == leave.ReceiverId);

                string managerName = manager?.Name ?? "Manager";

                string message = status == "Approved"
                    ? $"Your leave request has been approved by {managerName}"
                    : $"Your leave request has been rejected by {managerName}";

                //_context.Notifications.Add(new Notification
                //{

                //    Title = "Leave Status",
                //    Message = message,
                //    SenderId = leave.ReceiverId, // manager
                //    ReceiverId = (long)receiverId, // employee

                //    RelatedId = leave.Id.ToString(),
                //    IsRead = false,

                //});

                // await _context.SaveChangesAsync();
                var employee = await _context.Users
            .FirstOrDefaultAsync(u => u.UserId == leave.SenderId);

                if (employee != null &&
                    !string.IsNullOrWhiteSpace(employee.FcmToken))
                {
                    try
                    {
                       

                        string title = status == "Approved"
                            ? "Leave Approved"
                            : "Leave Rejected";

                        string messagee = status == "Approved"
                            ? $"Your leave request has been approved by {managerName}"
                            : $"Your leave request has been rejected by {managerName}";

                        await _firebaseNotificationService.SendNotificationAsync(
                            employee.FcmToken,
                            title,
                            message
                        );

                        Console.WriteLine(
                            $"Leave status notification sent to employee {employee.UserId}"
                        );
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"FCM Error: {ex}");
                    }
                }
                else
                {
                    Console.WriteLine(
                        $"Employee {leave.SenderId} does not have an FCM token."
                    );
                }

                return Ok(new { message = "Updated successfully", data = leave });
            }
            catch (Exception ex)
            {
                return StatusCode(500, ex.Message);
            }
        }


        [Authorize]
        [HttpDelete("delete-leave/{id}")]
        public async Task<IActionResult> DeleteLeave(int id)
        {
            var userIdClaim = User.Claims.FirstOrDefault(c => c.Type == "UserId")?.Value;

            if (string.IsNullOrEmpty(userIdClaim))
                return Unauthorized("Invalid token");

            int userId = int.Parse(userIdClaim);

            var leave = await _context.LeaveForm
                .FirstOrDefaultAsync(l => l.Id == id);

            if (leave == null)
                return NotFound("Leave not found");

            if (leave.SenderId != userId)
                return Forbid("You can delete only your own leave");
            DateTime appliedDate = leave.SubmittedDate?.Date ?? DateTime.MinValue;

            if (DateTime.Today > appliedDate)
                return BadRequest("Cannot delete after applied date");

            if (leave.Status == "Approved")
                return BadRequest("Approved leave cannot be deleted");

            _context.LeaveForm.Remove(leave);
            await _context.SaveChangesAsync();

            return Ok("Leave day deleted successfully");
        }


        [HttpGet("available-compensation/{userId}")]
        public async Task<IActionResult> GetAvailableCompensation(int userId)
        {
            var list = await _context.ExtraWork
                .Where(e => e.StaffId == userId
                         && e.Status == "Approved"
                         && !e.IsCompensationUsed) 
                .OrderBy(e => e.WorkDate)
                .Select(e => new
                {
                    e.Id,
                    e.WorkDate 
                })
                .ToListAsync();

            return Ok(list);
        }


        [Authorize]
        [HttpPut("approve-extra-work/{id}")]
        public async Task<IActionResult> ApproveExtraWork(int id)
        {
            var managerIdClaim = User.Claims
                .FirstOrDefault(c => c.Type == "UserId")?.Value;

            var roleClaim = User.Claims
                .FirstOrDefault(c => c.Type == "Role")?.Value;

            if (managerIdClaim == null || roleClaim == null)
                return Unauthorized("Invalid token");

            if (roleClaim != "1" && roleClaim != "3")
                return Forbid("Access denied");

            int managerId = int.Parse(managerIdClaim);

            // Get manager
            var manager = await _context.Users
                .FirstOrDefaultAsync(u => u.UserId == managerId);

            if (manager == null)
                return NotFound("Manager not found");
            string managerName = manager?.Name ?? "Manager";
            // Get extra work
            var extraWork = await _context.ExtraWork
                .FirstOrDefaultAsync(e => e.Id == id);

            if (extraWork == null)
                return NotFound("Extra work not found");

            // Get employee
            var employee = await _context.Users
                .FirstOrDefaultAsync(u => u.UserId == extraWork.StaffId);

            if (employee == null)
                return NotFound("Employee not found");

            // Make sure employee belongs to manager's department
            if (manager.Department != employee.Department)
                return Forbid("Employee does not belong to your department");

            // Already processed
            if (extraWork.Status != "Pending")
            {
                return BadRequest(
                    $"Extra work is already {extraWork.Status}.");
            }

            // Approve
            extraWork.Status = "Approved";
            extraWork.VerifiedBy = managerId;

            await _context.SaveChangesAsync();


            if (employee != null &&
                !string.IsNullOrWhiteSpace(employee.FcmToken))
            {
                try
                {


                    if (manager != null)
                        managerName = manager.Name ?? "Manager";

                    string title = extraWork.Status == "Approved"
                        ? "Compensation Approved"
                        : "Compensation Rejected";

                    string message = extraWork.Status == "Approved"
                        ? $"Your Compensation request has been approved by {managerName}"
                        : $"Your Compensation request has been rejected by {managerName}";

                    await _firebaseNotificationService.SendNotificationAsync(
                        employee.FcmToken,
                        title,
                        message
                    );

                    Console.WriteLine(
                        $"Leave status notification sent to employee {employee.UserId}"
                    );
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"FCM Error: {ex}");
                }
            }

            return Ok(new
            {
                message = "Extra work approved successfully.",
                extraWorkId = extraWork.Id,
                approvedBy = managerId,
                status = extraWork.Status
            });
        }



        [Authorize]
        [HttpPost("apply-permission")]
        public async Task<IActionResult> ApplyPermission([FromBody] PermissionForm model)
        {
            if (!ModelState.IsValid)
                return BadRequest(ModelState);

            try
            {
                // =====================================================
                // 1. GET LOGGED-IN USER FROM JWT
                // =====================================================

                var userIdClaim = User.FindFirst("UserId")?.Value;
                var roleClaim = User.FindFirst("Role")?.Value;

                if (string.IsNullOrWhiteSpace(userIdClaim))
                    return Unauthorized("Invalid token.");

                if (!int.TryParse(userIdClaim, out int loggedInUserId))
                    return Unauthorized("Invalid User ID.");

                if (string.IsNullOrWhiteSpace(roleClaim))
                    return Unauthorized("Role not found in token.");

                string loggedInRole = roleClaim;

                // =====================================================
                // 2. GET SENDER
                // =====================================================
                // IMPORTANT:
                // Use JWT UserId, not model.SenderId
                // =====================================================

                var sender = await _context.Users
                    .FirstOrDefaultAsync(u => u.UserId == loggedInUserId);

                if (sender == null)
                    return NotFound("Sender not found.");

                string senderRole = sender.Role;

                // =====================================================
                // 3. VALIDATE TIME
                // =====================================================

                if (model.ToTime <= model.FromTime)
                {
                    return BadRequest(new
                    {
                        message =
                            "Invalid time range. ToTime must be greater than FromTime."
                    });
                }

                int requestedMinutes =
                    (int)(model.ToTime - model.FromTime).TotalMinutes;

                if (requestedMinutes <= 0)
                {
                    return BadRequest(new
                    {
                        message = "Invalid permission duration."
                    });
                }

                // =====================================================
                // 4. DETERMINE RECEIVER
                // =====================================================

                int receiverId;

                var senderDepartment = await _context.Departments
                    .FirstOrDefaultAsync(d =>
                        d.DepartmentName == sender.Department);

                if (senderDepartment == null)
                {
                    return BadRequest(
                        $"Department '{sender.Department}' not found."
                    );
                }

                // =====================================================
                // ROLE 2 = Operation Head
                // Operation Head -> Director
                // =====================================================

                if (senderRole == "2")
                {
                    var director = await _context.Users
                        .FirstOrDefaultAsync(u => u.Role == "1");

                    if (director == null)
                        return BadRequest("Director not found.");

                    receiverId = director.UserId;
                }

                // =====================================================
                // ROLE 3 = MANAGER
                // =====================================================

                else if (senderRole == "3")
                {
                    // Check whether this manager's department
                    // is assigned under a Operation Head.
                    var divisionHeadAccess =
                        await _context.DepartmentAccess
                            .FirstOrDefaultAsync(x =>
                                x.SubDepartmentId == senderDepartment.Id);

                    // -------------------------------------------------
                    // Manager under Operation Head
                    // -> Operation Head
                    // -------------------------------------------------

                    if (divisionHeadAccess != null)
                    {
                        var divisionHead = await _context.Users
                            .FirstOrDefaultAsync(u =>
                                u.UserId == divisionHeadAccess.UserId &&
                                u.Role == "2");

                        if (divisionHead == null)
                        {
                            return BadRequest(
                                "Operation Head assigned to this department was not found."
                            );
                        }

                        receiverId = divisionHead.UserId;
                    }

                    // -------------------------------------------------
                    // Manager not under Operation Head
                    // -> Director
                    // -------------------------------------------------

                    else
                    {
                        var director = await _context.Users
                            .FirstOrDefaultAsync(u => u.Role == "1");

                        if (director == null)
                            return BadRequest("Director not found.");

                        receiverId = director.UserId;
                    }
                }

                // =====================================================
                // STAFF / OTHER ROLES
                // -> MANAGER OF THEIR OWN DEPARTMENT
                // =====================================================

                else
                {
                    var manager = await _context.Users
                        .FirstOrDefaultAsync(u =>
                            u.Department == sender.Department &&
                            u.Role == "3");

                    if (manager == null)
                    {
                        return BadRequest(
                            "Manager not found for this department."
                        );
                    }

                    receiverId = manager.UserId;
                }

                // =====================================================
                // 5. MONTH CALCULATION
                // =====================================================

                var monthStart = new DateTime(
                    model.Date.Year,
                    model.Date.Month,
                    1
                );

                var nextMonth = monthStart.AddMonths(1);

                // =====================================================
                // 6. CALCULATE EXISTING PERMISSION
                // =====================================================

                var usedMinutesDecimal =
                    await _context.PermissionForm
                        .Where(p =>
                            p.SenderId == loggedInUserId &&
                            p.Date >= monthStart &&
                            p.Date < nextMonth &&
                            p.Status != "Rejected")
                        .SumAsync(p =>
                            (decimal?)p.TotalHours * 60m) ?? 0m;

                int existingPermissionMinutes =
                    (int)Math.Round(usedMinutesDecimal);

                int totalAfterRequest =
                    existingPermissionMinutes + requestedMinutes;

                // =====================================================
                // 7. PERMISSION RULES
                // =====================================================

                const int freePermissionMinutes = 60;
                const int halfDayBlockMinutes = 240;

                int requiredHalfDays = 0;

                if (totalAfterRequest > freePermissionMinutes)
                {
                    int excessMinutes =
                        totalAfterRequest - freePermissionMinutes;

                    requiredHalfDays =
                        (int)Math.Ceiling(
                            (double)excessMinutes /
                            halfDayBlockMinutes
                        );
                }

                // =====================================================
                // 8. EXISTING PERMISSION-EXCEEDED LEAVES
                // =====================================================

                int existingHalfDayLeaves =
                    await _context.LeaveForm
                        .Where(l =>
                            l.SenderId == loggedInUserId &&
                            l.FromDate >= monthStart &&
                            l.FromDate < nextMonth &&
                            l.ApplicationSource == "PermissionExceeded" &&
                            l.LeaveType == "First Half" &&
                            l.Status != "Rejected")
                        .CountAsync();

                bool createHalfDay =
                    requiredHalfDays > existingHalfDayLeaves;

                // =====================================================
                // 9. REQUESTED HOURS
                // =====================================================

                decimal requestedHours = Math.Round(
                    (decimal)requestedMinutes / 60m,
                    2
                );

                // =====================================================
                // 10. CREATE PERMISSION
                // =====================================================

                var permission = new PermissionForm
                {
                    // IMPORTANT
                    SenderId = loggedInUserId,

                    // Receiver determined above
                    ReceiverId = receiverId,

                    Name = model.Name,
                    Designation = model.Designation,
                    Reason = model.Reason,

                    Date = model.Date,

                    FromTime = model.FromTime,
                    ToTime = model.ToTime,

                    TotalHours = requestedHours,

                    Status = "Pending",

                    SubmittedDate = DateTime.Now
                };

                _context.PermissionForm.Add(permission);

                // =====================================================
                // 11. CREATE HALF DAY LOP IF REQUIRED
                // =====================================================

                LeaveForm? leave = null;

                if (createHalfDay)
                {
                    leave = new LeaveForm
                    {
                        SenderId = loggedInUserId,

                        // Same receiver as permission
                        ReceiverId = receiverId,

                        Name = model.Name,
                        Designation = model.Designation,
                        Reason = model.Reason,

                        FromDate = model.Date,
                        ToDate = model.Date,

                        LeaveType = "First Half",

                        TotalDays = 0.5m,

                        LeaveTyp = "LOP",

                        ApplicationSource = "PermissionExceeded",

                        Status = "Pending",

                        SubmittedDate = DateTime.Now,

                        ApprovedDate = null,
                        RejectionReason = null,

                        ContactNumber = null
                    };

                    _context.LeaveForm.Add(leave);
                }

                // =====================================================
                // 12. SAVE
                // =====================================================

                await _context.SaveChangesAsync();

                // =====================================================
                // 13. GET RECEIVER
                // =====================================================

                var receiver = await _context.Users
                    .FirstOrDefaultAsync(u =>
                        u.UserId == receiverId);

                // =====================================================
                // 14. SEND NOTIFICATION
                // =====================================================

                if (receiver != null &&
                    !string.IsNullOrWhiteSpace(receiver.FcmToken))
                {
                    try
                    {
                        if (createHalfDay)
                        {
                            await _firebaseNotificationService
                                .SendNotificationAsync(
                                    receiver.FcmToken,
                                    "Permission Request",
                                    $"You received a permission request and Half Day LOP request from {model.Name}."
                                );
                        }
                        else
                        {
                            await _firebaseNotificationService
                                .SendNotificationAsync(
                                    receiver.FcmToken,
                                    "Permission Request",
                                    $"You received a permission request from {model.Name}."
                                );
                        }
                    }
                    catch (Exception ex)
                    {
                        // Notification failure should NOT fail request
                        Console.WriteLine(
                            $"FCM Error: {ex.Message}"
                        );
                    }
                }

                // =====================================================
                // 15. RESPONSE
                // =====================================================

                return Ok(new
                {
                    message = createHalfDay
                        ? "Permission applied successfully and Half Day LOP leave request created."
                        : "Permission applied successfully.",

                    applicationType = createHalfDay
                        ? "Permission + Leave"
                        : "Permission",

                    senderId = loggedInUserId,

                    receiverId = receiverId,

                    requestedMinutes = requestedMinutes,

                    requestedHours = requestedHours,

                    previousPermissionMinutes =
                        existingPermissionMinutes,

                    previousPermissionHours =
                        Math.Round(
                            (decimal)existingPermissionMinutes / 60m,
                            2
                        ),

                    totalPermissionMinutes =
                        totalAfterRequest,

                    totalPermissionHours =
                        Math.Round(
                            (decimal)totalAfterRequest / 60m,
                            2
                        ),

                    freePermissionMinutes =
                        freePermissionMinutes,

                    halfDayBlockMinutes =
                        halfDayBlockMinutes,

                    requiredHalfDays =
                        requiredHalfDays,

                    existingHalfDayLeaves =
                        existingHalfDayLeaves,

                    newHalfDayCreated =
                        createHalfDay,

                    data = new
                    {
                        permission,
                        leave
                    }
                });
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    $"ApplyPermission Error: {ex}"
                );

                return StatusCode(500, new
                {
                    message = "Failed to apply permission.",
                    error = ex.Message,
                    innerException = ex.InnerException?.Message
                });
            }
        }



        [Authorize]
        [HttpGet("my-received-permissions")]
        public async Task<IActionResult> GetMyReceivedPermissions()
        {
            try
            {
                // ============================================
                // 1. Get logged-in user ID from JWT
                // ============================================

                var userIdClaim = User.FindFirst("UserId")?.Value;

                if (string.IsNullOrWhiteSpace(userIdClaim))
                {
                    return Unauthorized("Invalid token.");
                }

                if (!int.TryParse(userIdClaim, out int receiverId))
                {
                    return Unauthorized("Invalid User ID.");
                }

                // ============================================
                // 2. Get permissions where
                //    logged-in user is Receiver
                // ============================================

                var permissions = await _context.PermissionForm
                    .Where(p => p.ReceiverId == receiverId)
                    .OrderByDescending(p => p.SubmittedDate)
                    .Select(p => new
                    {
                        p.Id,

                        p.SenderId,
                        p.ReceiverId,

                        p.Name,
                        p.Designation,
                        p.Reason,

                        p.Date,
                        p.FromTime,
                        p.ToTime,

                        p.TotalHours,

                        p.Status,
                        p.SubmittedDate
                    })
                    .ToListAsync();

                // ============================================
                // 3. Return response
                // ============================================

                return Ok(new
                {
                    message = "Received permission list fetched successfully.",
                    receiverId = receiverId,
                    count = permissions.Count,
                    permissions = permissions
                });
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    $"GetMyReceivedPermissions Error: {ex}"
                );

                return StatusCode(500, new
                {
                    message = "Failed to fetch received permission list.",
                    error = ex.Message,
                    innerException = ex.InnerException?.Message
                });
            }
        }

        [Authorize]
        [HttpGet("get-permissions")]
        public async Task<IActionResult> GetPermissions()
        {
            var userIdClaim = User.Claims.FirstOrDefault(c => c.Type == "UserId")?.Value;
            var roleClaim = User.Claims.FirstOrDefault(c => c.Type == "Role")?.Value;

            if (userIdClaim == null || roleClaim == null)
                return Unauthorized("Invalid token");

            int userId = int.Parse(userIdClaim);
            string role = roleClaim;

            IQueryable<PermissionForm> query = _context.PermissionForm;

            if (role == "1")
            {
                // Director sees all permissions
            }
            else
            {
                // Staff / others → only their permissions
                query = query.Where(p => p.SenderId == userId);
            }

            var result = await query
                .OrderByDescending(p => p.SubmittedDate)
                .ToListAsync();

            return Ok(result);
        }


        [Authorize]
        [HttpGet("get-department-permissions")]
        public async Task<IActionResult> GetDepartmentPermissions()
        {
            var userIdClaim = User.Claims.FirstOrDefault(c => c.Type == "UserId")?.Value;
            var roleClaim = User.Claims.FirstOrDefault(c => c.Type == "Role")?.Value;

            if (userIdClaim == null || roleClaim == null)
                return Unauthorized("Invalid token");

            if (roleClaim != "3" && roleClaim != "1")
                return Forbid("Access denied");

            int userId = int.Parse(userIdClaim);

            var user = await _context.Users
                .FirstOrDefaultAsync(u => u.UserId == userId);

            if (user == null)
                return NotFound("User not found");

            var result = await _context.PermissionForm
                .Where(p => _context.Users.Any(u =>
                    u.UserId == p.SenderId &&
                    u.Department == user.Department))
                .OrderByDescending(p => p.SubmittedDate)
                .ToListAsync();

            return Ok(result);
        }


        [HttpPost("update-permission-status")]
        public async Task<IActionResult> UpdatePermissionStatus( [FromQuery] int id,string status)
        {
            try
            {
                var permission = await _context.PermissionForm
                    .FirstOrDefaultAsync(p => p.Id == id);

                if (permission == null)
                    return NotFound("Permission not found");

                if (permission.Status != "Pending")
                    return BadRequest("Already processed");

                if (status == "Approved")
                {
                    permission.Status = "Approved";
                }
                else if (status == "Rejected")
                {
                    permission.Status = "Rejected";
                }
                else
                {
                    return BadRequest("Invalid status");
                }

                await _context.SaveChangesAsync();

                // Send notification to employee
                var manager = await _context.Users
                    .FirstOrDefaultAsync(u => u.UserId == permission.ReceiverId);

                string managerName = manager?.Name ?? "Manager";

                string message = status == "Approved"
                    ? $"Your permission request has been approved by {managerName}"
                    : $"Your permission request has been rejected by {managerName}";

                var employee = await _context.Users
         .FirstOrDefaultAsync(u => u.UserId == permission.SenderId);

                if (employee != null &&
                    !string.IsNullOrWhiteSpace(employee.FcmToken))
                {
                    try
                    {


                        if (manager != null)
                            managerName = manager.Name ?? "Manager";

                        string title = status == "Approved"
                            ? "Permission Approved"
                            : "Permission Rejected";

                      

                        await _firebaseNotificationService.SendNotificationAsync(
                            employee.FcmToken,
                            title,
                            message
                        );

                        Console.WriteLine(
                            $"Permission status notification sent to employee {employee.UserId}"
                        );
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"FCM Error: {ex}");
                    }
                }
              

                //_context.Notifications.Add(new Notification
                //{

                //    Title = "Permission Status",
                //    Message = message,
                //    SenderId = permission.ReceiverId,
                //    ReceiverId = permission.SenderId,

                //    RelatedId = permission.Id.ToString(),
                //    IsRead = false,

                //});

                //await _context.SaveChangesAsync();

                return Ok(new
                {
                    message = "Permission status updated successfully",
                    data = permission
                });
            }
            catch (Exception ex)
            {
                return StatusCode(500, ex.Message);
            }
        }

        [HttpDelete("delete-permission/{id}")]
        public async Task<IActionResult> DeletePermission(int id)
        {
            try
            {
                var permission = await _context.PermissionForm
                    .FirstOrDefaultAsync(p => p.Id == id);

                if (permission == null)
                    return NotFound("Permission not found");

                if (permission.Status != "Pending")
                    return BadRequest("Only pending permissions can be deleted");

                _context.PermissionForm.Remove(permission);
                await _context.SaveChangesAsync();

                return Ok(new
                {
                    message = "Permission deleted successfully"
                });
            }
            catch (Exception ex)
            {
                return StatusCode(500, ex.Message);
            }
        } 

        [HttpPost("check-monthly")]
        public async Task<IActionResult> CheckMonthly(int staffId, int month, int year)
        {
            try
            {
                await _service.CalculateMonthly(staffId, month, year);
                return Ok("Calculation Done");
            }
            catch (Exception ex)
            {
                return StatusCode(500, ex.ToString());
            }
        }


        [Authorize]
        [HttpPost("punch-correction")]
        public async Task<IActionResult> CreatePunchCorrection([FromBody] PunchCorrectionDto dto)
        {
            if (!ModelState.IsValid)
                return BadRequest(ModelState);

            var userIdClaim = User.FindFirst("UserId");

            if (userIdClaim == null)
                return Unauthorized("Invalid token");

            int userId = int.Parse(userIdClaim.Value);

            var user = await _context.Users
                .FirstOrDefaultAsync(x => x.UserId == userId);

            if (user == null)
                return NotFound("User not found");

       
            // Don't allow duplicate request for same employee/date/type
            var existing = await _context.PunchCorrection
                .FirstOrDefaultAsync(x =>
                    x.UserId == userId &&
                    x.Date.Date == dto.Date.Date &&
                    x.CorrectionType == dto.CorrectionType &&
                    x.Status != "Rejected");

            if (existing != null)
            {
                return BadRequest(
                    "A punch correction already exists for this date.");
            }

            var correction = new PunchCorrection
            {
                UserId = userId,
                Date = dto.Date.Date,
                CorrectionType = dto.CorrectionType,
                PunchTime = dto.PunchTime,
                Reason = dto.Reason,
                Status = "Pending",
            };

            _context.PunchCorrection.Add(correction);

            await _context.SaveChangesAsync();

            var manager = await (
      from u in _context.Users
      join r in _context.Roles
          on u.Role equals r.Id.ToString()
      where u.Department == user.Department
            && r.RoleName == "Manager"
            && r.Status == true
      select u
  ).FirstOrDefaultAsync();

            // =====================================================
            // SEND NOTIFICATION TO MANAGER
            // =====================================================

            if (manager != null &&
                !string.IsNullOrWhiteSpace(manager.FcmToken))
            {
                try
                {
                    await _firebaseNotificationService.SendNotificationAsync(
                        manager.FcmToken,
                        "Punch Correction Request",
                        $"You received a punch correction request from {user.Name}"
                    );

                    Console.WriteLine(
                        $"Punch correction notification sent to manager {manager.UserId}"
                    );
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"FCM Error: {ex}");
                }
            }
            else
            {
                Console.WriteLine(
                    $"Manager not found or FCM token is empty for department {user.Department}"
                );
            }

            return Ok(new
            {
                message = "Punch correction request submitted successfully",
                id = correction.Id,
                status = correction.Status
            });
        }


        [Authorize]
        [HttpPut("punch-correction/{id}")]
        public async Task<IActionResult> ManagerPunchCorrection(int id,[FromBody] PunchCorrectionActionDto dto)
        {
            var userIdClaim = User.FindFirst("UserId");

            if (userIdClaim == null)
                return Unauthorized();

            int managerId = int.Parse(userIdClaim.Value);

            var correction = await _context.PunchCorrection
                .FirstOrDefaultAsync(x => x.Id == id);

            if (correction == null)
                return NotFound("Punch correction not found");

            if (correction.Status != "Pending")
                return BadRequest("This request has already been processed.");

            correction.ApprovedById = managerId;

            correction.Status = dto.Approved
                ? "Approved"
                : "Rejected";

            await _context.SaveChangesAsync();

            var employee = await _context.Users
.FirstOrDefaultAsync(u => u.UserId == correction.UserId);

            if (employee != null &&
                !string.IsNullOrWhiteSpace(employee.FcmToken))
            {
                try
                {

                    string title = correction.Status == "Approved"
                        ? "punch correction Approved"
                        : "punch correction Rejected";

                    string message = correction.Status == "Approved"
                        ? $"Your punch correction request has been approved by Manager"
                        : $"Your punch correction request has been rejected by Manager";

                    await _firebaseNotificationService.SendNotificationAsync(
                        employee.FcmToken,
                        title,
                        message
                    );

                    Console.WriteLine(
                        $"Leave status notification sent to employee {employee.UserId}"
                    );
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"FCM Error: {ex}");
                }
            }
          
            return Ok(new
            {
                message = dto.Approved
                    ? "Punch correction approved"
                    : "Punch correction rejected",

                status = correction.Status
            });
        }


        [Authorize]
        [HttpGet("department-punch-corrections")]
        public async Task<IActionResult> GetDepartmentPunchCorrections()
        {
            var userIdClaim = User.FindFirst("UserId");

            if (userIdClaim == null)
                return Unauthorized("Invalid token");

            if (!int.TryParse(userIdClaim.Value, out int loggedInUserId))
                return Unauthorized("Invalid UserId");

            // Get logged-in user
            var loggedInUser = await _context.Users
                .FirstOrDefaultAsync(x => x.UserId == loggedInUserId);

            if (loggedInUser == null)
                return NotFound("User not found");

            // Only Role 2 can access department list
            if (loggedInUser.Role != "3")
                return Forbid();

            // Get punch corrections of all users
            // belonging to the logged-in user's department
            var corrections = await (
                from correction in _context.PunchCorrection
                join user in _context.Users
                    on correction.UserId equals user.UserId
                where user.Department == loggedInUser.Department
                orderby correction.Date descending
                select new
                {
                    correction.Id,

                    correction.UserId,

                    // Get from Users table
                    EmployeeName = user.Name,
                    Department = user.Department,

                    correction.Date,
                    correction.CorrectionType,
                    correction.PunchTime,
                    correction.Reason,
                    correction.Status,

                    correction.ApprovedById,
                  
                }
            ).ToListAsync();

            return Ok(new
            {
                department = loggedInUser.Department,
                count = corrections.Count,
                data = corrections
            });
        }


        [Authorize]
        [HttpGet("my-punch-corrections")]
        public async Task<IActionResult> GetMyPunchCorrections()
        {
            var userIdClaim = User.FindFirst("UserId");

            if (userIdClaim == null)
                return Unauthorized("Invalid token");

            if (!int.TryParse(userIdClaim.Value, out int userId))
                return Unauthorized("Invalid UserId");

            var corrections = await (
                from correction in _context.PunchCorrection
                join user in _context.Users
                    on correction.UserId equals user.UserId
                where correction.UserId == userId
                orderby correction.Date descending
                select new
                {
                    correction.Id,

                    correction.UserId,

                    // From Users table
                    EmployeeName = user.Name,
                    Department = user.Department,

                    correction.Date,
                    correction.CorrectionType,
                    correction.PunchTime,
                    correction.Reason,
                    correction.Status,
                }
            ).ToListAsync();

            return Ok(new
            {
                count = corrections.Count,
                data = corrections
            });
        }


        [HttpPost("add-attitude-behaviour-score")]
        public async Task<IActionResult> AddAttitudeBehaviourScore([FromBody] AttitudeBehaviourScoreDto model)
        {
            if (!ModelState.IsValid)
                return BadRequest(ModelState);

            try
            {
                // Validate scores
                if (model.Communication < 1 || model.Communication > 5)
                    return BadRequest("Communication score must be between 1 and 5.");

                if (model.Punctuality < 1 || model.Punctuality > 5)
                    return BadRequest("Punctuality score must be between 1 and 5.");

                if (model.Integrity < 1 || model.Integrity > 5)
                    return BadRequest("Integrity score must be between 1 and 5.");

                // Find staff
                var staff = await _context.Users
                    .FirstOrDefaultAsync(u => u.UserId == model.StaffId);

                if (staff == null)
                    return NotFound("Staff not found.");

                // Normalize date to month
                var scoreMonth = new DateTime(
                    model.Date.Year,
                    model.Date.Month,
                    1
                );

                // Check duplicate score for same staff/month
                var existingScore = await _context.AttitudeBehaviourScore
                    .FirstOrDefaultAsync(x =>
                        x.StaffId == model.StaffId &&
                        x.Date.Year == scoreMonth.Year &&
                        x.Date.Month == scoreMonth.Month);

                if (existingScore != null)
                {
                    return Conflict(
                        "Attitude & Behaviour score already exists for this staff for this month."
                    );
                }

                // Calculate total
                int total =
                    model.Communication +
                    model.Punctuality +
                    model.Integrity;

                var score = new AttitudeBehaviourScore
                {
                    StaffId = model.StaffId,

                    Department = staff.Department ?? "",

                    Communication = model.Communication,

                    Punctuality = model.Punctuality,

                    Integrity = model.Integrity,

                    Total = total,

                    Date = scoreMonth
                };

                _context.AttitudeBehaviourScore.Add(score);

                await _context.SaveChangesAsync();

                return Ok(new
                {
                    message = "Attitude & Behaviour score added successfully.",
                    data = new
                    {
                        score.Id,
                        score.StaffId,
                        staff.Name,
                        score.Department,
                        score.Communication,
                        score.Punctuality,
                        score.Integrity,
                        score.Total,
                        score.Date
                    }
                });
            }
            catch (Exception ex)
            {
                return StatusCode(
                    500,
                    new
                    {
                        message = "Error while adding attitude & behaviour score.",
                        error = ex.Message
                    }
                );
            }
        }


        [Authorize]
        [HttpGet("department-attitude-behaviour-scores")]
        public async Task<IActionResult> GetDepartmentAttitudeBehaviourScores()
        {
            try
            {
                // ============================================================
                // 1. Get logged-in UserId from JWT
                // ============================================================
                var userIdClaim = User.FindFirst("UserId");

                if (userIdClaim == null)
                    return Unauthorized("User ID not found in token.");

                if (!int.TryParse(userIdClaim.Value, out int userId))
                    return Unauthorized("Invalid User ID.");

                // ============================================================
                // 2. Get logged-in user
                // ============================================================
                var loggedInUser = await _context.Users
                    .AsNoTracking()
                    .FirstOrDefaultAsync(u => u.UserId == userId);

                if (loggedInUser == null)
                    return NotFound("Logged-in user not found.");

                var role = loggedInUser.Role;

                // This will contain the users whose scores the logged-in user
                // is allowed to see.
                List<User> usersToShow;

                // ============================================================
                // ROLE 1 - DIRECTOR
                // Director can see:
                //     Operation Heads (Role 2)
                //     Managers      (Role 3)
                // ============================================================
                if (role == "1")
                {
                    usersToShow = await _context.Users
                        .AsNoTracking()
                        .Where(u =>
                            u.Role == "2" ||
                            u.Role == "3")
                        .OrderBy(u => u.Department)
                        .ThenBy(u => u.Name)
                        .ToListAsync();
                }

                // ============================================================
                // ROLE 2 - Operation Head
                // Get departments from DepartmentAccess
                // using SubDepartmentId
                //
                // IMPORTANT:
                // SubDepartmentId is int, so DO NOT use:
                //     .HasValue
                //     .Value
                // ============================================================
                else if (role == "2")
                {
                    var departmentAccess = await _context.DepartmentAccess
                        .AsNoTracking()
                        .Where(x => x.UserId == userId)
                        .ToListAsync();

                    if (!departmentAccess.Any())
                    {
                        return Ok(new
                        {
                            requestedBy = new
                            {
                                userId = loggedInUser.UserId,
                                name = loggedInUser.Name,
                                role = loggedInUser.Role,
                                department = loggedInUser.Department
                            },
                            count = 0,
                            scores = new List<object>()
                        });
                    }

                    // SubDepartmentId is int
                    var accessibleDepartmentIds = departmentAccess
                        .Select(x => x.SubDepartmentId)
                        .Where(id => id > 0)
                        .Distinct()
                        .ToList();

                    if (!accessibleDepartmentIds.Any())
                    {
                        return Ok(new
                        {
                            requestedBy = new
                            {
                                userId = loggedInUser.UserId,
                                name = loggedInUser.Name,
                                role = loggedInUser.Role,
                                department = loggedInUser.Department
                            },
                            count = 0,
                            scores = new List<object>()
                        });
                    }

                    // Get department names using Department IDs
                    var accessibleDepartments = await _context.Departments
                        .AsNoTracking()
                        .Where(d => accessibleDepartmentIds.Contains(d.Id))
                        .Select(d => d.DepartmentName)
                        .ToListAsync();

                    // Get Managers belonging to those departments
                    usersToShow = await _context.Users
                        .AsNoTracking()
                        .Where(u =>
                            u.Role == "3" &&
                            u.Department != null &&
                            accessibleDepartments.Contains(u.Department))
                        .OrderBy(u => u.Department)
                        .ThenBy(u => u.Name)
                        .ToListAsync();
                }

                // ============================================================
                // ROLE 3 - MANAGER
                // Manager can see STAFF from their own department
                //
                // Excludes:
                //     Director
                //     Operation Head
                //     Manager
                // ============================================================
                else if (role == "3")
                {
                    if (string.IsNullOrWhiteSpace(loggedInUser.Department))
                    {
                        return BadRequest("Manager department not found.");
                    }

                    var managerDepartment = loggedInUser.Department.Trim();

                    usersToShow = await _context.Users
                        .AsNoTracking()
                        .Where(u =>
                            u.Department != null &&
                            u.Department == managerDepartment &&
                            u.Role != "1" &&
                            u.Role != "2" &&
                            u.Role != "3")
                        .OrderBy(u => u.Name)
                        .ToListAsync();
                }

                // ============================================================
                // OTHER ROLES
                // ============================================================
                else
                {
                    return Forbid();
                }

                // ============================================================
                // 3. Get Attitude & Behaviour Scores
                // ============================================================
                var userIds = usersToShow
                    .Select(u => u.UserId)
                    .ToList();

                var scores = await _context.AttitudeBehaviourScore
                    .AsNoTracking()
                    .Where(score => userIds.Contains(score.StaffId))
                    .Join(
                        _context.Users.AsNoTracking(),
                        score => score.StaffId,
                        user => user.UserId,
                        (score, user) => new
                        {
                            score.Id,
                            StaffId = user.UserId,
                            StaffName = user.Name,
                            Department = user.Department,
                            Role = user.Role,

                            Communication = score.Communication,
                            Punctuality = score.Punctuality,
                            Integrity = score.Integrity,
                            Total = score.Total,

                            Date = score.Date
                        }
                    )
                    .OrderBy(x => x.Department)
                    .ThenBy(x => x.StaffName)
                    .ThenByDescending(x => x.Date)
                    .ToListAsync();

                // ============================================================
                // 4. Return response
                // ============================================================
                var roleName = await _context.Roles
    .AsNoTracking()
    .Where(r => r.Position.ToString() == loggedInUser.Role)
    .Select(r => r.RoleName)
    .FirstOrDefaultAsync();
                return Ok(new
                {
                    requestedBy = new
                    {
                        userId = loggedInUser.UserId,
                        name = loggedInUser.Name,
                        role = loggedInUser.Role,
                        department = loggedInUser.Department
                    },

                    accessLevel = roleName,

                    usersCount = usersToShow.Count,

                    scoreCount = scores.Count,

                    scores = scores
                });
            }
            catch (Exception ex)
            {
                return StatusCode(
                    500,
                    new
                    {
                        message = "Error while getting department attitude & behaviour scores.",
                        error = ex.Message,
                        innerError = ex.InnerException?.Message,
                        innerInnerError = ex.InnerException?.InnerException?.Message
                    }
                );
            }
        }



        [Authorize]
       [HttpPost("create_overtime")]
       public async Task<IActionResult> CreateOvertime(CreateOvertimeDto dto)
        {
            // Get UserId from JWT token
            var managerIdClaim = User.FindFirst("UserId");

            if (managerIdClaim == null)
                return Unauthorized("User ID not found in token.");

            if (!int.TryParse(managerIdClaim.Value, out int managerId))
                return Unauthorized("Invalid User ID.");

            // Validate overtime time
            if (dto.ToTime <= dto.FromTime)
                return BadRequest("To time must be greater than From time.");

            // Calculate total overtime hours
            decimal totalHours =
                (decimal)(dto.ToTime - dto.FromTime).TotalHours;

            var overtime = new OverTime
            {
                // Staff receiving overtime request
                Uid = dto.Uid,

                // Staff department
                Dept = dto.Dept,

                Date = dto.Date.Date,

                FromTime = dto.FromTime,
                ToTime = dto.ToTime,

                TotalHours = totalHours,

                Reason = dto.Reason,

                // Staff must accept/reject first
                StaffStatus = "Pending",

                // Manager approval comes after staff acceptance
                ManagerStatus = "Pending",

                StaffResponseReason = null,
                ManagerResponseReason = null,

                // Manager who created the request
                RequestedBy = managerId,

                Approved_by = null
            };

            _context.OverTime.Add(overtime);

            await _context.SaveChangesAsync();

            return Ok(new
            {
                message = "Overtime request sent successfully",
                overtimeId = overtime.Id
            });
        }


        [HttpPut("{id}/staff-response")]
        public async Task<IActionResult> StaffResponse(int id,StaffOvertimeResponseDto dto)
        {
            var uidClaim = User.FindFirst("UserId");

            if (uidClaim == null)
                return Unauthorized("User ID not found in token.");

            int uid = int.Parse(uidClaim.Value);

            var overtime = await _context.OverTime
                .FirstOrDefaultAsync(x => x.Id == id && x.Uid == uid);

            if (overtime == null)
                return NotFound("Overtime request not found.");

            if (overtime.StaffStatus != "Pending")
                return BadRequest("You have already responded to this overtime request.");

            if (dto.Status != "Accepted" &&
                dto.Status != "Rejected")
            {
                return BadRequest("Status must be Accepted or Rejected.");
            }

            if (dto.Status == "Rejected" &&
                string.IsNullOrWhiteSpace(dto.Reason))
            {
                return BadRequest("Reason is required when rejecting overtime.");
            }

            overtime.StaffStatus = dto.Status;
            overtime.StaffResponseReason =
                dto.Status == "Rejected" ? dto.Reason : null;

            await _context.SaveChangesAsync();

            return Ok(new
            {
                message = $"Overtime request {dto.Status.ToLower()} successfully"
            });
        }


        [HttpPut("{id}/manager-response")]
        public async Task<IActionResult> ManagerResponse(int id,ManagerOvertimeResponseDto dto)
        {
            var managerIdClaim = User.FindFirst("UserId");

            if (managerIdClaim == null)
                return Unauthorized("User ID not found in token.");

            if (!int.TryParse(managerIdClaim.Value, out int managerId))
                return Unauthorized("Invalid User ID in token.");

            var overtime = await _context.OverTime
                .FirstOrDefaultAsync(x => x.Id == id);

            if (overtime == null)
                return NotFound("Overtime request not found.");

            if (overtime.RequestedBy != managerId)
                return Forbid();

            if (overtime.StaffStatus != "Accepted")
                return BadRequest(
                    "Manager can respond only after staff accepts the overtime request.");

            if (overtime.ManagerStatus != "Pending")
                return BadRequest("Manager has already responded.");

            if (dto.Status != "Approved" &&
                dto.Status != "Rejected")
            {
                return BadRequest("Status must be Approved or Rejected.");
            }

            if (dto.Status == "Rejected" &&
                string.IsNullOrWhiteSpace(dto.Reason))
            {
                return BadRequest(
                    "Reason is required when rejecting overtime.");
            }

            overtime.ManagerStatus = dto.Status;

            overtime.ManagerResponseReason =
                dto.Status == "Rejected" ? dto.Reason : null;

            if (dto.Status == "Approved")
            {
                overtime.Approved_by = managerId;
            }

            await _context.SaveChangesAsync();

            return Ok(new
            {
                message = $"Overtime request {dto.Status.ToLower()} successfully"
            });
        }


        [Authorize]
        [HttpGet("department")]
        public async Task<IActionResult> GetDepartmentOvertime()
        {
            var managerIdClaim = User.FindFirst("UserId");

            if (managerIdClaim == null)
                return Unauthorized("User ID not found in token.");

            if (!int.TryParse(managerIdClaim.Value, out int managerId))
                return Unauthorized("Invalid User ID.");

            var manager = await _context.Users
                .FirstOrDefaultAsync(x => x.UserId == managerId);

            if (manager == null)
                return NotFound("Manager not found.");

            var overtime = await (
                from ot in _context.OverTime
                join staff in _context.Users
                    on ot.Uid equals staff.UserId
                where ot.Dept == manager.Department
                orderby ot.Date descending
                select new
                {
                    ot.Id,
                    ot.Uid,

                    // Staff details
                    StaffName = staff.Name, // change Name if your column is DisplayName/UserName etc.

                    ot.Dept,
                    ot.Date,
                    ot.FromTime,
                    ot.ToTime,
                    ot.TotalHours,
                    ot.Reason,

                    ot.StaffStatus,
                    ot.StaffResponseReason,

                    ot.ManagerStatus,
                    ot.ManagerResponseReason,

                    ot.RequestedBy,
                    ot.Approved_by
                }
            ).ToListAsync();

            return Ok(overtime);
        }

        [Authorize]
        [HttpGet("my")]
        public async Task<IActionResult> GetMyOvertime()
        {
            var userIdClaim = User.FindFirst("UserId");

            if (userIdClaim == null)
                return Unauthorized("User ID not found in token.");

            if (!int.TryParse(userIdClaim.Value, out int uid))
                return Unauthorized("Invalid User ID.");

            var overtime = await _context.OverTime
                .Where(x => x.Uid == uid)
                .OrderByDescending(x => x.Date)
                .ThenByDescending(x => x.Id)
                .Select(x => new
                {
                    x.Id,

                    x.Uid,

                    StaffName = _context.Users
                        .Where(u => u.UserId == x.Uid)
                        .Select(u => u.Name)
                        .FirstOrDefault(),

                    x.Dept,
                    x.Date,
                    x.FromTime,
                    x.ToTime,
                    x.TotalHours,
                    x.Reason,

                    x.StaffStatus,
                    x.StaffResponseReason,

                    x.ManagerStatus,
                    x.ManagerResponseReason,

                    x.RequestedBy,
                    x.Approved_by
                })
                .ToListAsync();

            return Ok(overtime);
        }

        [Authorize]
        [HttpPost("create-compensation")]
        public async Task<IActionResult> CreateExtraWork(
       [FromBody] CreateExtraWorkRequest request)
        {
            try
            {
                // Get logged-in manager ID from JWT
                var managerIdClaim =User.FindFirst("UserId");

                if (managerIdClaim == null)
                    return Unauthorized("User ID not found in token.");

                if (!int.TryParse(managerIdClaim.Value, out int managerId))
                    return Unauthorized("Invalid User ID.");


                var manager = await _context.Users
                    .FirstOrDefaultAsync(u => u.UserId == managerId);

                if (manager == null)
                {
                    return NotFound(new
                    {
                        message = "Manager not found."
                    });
                }

                if (request.WorkDate.Date < DateTime.Today)
                {
                    return BadRequest(new
                    {
                        message = "Work date cannot be in the past."
                    });
                }

                if (request.EndTime <= request.StartTime)
                {
                    return BadRequest(new
                    {
                        message = "End time must be after start time."
                    });
                }

                if (request.ExpectedHours <= 0)
                {
                    return BadRequest(new
                    {
                        message = "Expected hours must be greater than zero."
                    });
                }

                var extraWork = new ExtraWork
                {
                    ManagerId = managerId,

                    StaffId = request.StaffId,

                    TaskId = request.TaskId,

                    WorkType = request.WorkType,

                    WorkDate = request.WorkDate.Date,

                    ExpectedHours = request.ExpectedHours,

                    StartTime = request.StartTime,

                    EndTime = request.EndTime,

                    Reason = request.Reason,

                    Status = "Pending",

                    StaffRemarks = null,

                    ManagerRemarks = null,

                    VerifiedBy = null,

                    IsCompensationUsed = false
                };

                _context.ExtraWork.Add(extraWork);

                await _context.SaveChangesAsync();

                return Ok(new
                {
                    message = "Extra work request created successfully.",

                    extraWork = new
                    {
                        extraWork.Id,
                        extraWork.ManagerId,
                        extraWork.StaffId,
                        extraWork.TaskId,
                        extraWork.WorkType,
                        extraWork.WorkDate,
                        extraWork.ExpectedHours,
                        extraWork.StartTime,
                        extraWork.EndTime,
                        extraWork.Reason,
                        extraWork.Status,
                        extraWork.IsCompensationUsed
                    }
                });
            }
            catch (Exception ex)
            {
                return StatusCode(500, new
                {
                    message = "Failed to create extra work request.",
                    error = ex.Message
                });
            }
        }

        [Authorize]
        [HttpGet("my-extra-work")]
        public async Task<IActionResult> GetMyExtraWork()
        {
            try
            {
                var userIdClaim = User.FindFirst("UserId");

                if (userIdClaim == null)
                    return Unauthorized("User ID not found in token.");

                if (!int.TryParse(userIdClaim.Value, out int userId))
                    return Unauthorized("Invalid User ID.");

                var extraWorks = await _context.ExtraWork
                    .Where(e => e.StaffId == userId)
                    .OrderByDescending(e => e.WorkDate)
                    .ThenByDescending(e => e.Id)
                    .Select(e => new
                    {
                        e.Id,
                        e.ManagerId,
                        e.StaffId,
                        e.TaskId,
                        e.WorkType,
                        e.WorkDate,
                        e.ExpectedHours,
                        e.StartTime,
                        e.EndTime,
                        e.Reason,
                        e.Status,
                        e.StaffRemarks,
                        e.ManagerRemarks,
                        e.VerifiedBy,
                        e.IsCompensationUsed,

                        StaffName = _context.Users
                            .Where(u => u.UserId == e.StaffId)
                            .Select(u => u.Name)
                            .FirstOrDefault(),

                        ManagerName = _context.Users
                            .Where(u => u.UserId == e.ManagerId)
                            .Select(u => u.Name)
                            .FirstOrDefault()
                    })
                    .ToListAsync();

                return Ok(extraWorks);
            }
            catch (Exception ex)
            {
                return StatusCode(500, new
                {
                    message = "Failed to get your extra work.",
                    error = ex.Message
                });
            }
        }


        [Authorize]
        [HttpGet("department-extra-work")]
        public async Task<IActionResult> GetDepartmentExtraWork()
        {
            try
            {
                // 1. Get logged-in user's ID from JWT
                var userIdClaim = User.FindFirst("UserId")?.Value;

                if (!int.TryParse(userIdClaim, out int userId))
                {
                    return Unauthorized(new
                    {
                        message = "Invalid or missing User ID in token."
                    });
                }

                // 2. Get extra work created/managed by this logged-in manager only
                var extraWorks = await _context.ExtraWork
                    .Where(e => e.ManagerId == userId)
                    .OrderByDescending(e => e.WorkDate)
                    .ThenByDescending(e => e.Id)
                    .Select(e => new
                    {
                        e.Id,
                        e.ManagerId,
                        e.StaffId,

                        e.TaskId,

                        TaskName = _context.Tasks
                            .Where(t => t.TaskCode == e.TaskId)
                            .Select(t => t.Task)
                            .FirstOrDefault(),

                        e.WorkType,
                        e.WorkDate,
                        e.ExpectedHours,
                        e.StartTime,
                        e.EndTime,
                        e.Reason,
                        e.Status,
                        e.StaffRemarks,
                        e.ManagerRemarks,
                        e.VerifiedBy,
                        e.IsCompensationUsed,

                        StaffName = _context.Users
                            .Where(u => u.UserId == e.StaffId)
                            .Select(u => u.Name)
                            .FirstOrDefault(),

                        ManagerName = _context.Users
                            .Where(u => u.UserId == e.ManagerId)
                            .Select(u => u.Name)
                            .FirstOrDefault()
                    })
                    .ToListAsync();

                // 3. Return result
                return Ok(new
                {
                    count = extraWorks.Count,
                    extraWorks
                });
            }
            catch (Exception ex)
            {
                return StatusCode(500, new
                {
                    message = "Failed to get department extra work.",
                    error = ex.Message
                });
            }
        }

        [HttpGet("departments-extra-work")]
        public async Task<IActionResult> GetExtraWorkByDepartments(
    [FromQuery] string departments)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(departments))
                {
                    return BadRequest(new
                    {
                        message = "At least one department is required."
                    });
                }

                // Convert comma-separated departments into a list
                var departmentList = departments
                    .Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Select(d => d.Trim())
                    .Where(d => !string.IsNullOrWhiteSpace(d))
                    .Distinct()
                    .ToList();

                if (departmentList.Count == 0)
                {
                    return BadRequest(new
                    {
                        message = "At least one valid department is required."
                    });
                }

                // Get users belonging to the requested departments
                var staffIds = await _context.Users
                    .Where(u => departmentList.Contains(u.Department))
                    .Select(u => u.UserId)
                    .ToListAsync();

                // Get ExtraWork for those users
                var extraWorks = await _context.ExtraWork
                    .Where(e => staffIds.Contains(e.StaffId))
                    .OrderByDescending(e => e.WorkDate)
                    .ThenByDescending(e => e.Id)
                    .Select(e => new
                    {
                        e.Id,
                        e.ManagerId,
                        e.StaffId,

                        e.TaskId,

                        TaskName = _context.Tasks
                            .Where(t => t.TaskCode == e.TaskId)
                            .Select(t => t.Task)
                            .FirstOrDefault(),

                        e.WorkType,
                        e.WorkDate,
                        e.ExpectedHours,
                        e.StartTime,
                        e.EndTime,
                        e.Reason,
                        e.Status,
                        e.StaffRemarks,
                        e.ManagerRemarks,
                        e.VerifiedBy,
                        e.IsCompensationUsed,

                        StaffName = _context.Users
                            .Where(u => u.UserId == e.StaffId)
                            .Select(u => u.Name)
                            .FirstOrDefault(),

                        ManagerName = _context.Users
                            .Where(u => u.UserId == e.ManagerId)
                            .Select(u => u.Name)
                            .FirstOrDefault(),

                        StaffDepartment = _context.Users
                            .Where(u => u.UserId == e.StaffId)
                            .Select(u => u.Department)
                            .FirstOrDefault()
                    })
                    .ToListAsync();

                return Ok(new
                {
                    departments = departmentList,
                    departmentCount = departmentList.Count,
                    count = extraWorks.Count,
                    extraWorks
                });
            }
            catch (Exception ex)
            {
                return StatusCode(500, new
                {
                    message = "Failed to get extra work for departments.",
                    error = ex.Message
                });
            }
        }

        [Authorize]
        [HttpPut("staff-response/{id}")]
        public async Task<IActionResult> StaffResponse(int id,[FromBody] StaffExtraWorkResponseDto request)
        {
            try
            {
                // Get logged-in user's ID from JWT
                var userIdClaim = User.FindFirst("UserId");

                if (userIdClaim == null)
                    return Unauthorized("User ID not found in token.");

                if (!int.TryParse(userIdClaim.Value, out int userId))
                    return Unauthorized("Invalid User ID.");

                // Validate status
                if (string.IsNullOrWhiteSpace(request.Status))
                {
                    return BadRequest("Status is required.");
                }

                var status = request.Status.Trim();


                // If rejected, reason is required
                if (status == "StaffRejected" &&
                    string.IsNullOrWhiteSpace(request.StaffRemarks))
                {
                    return BadRequest(
                        "Please provide a reason for rejecting the extra work.");
                }

                // Find extra work belonging to this logged-in staff
                var extraWork = await _context.ExtraWork
                    .FirstOrDefaultAsync(e =>
                        e.Id == id &&
                        e.StaffId == userId);


                // Update
                extraWork.Status = status;
                extraWork.StaffRemarks = string.IsNullOrWhiteSpace(request.StaffRemarks)
                    ? null
                    : request.StaffRemarks.Trim();

                await _context.SaveChangesAsync();

                return Ok(new
                {
                    message = $"Extra work request {status.ToLower()} successfully.",
                    extraWork = new
                    {
                        extraWork.Id,
                        extraWork.Status,
        
                    }
                });
            }
            catch (Exception ex)
            {
                return StatusCode(500, new
                {
                    message = "Failed to update extra work status.",
                    error = ex.Message
                });
            }
        }

        [Authorize]
        [HttpPut("manager-response/{id}")]
        public async Task<IActionResult> ManagerResponse(int id,[FromBody] ManagerExtraWorkResponseRequest request)
        {
            try
            {
                // Get manager ID from JWT
                var userIdClaim = User.FindFirst("UserId");

                if (userIdClaim == null)
                    return Unauthorized("User ID not found in token.");

                if (!int.TryParse(userIdClaim.Value, out int managerId))
                    return Unauthorized("Invalid User ID.");

                // Validate status
                if (request.Status != "Approved" &&
                    request.Status != "ManagerRejected")
                {
                    return BadRequest(
                        "Status must be Approved or ManagerRejected.");
                }

                // If rejecting, reason is mandatory
                if (request.Status == "ManagerRejected" &&
                    string.IsNullOrWhiteSpace(request.ManagerRemarks))
                {
                    return BadRequest(
                        "Manager rejection reason is required.");
                }

                // Find the extra work belonging to this manager
                var extraWork = await _context.ExtraWork
                    .FirstOrDefaultAsync(e =>
                        e.Id == id &&
                        e.ManagerId == managerId);

                if (extraWork == null)
                {
                    return NotFound(
                        "Extra work request not found.");
                }

                // Manager can respond only after staff accepted
                if (extraWork.Status != "Accepted")
                {
                    return BadRequest(
                        $"Cannot process this request because its current status is '{extraWork.Status}'.");
                }

                // Update status
                extraWork.Status = request.Status;

                if (request.Status == "Approved")
                {
                    extraWork.ManagerRemarks = null;
                }
                else
                {
                    extraWork.ManagerRemarks =
                        request.ManagerRemarks?.Trim();
                }

                // Manager who verified/processed the request
                extraWork.VerifiedBy = managerId;

                await _context.SaveChangesAsync();

                return Ok(new
                {
                    message = request.Status == "Approved"
                        ? "Extra work approved successfully."
                        : "Extra work rejected successfully.",

                    id = extraWork.Id,
                    status = extraWork.Status,
                    managerRemarks = extraWork.ManagerRemarks,
                    verifiedBy = extraWork.VerifiedBy
                });
            }
            catch (Exception ex)
            {
                return StatusCode(500, new
                {
                    message = "Failed to process extra work request.",
                    error = ex.Message
                });
            }
        }


        [HttpGet("departments_overtime")]
        public async Task<IActionResult> GetOvertimeByDepartments(
    [FromQuery] string departments)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(departments))
                {
                    return BadRequest(new
                    {
                        message = "At least one department is required."
                    });
                }

                // Convert comma-separated departments into a list
                var departmentList = departments
                    .Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Select(d => d.Trim())
                    .Where(d => !string.IsNullOrWhiteSpace(d))
                    .Distinct()
                    .ToList();

                if (departmentList.Count == 0)
                {
                    return BadRequest(new
                    {
                        message = "At least one valid department is required."
                    });
                }

                // Get overtime for the selected departments
                var overtime = await (
                    from ot in _context.OverTime
                    join staff in _context.Users
                        on ot.Uid equals staff.UserId

                    where departmentList.Contains(ot.Dept)

                    orderby ot.Date descending

                    select new
                    {
                        ot.Id,
                        ot.Uid,

                        // Staff details
                        StaffName = staff.Name,

                        ot.Dept,
                        ot.Date,
                        ot.FromTime,
                        ot.ToTime,
                        ot.TotalHours,
                        ot.Reason,

                        ot.StaffStatus,
                        ot.StaffResponseReason,

                        ot.ManagerStatus,
                        ot.ManagerResponseReason,

                        ot.RequestedBy,
                        ot.Approved_by
                    }
                ).ToListAsync();

                return Ok(new
                {
                    departments = departmentList,
                    departmentCount = departmentList.Count,
                    count = overtime.Count,
                    overtime
                });
            }
            catch (Exception ex)
            {
                return StatusCode(500, new
                {
                    message = "Failed to get overtime details.",
                    error = ex.Message
                });
            }
        }


        [HttpGet("hr-pending-expired-leaves")]
        public async Task<IActionResult> GetHrPendingExpiredLeaves()
        {
            try
            {
                var today = DateTime.Today;

                var leaves = await _context.LeaveForm
                    .Where(x =>
                        x.Status == "Pending" &&
                        x.ToDate < today)
                    .OrderBy(x => x.ToDate)
                    .ToListAsync();

                var senderIds = leaves
                    .Select(x => x.SenderId)
                    .Distinct()
                    .ToList();

                var users = await _context.Users
                    .Where(u => senderIds.Contains(u.UserId))
                    .ToDictionaryAsync(u => u.UserId);

                var result = leaves.Select(leave =>
                {
                    users.TryGetValue(leave.SenderId, out var sender);

                    return new
                    {
                        leave.Id,
                        leave.SenderId,
                        SenderName = sender?.Name ?? leave.Name,
                        SenderDepartment = sender?.Department,
                        leave.ReceiverId,
                        leave.Designation,
                        leave.Reason,
                        leave.FromDate,
                        leave.ToDate,
                        leave.LeaveTyp,
                        leave.LeaveType,
                        leave.TotalDays,
                        leave.ContactNumber,
                        leave.Status,
                        leave.SubmittedDate,
                        leave.ApprovedDate,
                        leave.RejectionReason,
                        leave.CompensationExtraWorkId
                    };
                }).ToList();

                return Ok(new
                {
                    message = "Pending expired leaves retrieved successfully.",
                    count = result.Count,
                    data = result
                });
            }
            catch (Exception ex)
            {
                return StatusCode(500, new
                {
                    message = "Error retrieving pending expired leaves.",
                    error = ex.Message
                });
            }
        }




        //..............................................................................................


        private int CalculateTaskScore(
    DateTime dueDate,
    DateTime? completedDate,
    string priority,
    TimeSpan? endTime,
    DateTime startDate,
    int? targetQuantity = null,
    int? completedQuantity = null,
    decimal? targetPercent = null,
    string? percentDirection = null,
    decimal? achievedPercent = null)
        {
            if (completedDate == null)
                return 0;

            int timeScore;

            // 1. TIME SCORE
            if (endTime.HasValue)
            {
                DateTime dueDateTime = dueDate.Date.Add(endTime.Value);
                TimeSpan difference = completedDate.Value - dueDateTime;

                if (difference < TimeSpan.Zero)
                {
                    timeScore = 100; // Completed before EndTime
                }
                else if (difference == TimeSpan.Zero)
                {
                    timeScore = 95; // Completed exactly at EndTime
                }
                else
                {
                    int lateHours = (int)Math.Ceiling(difference.TotalHours);

                    timeScore = 95 - (lateHours * 5);
                    timeScore = Math.Max(timeScore, 50);
                }
            }
            else
            {
                int lateDays =
                    (completedDate.Value.Date - dueDate.Date).Days;

                if (lateDays < 0)
                    timeScore = 100;
                else if (lateDays == 0)
                    timeScore = 95;
                else if (lateDays == 1)
                    timeScore = 90;
                else if (lateDays == 2)
                    timeScore = 85;
                else if (lateDays == 3)
                    timeScore = 80;
                else if (lateDays == 4)
                    timeScore = 75;
                else if (lateDays == 5)
                    timeScore = 70;
                else if (lateDays == 6)
                    timeScore = 65;
                else
                    timeScore = 50;
            }

            // 2. PRIORITY BONUS
            int priorityBonus = 0;

            switch (priority?.ToLower())
            {
                case "high":
                    priorityBonus = 5;
                    break;

                case "medium":
                    priorityBonus = 3;
                    break;
            }

            // 3. NORMAL TASK SCORE (MAXIMUM 100)
            int normalScore = timeScore + priorityBonus;
            normalScore = Math.Clamp(normalScore, 50, 100);

            // 3b. PERCENT TASK
            // Incline: normalScore * achieved / target
            // Decline: normalScore * target / achieved
            if (targetPercent.HasValue)
            {
                return StaffWork_Track.Services.PercentPerformance.ApplyScore(
                    normalScore,
                    percentDirection,
                    targetPercent,
                    achievedPercent);
            }

            // 4. NO QUANTITY TASK
            if (!targetQuantity.HasValue)
                return normalScore;

            // 5. QUANTITY TASK WITHOUT COMPLETED QUANTITY
            if (!completedQuantity.HasValue)
                return 0;

            int target = targetQuantity.Value;
            int completed = Math.Max(completedQuantity.Value, 0);

            if (target <= 0)
                return normalScore;

            // 6. TARGET ACHIEVED
            if (completed >= target)
                return normalScore;

            // 7. PARTIAL QUANTITY SCORE
            double quantityPercentage = (double)completed / target;

            int quantityScore = (int)Math.Round(
                normalScore * quantityPercentage,
                MidpointRounding.AwayFromZero);

            return Math.Clamp(quantityScore, 0, 100);
        }
        private int CalculateGoalPoints( List<int> taskAveragePoints,string goalPriority,DateTime? dueDate)
        {
            if (taskAveragePoints == null ||
                taskAveragePoints.Count == 0)
                return 0;

            // Average of TASK scores
            double goalPoints = taskAveragePoints.Average();

            // Priority bonus
            switch (goalPriority?.Trim().ToLower())
            {
                case "high":
                    goalPoints += 5;
                    break;

                case "medium":
                    goalPoints += 3;
                    break;
            }

            // Due date bonus
            if (dueDate.HasValue)
            {
                if (DateTime.Now.Date <= dueDate.Value.Date)
                    goalPoints += 5;
                else
                    goalPoints -= 5;
            }

            return (int)Math.Clamp(
                Math.Round(goalPoints),
                0,
                100
            );
        }

        [Authorize]
        [HttpGet("service-items")]
        public async Task<IActionResult> GetServiceItems()
        {
            var denied = await DenyServiceAccess(write: false);
            if (denied != null) return denied;

            var savedItems = await _context.ServiceItems
                .AsNoTracking()
                .Select(row => row.ItemName)
                .ToListAsync();
            var complaintItems = await _context.ServiceComplaints
                .AsNoTracking()
                .Select(row => row.ItemName)
                .ToListAsync();
            var items = savedItems
                .Concat(complaintItems)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .GroupBy(name => name.Trim(), StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First().Trim())
                .OrderBy(name => name)
                .ToList();
            return Ok(items);
        }

        [Authorize]
        [HttpPost("service-items")]
        public async Task<IActionResult> AddServiceItem([FromBody] ServiceItemRequest dto)
        {
            var denied = await DenyServiceAccess(write: true);
            if (denied != null) return denied;

            var itemName = (dto.ItemName ?? "").Trim();
            if (itemName.Length == 0)
                return BadRequest("Item name is required.");

            var userIdClaim = User.FindFirst("UserId")?.Value;
            if (!int.TryParse(userIdClaim, out var userId))
                return Unauthorized("Invalid token");

            var existing = await FindServiceItemName(itemName);
            if (!string.IsNullOrWhiteSpace(existing))
                return Ok(new { itemName = existing });

            _context.ServiceItems.Add(new ServiceItem
            {
                ItemName = itemName,
                CreatedByUserId = userId,
                CreatedAt = DateTime.Now
            });
            await _context.SaveChangesAsync();
            return Ok(new { itemName });
        }

        [Authorize]
        [HttpPost("service-complaints")]
        public async Task<IActionResult> SaveServiceComplaint([FromBody] ServiceComplaintRequest dto)
        {
            var denied = await DenyServiceAccess(write: true);
            if (denied != null) return denied;

            var itemName = (dto.ItemName ?? "").Trim();
            if (itemName.Length == 0)
                return BadRequest("Item name is required.");
            if (dto.Year < 2020 || dto.Year > 2100)
                return BadRequest("Year is required.");
            if (dto.Month < 1 || dto.Month > 12)
                return BadRequest("Month is required.");
            if (dto.ComplaintCount < 0 || dto.SalesCount < 0)
                return BadRequest("Complaint count and sales count cannot be negative.");

            var userIdClaim = User.FindFirst("UserId")?.Value;
            if (!int.TryParse(userIdClaim, out var userId))
                return Unauthorized("Invalid token");

            var existingName = await FindServiceItemName(itemName);
            if (!string.IsNullOrWhiteSpace(existingName))
                itemName = existingName;
            else
            {
                _context.ServiceItems.Add(new ServiceItem
                {
                    ItemName = itemName,
                    CreatedByUserId = userId,
                    CreatedAt = DateTime.Now
                });
            }

            var row = await _context.ServiceComplaints.FirstOrDefaultAsync(item =>
                item.ItemName == itemName &&
                item.Year == dto.Year &&
                item.Month == dto.Month);

            if (row == null)
            {
                row = new ServiceComplaint
                {
                    ItemName = itemName,
                    Year = dto.Year,
                    Month = dto.Month,
                    CreatedByUserId = userId
                };
                _context.ServiceComplaints.Add(row);
            }

            row.ComplaintCount = dto.ComplaintCount;
            row.SalesCount = dto.SalesCount;
            row.UpdatedAt = DateTime.Now;
            await _context.SaveChangesAsync();

            try
            {
                await DepartmentTeamGoalService.SyncWarrantyGoals(_context);
            }
            catch (Exception syncError)
            {
                Console.WriteLine(
                    $"Warranty complaint goals were not refreshed: {syncError.Message}");
            }

            return Ok(row);
        }

        [Authorize]
        [HttpGet("service-report")]
        public async Task<IActionResult> GetServiceReport([FromQuery] int year)
        {
            var denied = await DenyServiceAccess(write: false);
            if (denied != null) return denied;

            if (year < 2020 || year > 2100)
                year = DateTime.Now.Year;

            var allRows = await _context.ServiceComplaints
                .AsNoTracking()
                .ToListAsync();

            (int Year, int Month)? WarrantyStart(int startYear)
            {
                var minMonth = 1;
                if (startYear > 2020)
                {
                    var previous = WarrantyStart(startYear - 1);
                    if (previous != null && previous.Value.Month > 1)
                        minMonth = previous.Value.Month;
                }

                var months = allRows
                    .Where(row => row.Year == startYear && row.Month >= minMonth && row.Month <= 12)
                    .Select(row => row.Month)
                    .ToList();
                if (months.Count == 0) return null;
                return (startYear, months.Min());
            }

            var start = WarrantyStart(year);
            if (start == null)
            {
                foreach (var candidate in new[] { year - 1, year + 1 })
                {
                    start = WarrantyStart(candidate);
                    if (start != null)
                    {
                        year = candidate;
                        break;
                    }
                }
            }
            if (start == null && allRows.Count > 0)
            {
                var latestYear = allRows.Max(row => row.Year);
                start = WarrantyStart(latestYear);
                if (start != null) year = latestYear;
            }

            var period = start == null
                ? new List<(int Year, int Month, string Label)>()
                : WarrantyReportPeriod(start.Value.Year, start.Value.Month);
            var monthNames = new[] { "", "January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December" };
            var periodText = period.Count == 0
                ? ""
                : monthNames[period[0].Month] + " " + period[0].Year + " to " + monthNames[period[period.Count - 1].Month] + " " + period[period.Count - 1].Year;
            var rows = period.Count == 0
                ? new List<ServiceComplaint>()
                : allRows
                    .Where(row => period.Any(slot => slot.Year == row.Year && slot.Month == row.Month))
                    .ToList();

            var names = rows
                .Select(row => row.ItemName)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .GroupBy(name => name.Trim(), StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First().Trim())
                .OrderBy(name => name)
                .ToList();

            var items = names
                .Select(name => BuildServiceItemReport(
                    name,
                    rows.Where(row => row.ItemName.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList(),
                    period))
                .ToList();

            var totalMonths = period
                .Select(slot =>
                {
                    var complaints = rows
                        .Where(row => row.Year == slot.Year && row.Month == slot.Month)
                        .Sum(row => row.ComplaintCount);
                    var sales = rows
                        .Where(row => row.Year == slot.Year && row.Month == slot.Month)
                        .Sum(row => row.SalesCount);
                    return new
                    {
                        year = slot.Year,
                        month = slot.Month,
                        label = slot.Label,
                        complaints,
                        sales
                    };
                })
                .ToList();

            var totalComplaints = rows.Sum(row => row.ComplaintCount);
            var totalSales = rows.Sum(row => row.SalesCount);

            return Ok(new
            {
                year,
                startYear = start?.Year ?? year,
                startMonth = start?.Month ?? 0,
                period = periodText,
                items,
                totals = new
                {
                    months = totalMonths,
                    totalComplaints,
                    complaintsPerMonth = ServiceAverage(totalComplaints),
                    totalSales,
                    salesPerMonth = ServiceAverage(totalSales),
                    totalPercent = ServicePercent(totalComplaints, totalSales)
                }
            });
        }

        private async Task<IActionResult?> DenyServiceAccess(bool write)
        {
            var userIdClaim = User.FindFirst("UserId")?.Value;
            if (!int.TryParse(userIdClaim, out var userId))
                return Unauthorized("Invalid token");

            if (await ConsultantAccess.IsDirector(User, _context))
                return write
                    ? StatusCode(403, new { message = "Directors can view the warranty report." })
                    : null;

            var department = await _context.Users
                .Where(user => user.UserId == userId)
                .Select(user => user.Department)
                .FirstOrDefaultAsync();
            if (string.IsNullOrWhiteSpace(department))
                department = User.FindFirst("Department")?.Value;

            if (ServiceComplaintStore.IsServiceDepartment(department))
                return null;

            if (!write && DepartmentTeamGoalService.IsResearchDepartment(department))
                return null;

            var tokenDepartment = User.FindFirst("Department")?.Value;
            if (!write && DepartmentTeamGoalService.IsResearchDepartment(tokenDepartment))
                return null;

            var assigned = await ConsultantAccess.AssignedIfConsultant(User, _context);
            if (!write && assigned != null && assigned.Any(ServiceComplaintStore.IsServiceDepartment))
                return null;

            return StatusCode(403, new { message = "This module is for the Service department warranty records." });
        }

        private async Task<string?> FindServiceItemName(string itemName)
        {
            var saved = await _context.ServiceItems
                .Where(row => row.ItemName.ToLower() == itemName.ToLower())
                .Select(row => row.ItemName)
                .FirstOrDefaultAsync();
            if (!string.IsNullOrWhiteSpace(saved))
                return saved;

            return await _context.ServiceComplaints
                .Where(row => row.ItemName.ToLower() == itemName.ToLower())
                .Select(row => row.ItemName)
                .FirstOrDefaultAsync();
        }

        private static List<(int Year, int Month, string Label)> WarrantyReportPeriod(int startYear, int startMonth)
        {
            var months = new[] { "", "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" };
            var period = new List<(int Year, int Month, string Label)>();
            var year = startYear;
            var month = startMonth;
            for (var index = 0; index < 12; index++)
            {
                period.Add((year, month, months[month] + "-" + (year % 100).ToString("00")));
                month++;
                if (month > 12)
                {
                    month = 1;
                    year++;
                }
            }
            return period;
        }

        private static object BuildServiceItemReport(
            string itemName,
            List<ServiceComplaint> rows,
            List<(int Year, int Month, string Label)> period)
        {
            var months = period
                .Select(slot =>
                {
                    var match = rows.FirstOrDefault(row => row.Year == slot.Year && row.Month == slot.Month);
                    return new
                    {
                        year = slot.Year,
                        month = slot.Month,
                        label = slot.Label,
                        complaints = match?.ComplaintCount ?? 0,
                        sales = match?.SalesCount ?? 0
                    };
                })
                .ToList();

            var totalComplaints = rows.Sum(row => row.ComplaintCount);
            var totalSales = rows.Sum(row => row.SalesCount);
            return new
            {
                itemName,
                months,
                totalComplaints,
                complaintsPerMonth = ServiceAverage(totalComplaints),
                totalSales,
                salesPerMonth = ServiceAverage(totalSales),
                totalPercent = ServicePercent(totalComplaints, totalSales)
            };
        }

        private static double ServiceAverage(int total)
        {
            return Math.Round(total / 12.0, 2);
        }

        private static double ServicePercent(int complaints, int sales)
        {
            if (sales <= 0) return 0;
            return Math.Round(complaints * 100.0 / sales, 2);
        }
    }
}
