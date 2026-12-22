using Microsoft.EntityFrameworkCore;
using staff;
using staff_work_tracking.Data;

namespace StaffWork_Track.Services
{
    /// <summary>
    /// R&amp;D managers get yearly goals. Each finished month copies that
    /// month's department score into the month goal: 87% becomes 87 points.
    /// Warranty Complaints is a yearly goal with monthly complaint counts and
    /// does not change points.
    /// </summary>
    public static class DepartmentTeamGoalService
    {
        public const string ProductivityTitle = "NPD Project Milestones";
        public const string PerformanceTitle = "Team Performance";
        public const string FiveSTitle = "5S Team Score";
        public const string WarrantyTitle = "Warranty Complaints";

        static readonly Dictionary<string, string[]> EarlierTitles = new()
        {
            [ProductivityTitle] = new[] { "Team productivity" },
            [PerformanceTitle] = new[] { "Team performance" },
            [FiveSTitle] = new[] { "Team 5S" }
        };

        static readonly SemaphoreSlim WarrantySync = new(1, 1);

        static readonly string[] MonthNames =
        {
            "Jan", "Feb", "Mar", "Apr", "May", "Jun",
            "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"
        };

        /// <summary>
        /// Creates this year's goals for every R&amp;D manager, and writes
        /// each finished month's score onto that month.
        /// </summary>
        public static async Task SyncAll(AppDbContext context)
        {
            var managerKeys = await ManagerRoleKeys(context);
            var users = await context.Users
                .Where(u => u.Department != null)
                .ToListAsync();

            var departments = users
                .Select(u => u.Department.Trim())
                .Where(IsResearchDepartment)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var today = DateTime.Today;
            foreach (var department in departments)
            {
                var managerIds = users
                    .Where(u =>
                        string.Equals(
                            u.Department?.Trim(),
                            department,
                            StringComparison.OrdinalIgnoreCase) &&
                        IsManager(u, managerKeys))
                    .Select(u => u.UserId)
                    .Distinct()
                    .ToList();

                if (managerIds.Count == 0)
                    continue;

                await SyncYear(context, department, managerIds, today.Year, today);
                if (today.Month == 1)
                {
                    await SyncYear(
                        context,
                        department,
                        managerIds,
                        today.Year - 1,
                        today);
                }
            }

            await SyncWarrantyGoals(context);
        }

        public static async Task SyncForUser(AppDbContext context, User user)
        {
            if (user == null || !IsResearchDepartment(user.Department))
                return;

            var managerKeys = await ManagerRoleKeys(context);
            if (!IsManager(user, managerKeys))
                return;

            var department = user.Department.Trim();
            var managers = await context.Users
                .Where(u => u.Department != null)
                .ToListAsync();

            var managerIds = managers
                .Where(u =>
                    string.Equals(
                        u.Department?.Trim(),
                        department,
                        StringComparison.OrdinalIgnoreCase) &&
                    IsManager(u, managerKeys))
                .Select(u => u.UserId)
                .Distinct()
                .ToList();

            if (!managerIds.Contains(user.UserId))
                managerIds.Add(user.UserId);

            var today = DateTime.Today;
            await SyncYear(context, department, managerIds, today.Year, today);
            if (today.Month == 1)
            {
                await SyncYear(
                    context,
                    department,
                    managerIds,
                    today.Year - 1,
                    today);
            }

            await SyncWarrantyGoals(context);
        }

        static async Task SyncYear(
            AppDbContext context,
            string department,
            List<int> managerIds,
            int year,
            DateTime today)
        {
            var scores = await MonthScores(context, department, year, today);

            await SyncKind(
                context,
                managerIds,
                year,
                ProductivityTitle,
                scores.ToDictionary(x => x.Month, x => x.ProductivityPercent));

            await SyncKind(
                context,
                managerIds,
                year,
                PerformanceTitle,
                scores.ToDictionary(x => x.Month, x => x.Performance));

            await SyncKind(
                context,
                managerIds,
                year,
                FiveSTitle,
                scores.ToDictionary(x => x.Month, x => x.FiveS));
        }

