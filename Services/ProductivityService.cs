using Microsoft.EntityFrameworkCore;
using staff;
using staff_work_tracking.Data;

namespace StaffWork_Track.Services
{
    public class ProductivityService
    {
        private readonly AppDbContext _context;

        public ProductivityService(AppDbContext context)
        {
            _context = context;
        }
        private static decimal GetWarningPenalty(string? severity)
        {
            return severity?.Trim().ToLowerInvariant() switch
            {
                "low" => 1m,
                "medium" => 2m,
                "high" => 3m,
                "critical" => 5m,
                _ => 0m
            };
        }

        public async Task CalculateMonthly(int staffId, int month, int year)
        {

            // =====================================================
            // TASK SCORE
            // =====================================================

            var taskCodes = await _context.TaskMembers
                .Where(t =>
                    !string.IsNullOrEmpty(t.Assign_To) &&
                    t.Assign_To.StartsWith(staffId + "-"))
                .Select(t => t.TaskCode)
                .Distinct()
                .ToListAsync();

            var taskScores = await _context.TaskReview
    .Where(r =>
        r.StaffId == staffId &&
        r.ReviewedAt.Month == month &&
        r.ReviewedAt.Year == year &&
        taskCodes.Contains(r.TaskCode))
    .Select(r => r.FinalPoints)
    .ToListAsync();

            bool hasTask = taskScores.Any();

            decimal monthlyTaskScore = hasTask
                ? (decimal)taskScores.Average()
                : 0m;


            // =====================================================
            // TASK REMOVAL PENALTY
            // =====================================================

            int taskPenaltyPoints = (int)(
                await _context.TaskMemberRemoval
                    .Where(x =>
                        x.UserId == staffId &&
                        x.IsPenaltyApplied &&
                        x.RemovedDate.Month == month &&
                        x.RemovedDate.Year == year)
                    .SumAsync(x => (decimal?)x.PenaltyPoints) ?? 0m
            );


            // Apply task removal penalty

            monthlyTaskScore = Math.Max(
                monthlyTaskScore - taskPenaltyPoints,
                0m
            );


            // =====================================================
            // GOAL SCORE
            // Only goals assigned to this staff member count.
            // =====================================================

            var goalScores = await (
                from g in _context.Goal
                join a in _context.GoalAssignment on g.Id equals a.GoalId
                where a.UserId == staffId
                      && g.CreatedBy != 0
                      && g.Completed_Date.HasValue
                      && g.Completed_Date.Value.Month == month
                      && g.Completed_Date.Value.Year == year
                      && g.Status != null
                      && g.Status.Trim().ToLower() == "completed"
                select g.Goalpoints
            ).ToListAsync();

            bool hasGoal = goalScores.Any();

            decimal monthlyGoalScore = hasGoal
                ? (decimal)goalScores.Average()
                : 0m;


            // =====================================================
            // TASK / GOAL WEIGHT
            // =====================================================

            decimal taskWeight = 0m;
            decimal goalWeight = 0m;

            if (hasTask && hasGoal)
            {
                // Both exist
                taskWeight = 45m;
                goalWeight = 40m;
            }
            else if (hasTask && !hasGoal)
            {
                // Only Task
                // Task gets complete 85 points
                taskWeight = 85m;
            }
            else if (!hasTask && hasGoal)
            {
                // Only Goal
                // Goal gets complete 85 points
                goalWeight = 85m;
            }


            // =====================================================
            // TASK POINTS
            // =====================================================

            decimal finalTaskPoints = hasTask
                ? (monthlyTaskScore / 100m) * taskWeight
                : 0m;


            // =====================================================
            // GOAL POINTS
            // =====================================================

            decimal finalGoalPoints = hasGoal
                ? (monthlyGoalScore / 100m) * goalWeight
                : 0m;

            // =====================================================
            // ATTITUDE & BEHAVIOUR /15
            // =====================================================

            decimal attitudeScore = await _context.AttitudeBehaviourScore
                .Where(x =>
                    x.StaffId == staffId &&
                    x.Date.Month == month &&
                    x.Date.Year == year)
                .Select(x => (decimal?)x.Total)
                .FirstOrDefaultAsync() ?? 0m;

            attitudeScore = Math.Clamp(
                attitudeScore,
                0m,
                15m
            );
            // =====================================================
            // PRODUCTIVITY /85
            // =====================================================

            decimal productivity =
                finalTaskPoints +
                finalGoalPoints;

            productivity = Math.Clamp(
                productivity,
                0m,
                85m
            );

            // =========================================
            // WARNING PENALTY
            // Only warnings from this month
            // =========================================

            var monthlyWarnings = await _context.Warnings
                .Where(w =>
                    w.ReceiverId == staffId &&
                    w.CreatedDate.Month == month &&
                    w.CreatedDate.Year == year &&
                    w.Status != null &&
                    (
                        w.Status.Trim().ToLower() == "active" ||
                        w.Status.Trim().ToLower() == "activ"
                    ))
                .Select(w => w.Severity)
                .ToListAsync();

            decimal warningPenalty = monthlyWarnings
                .Sum(GetWarningPenalty);

            // =========================================
            // PERFORMANCE /100
            // Warnings affect only this score
            // =========================================

            decimal basePerformance = Math.Clamp(
                productivity + attitudeScore,
                0m,
                100m);

            decimal totalScore = Math.Clamp(
                basePerformance - warningPenalty,
                0m,
                100m);


            // ================= SAVE =================

            var existing = await _context.MonthlyProductivity
                .FirstOrDefaultAsync(x =>
                    x.StaffId == staffId &&
                    x.Month == month &&
                    x.Year == year);

            if (existing != null)
            {
                _context.MonthlyProductivity.Remove(existing);
                await _context.SaveChangesAsync();
            }

            var data = new MonthlyProductivity
            {
                StaffId = staffId,
                Month = month,
                Year = year,
                TaskPoints = finalTaskPoints,
                GoalPoints = finalGoalPoints,
                AttitudeScore = attitudeScore,
                TaskPenaltyPoints = taskPenaltyPoints,
                WarningPenaltyPoints = warningPenalty,
                Productivity = productivity,
                TotalScore = totalScore
            };

            _context.MonthlyProductivity.Add(data);
            await _context.SaveChangesAsync();
        }

    }
}