        static async Task SyncWarrantyYear(
            AppDbContext context,
            List<int> managerIds,
            int year)
        {
            var yearlyTitle = WarrantyYearTitle(year);
            var yearly = await FindSingleWarrantyYear(context, year, managerIds);
            if (yearly == null)
                yearly = await CreateYear(context, yearlyTitle, year, managerIds);
            else
                await EnsureAssignments(context, yearly.Id, managerIds);

            var monthRows = await context.ServiceComplaints
                .AsNoTracking()
                .Where(row => row.Year == year)
                .ToListAsync();

            var months = await context.Goal
                .Where(g => g.ParentGoalId == yearly.Id)
                .OrderBy(g => g.StartDate)
                .ToListAsync();

            var totalComplaints = 0;
            foreach (var month in months)
            {
                await EnsureAssignments(context, month.Id, managerIds);

                var monthNumber = month.StartDate.Month;
                if (monthNumber < 1 || monthNumber > 12)
                    continue;

                var complaints = monthRows
                    .Where(row => row.Month == monthNumber)
                    .Sum(row => row.ComplaintCount);
                totalComplaints += complaints;
                ApplyWarrantyProgress(month, MonthNames[monthNumber - 1], complaints);
            }

            ApplyWarrantyProgress(yearly, yearlyTitle, totalComplaints);
            await context.SaveChangesAsync();
        }

        static string WarrantyYearTitle(int year) => $"{WarrantyTitle} {year}";

        static bool IsWarrantyYearly(Goal goal) =>
            goal.GoalType == "Yearly" &&
            goal.CreatedBy == 0 &&
            (goal.PerformanceType == "Warranty" ||
             (goal.Title != null &&
              (goal.Title == WarrantyTitle ||
               goal.Title.StartsWith(WarrantyTitle + " "))));

        static void ApplyWarrantyProgress(Goal goal, string title, int complaints)
        {
            var count = complaints < 0 ? 0 : complaints;
            goal.Title = title;
            goal.PerformanceType = "Warranty";
            goal.PercentDirection = "Decline";
            goal.TargetPercent = 0;
            goal.AchievedPercent = count;
            goal.Goalpoints = 0;
            goal.Progress = count > 100 ? 100 : count;
            goal.TargetQuantity = null;
            goal.CompletedQuantity = null;
            goal.Status = count > 0 ? "Negative" : "Not Started";
            goal.Completed_Date = null;
        }

        static async Task<Goal?> FindSingleWarrantyYear(
            AppDbContext context,
            int year,
            List<int> managerIds)
        {
            var yearlyTitle = WarrantyYearTitle(year);
            var matches = await context.Goal
                .Where(g =>
                    g.GoalType == "Yearly" &&
                    g.CreatedBy == 0 &&
                    g.StartDate.Year == year &&
                    (g.PerformanceType == "Warranty" ||
                     g.Title == WarrantyTitle ||
                     g.Title == yearlyTitle))
                .OrderBy(g => g.Id)
                .ToListAsync();

            if (matches.Count == 0)
                return null;

            var keep = matches[0];
            foreach (var extra in matches.Skip(1))
                await DeleteGoalTree(context, extra);

            await EnsureAssignments(context, keep.Id, managerIds);
            return keep;
        }

        static async Task DeleteGoalTree(AppDbContext context, Goal yearly)
        {
            var months = await context.Goal
                .Where(g => g.ParentGoalId == yearly.Id)
                .ToListAsync();
            var ids = months.Select(g => g.Id).Append(yearly.Id).ToList();
            var assignments = await context.GoalAssignment
                .Where(a => ids.Contains(a.GoalId))
                .ToListAsync();
            context.GoalAssignment.RemoveRange(assignments);
            context.Goal.RemoveRange(months);
            context.Goal.Remove(yearly);
            await context.SaveChangesAsync();
        }

        public static async Task SyncWarrantyGoals(AppDbContext context)
        {
            await WarrantySync.WaitAsync();
            try
            {
                await SyncWarrantyGoalsCore(context);
            }
            finally
            {
                WarrantySync.Release();
            }
        }

        static async Task SyncWarrantyGoalsCore(AppDbContext context)
        {
            var managerKeys = await ManagerRoleKeys(context);
            var users = await context.Users
                .Where(u => u.Department != null)
                .ToListAsync();

            var departments = users
                .Select(u => u.Department.Trim())
                .Where(IsResearchDepartment)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var years = await context.ServiceComplaints
                .Select(row => row.Year)
                .Distinct()
                .ToListAsync();
            years = years.Where(y => y >= 2020 && y <= 2100).Distinct().ToList();

            foreach (var department in departments)
            {
                var managerIds = users
                    .Where(u =>
                        string.Equals(
                            u.Department?.Trim(),
                            department,
                            StringComparison.OrdinalIgnoreCase) &&
                        IsManager(u, managerKeys))
                    .Select(u => u.UserId)
                    .Distinct()
                    .ToList();

                if (managerIds.Count == 0)
                    continue;

                foreach (var year in years)
                    await SyncWarrantyYear(context, managerIds, year);
            }

            await RemoveWarrantyYearsWithoutComplaints(context, years);
        }

        static async Task RemoveWarrantyYearsWithoutComplaints(
            AppDbContext context,
            List<int> yearsWithComplaints)
        {
            var yearlyGoals = await context.Goal
                .Where(g => g.GoalType == "Yearly" && g.CreatedBy == 0)
                .ToListAsync();

            foreach (var yearly in yearlyGoals.Where(IsWarrantyYearly))
            {
                if (yearsWithComplaints.Contains(yearly.StartDate.Year))
                    continue;
                await DeleteGoalTree(context, yearly);
            }
        }

        static async Task SyncKind(
            AppDbContext context,
            List<int> managerIds,
            int year,
            string title,
            Dictionary<int, int?> monthPoints)
        {
            var yearly = await FindYearly(context, title, year, managerIds);
            if (yearly == null)
            {
                yearly = await CreateYear(context, title, year, managerIds);
            }
            else
            {
                await EnsureAssignments(context, yearly.Id, managerIds);
            }

            var months = await context.Goal
                .Where(g => g.ParentGoalId == yearly.Id)
                .ToListAsync();

            var scored = new List<int>();
            var scoredMonths = new List<int>();

            foreach (var month in months)
            {
                await EnsureAssignments(context, month.Id, managerIds);

                if (!monthPoints.TryGetValue(month.StartDate.Month, out var points) ||
                    !points.HasValue)
                {
                    continue;
                }

                var value = points.Value;
                var end = new DateTime(
                    year,
                    month.StartDate.Month,
                    DateTime.DaysInMonth(year, month.StartDate.Month));

                month.PerformanceType = "Percent";
                month.TargetPercent = 100;
                month.PercentDirection = "Incline";
                month.AchievedPercent = value;
                month.Goalpoints = value;
                month.Progress = value;
                month.Status = "Completed";
                month.Completed_Date = end;
                scored.Add(value);
                scoredMonths.Add(month.StartDate.Month);
            }

            if (scored.Count == 0)
            {
                yearly.PerformanceType = "Percent";
                yearly.TargetPercent = 100;
                yearly.PercentDirection = "Incline";
                yearly.AchievedPercent = null;
                yearly.Goalpoints = 0;
                yearly.Progress = 0;
                yearly.Status = "Not Started";
                yearly.Completed_Date = null;
            }
            else
            {
                var average = (int)Math.Round(
                    scored.Average(),
                    MidpointRounding.AwayFromZero);

                yearly.PerformanceType = "Percent";
                yearly.TargetPercent = 100;
                yearly.PercentDirection = "Incline";
                yearly.AchievedPercent = average;
                yearly.Goalpoints = average;
                yearly.Progress = average;
                yearly.Status = scored.Count == 12 ? "Completed" : "In Progress";
                yearly.Completed_Date = scored.Count == 12
                    ? new DateTime(year, 12, 31)
                    : null;
            }

            await context.SaveChangesAsync();

            if (scoredMonths.Count == 0)
                return;

            var productivity = new ProductivityService(context);
            foreach (var managerId in managerIds.Distinct())
            {
                foreach (var monthNumber in scoredMonths.Distinct())
                {
                    await productivity.CalculateMonthly(
                        managerId,
                        monthNumber,
                        year);
                }
            }
        }

        static async Task<Goal?> FindYearly(
            AppDbContext context,
            string title,
            int year,
            List<int> managerIds)
        {
            var names = new List<string> { title };
            if (EarlierTitles.TryGetValue(title, out var earlier))
                names.AddRange(earlier);

            var candidates = await context.Goal
                .Where(g =>
                    g.GoalType == "Yearly" &&
                    g.CreatedBy == 0 &&
                    g.Title != null &&
                    names.Contains(g.Title) &&
                    g.StartDate.Year == year)
                .ToListAsync();

            if (candidates.Count == 0)
                return null;

            var ids = candidates.Select(g => g.Id).ToList();
            var assigned = await context.GoalAssignment
                .Where(a => ids.Contains(a.GoalId) && managerIds.Contains(a.UserId))
                .Select(a => a.GoalId)
                .ToListAsync();

            var found = candidates.FirstOrDefault(g => assigned.Contains(g.Id))
                ?? candidates.FirstOrDefault();

            if (found != null && found.Title != title)
                found.Title = title;

            return found;
        }

        static async Task<Goal> CreateYear(
            AppDbContext context,
            string title,
            int year,
            List<int> managerIds)
        {
            var yearlyNumber = await NextCode(context, "Yearly", "YG");
            var monthlyNumber = await NextCode(context, "Monthly", "MG");

            var yearly = new Goal
            {
                GoalCode = $"YG{yearlyNumber:D3}",
                GoalType = "Yearly",
                Title = title,
                Priority = "Normal",
                StartDate = new DateTime(year, 1, 1),
                DueDate = new DateTime(year, 12, 31),
                Status = "Not Started",
                Progress = 0,
                Goalpoints = 0,
                PerformanceType = "Percent",
                TargetPercent = 100,
                PercentDirection = "Incline",
                CreatedBy = 0
            };

            context.Goal.Add(yearly);
            await context.SaveChangesAsync();
            await EnsureAssignments(context, yearly.Id, managerIds);

            for (var month = 1; month <= 12; month++)
            {
                var monthly = new Goal
                {
                    GoalCode = $"MG{monthlyNumber:D3}",
                    GoalType = "Monthly",
                    ParentGoalId = yearly.Id,
                    Title = MonthNames[month - 1],
                    Priority = "Normal",
                    StartDate = new DateTime(year, month, 1),
                    DueDate = new DateTime(
                        year,
                        month,
                        DateTime.DaysInMonth(year, month)),
                    Status = "Not Started",
                    Progress = 0,
                    Goalpoints = 0,
                    PerformanceType = "Default",
                    CreatedBy = 0
                };

                context.Goal.Add(monthly);
                await context.SaveChangesAsync();
                await EnsureAssignments(context, monthly.Id, managerIds);
                monthlyNumber++;
            }

            return yearly;
        }

        static async Task EnsureAssignments(
            AppDbContext context,
            int goalId,
            List<int> managerIds)
        {
            var existing = await context.GoalAssignment
                .Where(a => a.GoalId == goalId)
                .Select(a => a.UserId)
                .ToListAsync();

            foreach (var userId in managerIds.Distinct())
            {
                if (existing.Contains(userId))
                    continue;

                context.GoalAssignment.Add(new GoalAssignment
                {
                    GoalId = goalId,
                    UserId = userId
                });
            }

            await context.SaveChangesAsync();
        }

        static async Task<int> NextCode(
            AppDbContext context,
            string goalType,
            string prefix)
        {
            var codes = await context.Goal
                .Where(g => g.GoalType == goalType && g.GoalCode != null)
                .Select(g => g.GoalCode!)
                .ToListAsync();

            var next = 1;
            foreach (var code in codes)
            {
                if (!code.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (int.TryParse(code.Substring(prefix.Length), out var number))
                    next = Math.Max(next, number + 1);
            }

            return next;
        }

        sealed class MonthScore
        {
            public int Month { get; set; }
            public int? ProductivityPercent { get; set; }
            public int? Performance { get; set; }
            public int? FiveS { get; set; }
        }

        static async Task<List<MonthScore>> MonthScores(
            AppDbContext context,
            string department,
            int year,
            DateTime today)
        {
            var result = new List<MonthScore>();
            if (year > today.Year || year < 2000)
                return result;

            var lastMonth = year == today.Year ? today.Month - 1 : 12;
            if (lastMonth <= 0)
                return result;

            var normalized = department.Trim().ToLower();
            var userIds = await context.Users
                .Where(u =>
                    u.Department != null &&
                    u.Department.Trim().ToLower() == normalized)
                .Select(u => u.UserId)
                .ToListAsync();

            for (var month = 1; month <= lastMonth; month++)
            {
                var staffData = await context.MonthlyProductivity
                    .Where(x =>
                        userIds.Contains(x.StaffId) &&
                        x.Month == month &&
                        x.Year == year)
                    .ToListAsync();

                decimal averageTask = staffData.Count == 0
                    ? 0m
                    : staffData.Average(x => x.TaskPoints);

                decimal taskPoints = Math.Clamp(
                    (averageTask / 45m) * 35m,
                    0m,
                    35m);

                var productivityScores = new ProductivityService(context);
                var goalValues = new List<decimal>();
                foreach (var row in staffData)
                {
                    goalValues.Add(await productivityScores.GoalPointsUsedForDepartment(
                        row.StaffId,
                        month,
                        year,
                        row.GoalPoints));
                }

                decimal averageGoal = goalValues.Count == 0
                    ? 0m
                    : goalValues.Average();

                decimal goalPoints = Math.Clamp(averageGoal, 0m, 40m);
                decimal productivity = Math.Clamp(
                    taskPoints + goalPoints,
                    0m,
                    75m);

                decimal attitude = staffData.Count == 0
                    ? 0m
                    : Math.Clamp(staffData.Average(x => x.AttitudeScore), 0m, 15m);

                var monthRows = await context.FiveSPoints
                    .AsNoTracking()
                    .Where(x =>
                        x.Department != null &&
                        x.Department.Trim().ToLower() == normalized &&
                        x.Year == year &&
                        x.Month == month)
                    .ToListAsync();

                var groupScores = monthRows
                    .GroupBy(x => x.GroupId ?? x.Id)
                    .Select(g => g.Average(x => x.Points))
                    .ToList();

                if (staffData.Count == 0 && groupScores.Count == 0)
                {
                    result.Add(new MonthScore { Month = month });
                    continue;
                }

                decimal fiveSRaw = groupScores.Count == 0
                    ? 0m
                    : groupScores.Average();

                decimal fiveSTen = Math.Clamp(fiveSRaw / 100m * 10m, 0m, 10m);
                decimal performance = Math.Clamp(
                    productivity + attitude + fiveSTen,
                    0m,
                    100m);

                result.Add(new MonthScore
                {
                    Month = month,
                    ProductivityPercent = AsPoints(productivity / 75m * 100m),
                    Performance = AsPoints(performance),
                    FiveS = AsPoints(fiveSRaw)
                });
            }

            return result;
        }

        static int AsPoints(decimal value)
        {
            var clamped = Math.Clamp(value, 0m, 100m);
            return (int)Math.Round(clamped, MidpointRounding.AwayFromZero);
        }

        static async Task<HashSet<string>> ManagerRoleKeys(AppDbContext context)
        {
            var roles = await context.Roles
                .Where(r => r.Position == 3)
                .ToListAsync();

            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "3" };
            foreach (var role in roles)
            {
                keys.Add(role.Id.ToString());
                keys.Add(role.Position.ToString());
                if (!string.IsNullOrWhiteSpace(role.RoleName))
                    keys.Add(role.RoleName.Trim());
            }

            return keys;
        }

        static bool IsManager(User user, HashSet<string> managerKeys)
        {
            var role = user.Role?.Trim() ?? "";
            return role.Length > 0 && managerKeys.Contains(role);
        }

        public static bool IsResearchDepartment(string? department)
        {
            if (string.IsNullOrWhiteSpace(department))
                return false;

            var value = department.Trim().ToLowerInvariant();
            if (value.Contains("r&d") || value.Contains("r & d") || value.Contains("r and d"))
                return true;
            if (value.Contains("research"))
                return true;

            var compact = new string(value.Where(char.IsLetterOrDigit).ToArray());
            return compact is "rd" or "rnd" or "randd" or "rddepartment" or "rnddepartment" or "randddepartment";
        }
    }
}
