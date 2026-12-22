using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore.Metadata.Internal;

namespace staff            
{

    public class User
    {
        [Key]
        public int UserId { get; set; }
        public string Name { get; set; }
        public string Email { get; set; }
        public string Department { get; set; }
        public string Role { get; set; }
        public string Created_by { get; set; }
        public string Status { get; set; }
        public bool wasEdited { get; set; }
        public string? FcmToken { get; set; }
    }
    public class Department
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public string DepartmentName { get; set; }

        public string SubDepartment { get; set; }

        public string Zone { get; set; }
    }
    public class SendOTP
    {
        [Key]
        public int Id { get; set; }
        public string Email { get; set; }
        public string OTP_Hash { get; set; }
        public int Resend_Count { get; set; }
        public DateTime Created_At { get; set; }
        public DateTime Expire_At { get; set; }
    }
    public class Goal
    {
        [Key]
        public int Id { get; set; }

        public string? GoalCode { get; set; }

        public string GoalType { get; set; } 

        public int? ParentGoalId { get; set; }

        [Required]
        public string Title { get; set; }

        public string? Priority { get; set; }

        public DateTime StartDate { get; set; }

        public DateTime DueDate { get; set; }

        public DateTime? Completed_Date { get; set; }

        public string? Status { get; set; }

        public int Progress { get; set; } = 0;

        public int Goalpoints { get; set; } = 0;
        public int? TargetQuantity { get; set; } = 0;

        public int? CompletedQuantity { get; set; } = 0;

        public int CreatedBy { get; set; }

        /// <summary>Default or Percent.</summary>
        public string PerformanceType { get; set; } = "Default";

        /// <summary>Percent goals: target % (Increase: reach or exceed, Decrease: stay at or below).</summary>
        public decimal? TargetPercent { get; set; }

        /// <summary>Increase or Decrease.</summary>
        public string? PercentDirection { get; set; }

        /// <summary>Average of its tasks' achieved %.</summary>
        public decimal? AchievedPercent { get; set; }
    }
    public class GoalAssignment
    {
        [Key]
        public int Id { get; set; }

        public int GoalId { get; set; }

        public int UserId { get; set; }
    }
    public class TaskTable
    {
        [Key]
        public int Id { get; set; }

        [MaxLength(10)]
        public string TaskCode { get; set; }
        public string? GoalCode { get; set; }
        public string Task { get; set; }
        public string Description { get; set; }
        public string Priority { get; set; }

        public string Status { get; set; } = "NotStarted";

        public DateTime Created_At { get; set; }
        public DateTime Due_Date { get; set; }

        public DateTime Completed_Date { get; set; }   

        public int Members { get; set; }
        public bool wasEdited { get; set; }
        public string PerformanceType { get; set; } = "Default";

        public int? Quantity { get; set; }
        public int? CompletedQuantity { get; set; }

        public TimeSpan? StartTime { get; set; }

        public TimeSpan? EndTime { get; set; }

        /// <summary>
        /// When true, assignees add dated subtasks; main completes only manually after all children are done.
        /// </summary>
        public bool AllowSubtasks { get; set; }

        /// <summary>
        /// Parent task code when this row is a subtask; null for top-level tasks.
        /// </summary>
        [MaxLength(10)]
        public string? ParentTaskCode { get; set; }

        /// <summary>Percent tasks: target % to reach (Increase) or stay under (Decrease).</summary>
        public decimal? TargetPercent { get; set; }

        /// <summary>Increase or Decrease.</summary>
        public string? PercentDirection { get; set; }

        /// <summary>Percent entered when the task is completed.</summary>
        public decimal? AchievedPercent { get; set; }
    }
    public class TaskMember
    {
        [Key]
        public int Id { get; set; }

        [MaxLength(10)]
        public string TMCode { get; set; } 

        [MaxLength(10)]
        public string TaskCode { get; set; } 

        public string Assign_To { get; set; }
        public string Assign_By { get; set; }
        public string UserStatus { get; set; } = "Not Started";
        public DateTime Assigned_At { get; set; }
        public int? SplitId { get; set; }
    }

    public class TaskQuantitySplit
    {
        [Key]
        public int Id { get; set; }

        [MaxLength(10)]
        public string TaskCode { get; set; }

        public int Quantity { get; set; }

        public int CompletedQuantity { get; set; } = 0;
    }

    public class Auditlog {

        public int Id { get; set; }
        public string EntityId { get; set; }
        public string EntityType {get;set;}
        public string Action { get; set; }

        public string Fieldchanged { get; set; }
        public string Oldvalue { get; set; }
        public string Newvalue { get; set; }
        public string EditedUid { get; set; }
        public string EditedRole { get; set; }
        public DateTime ChangeDateandTime { get; set; }

    }
    public class TaskReview
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public string? TaskCode { get; set; }
        [Required]
        public int StaffId { get; set; }

        [Required]
        public string? ReviewedById { get; set; }

        [Required]
        public int SystemPoints { get; set; }

        public int FinalPoints { get; set; }

        public bool IsDelayJustified { get; set; } = false;

        public string? DelayReason { get; set; }

        public string? Comment { get; set; }

        public DateTime ReviewedAt { get; set; } = DateTime.Now;
    }
    public class Announcement
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public string Title { get; set; }

        public string? Description { get; set; }

        [Required]
        public string FileType { get; set; }
        public string? FileName { get; set; }
        public string? FilePath { get; set; }  

        public string? JsonData { get; set; } 

        [Required]
        public string TargetRole { get; set; } 

        public string CreatedBy { get; set; }

        public DateTime CreatedDate { get; set; } = DateTime.Now;
    }
    public class WorkLog
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        public DateTime WorkDate { get; set; }

        public DateTime Time { get; set; }
        public string WorkType { get; set; }

        public string Title { get; set; }
        public string Description { get; set; }

        public string DepartmentName { get; set; }
    
        public string Status { get; set; }

        public double Latitude { get; set; }
        public double Longitude { get; set; }
        public string LocationName { get; set; }
        public string ImageUrl { get; set; }
        public DateTime? OutTime { get; set; }
        public double? OutLatitude { get; set; }
        public double? OutLongitude { get; set; }
        public string? OutLocationName { get; set; }
        public string? OutImageUrl { get; set; }

    }
    public class Warning
    {
        [Key]
        public int WarningId { get; set; }

        [Required]
        public int SenderId { get; set; }

        [Required]
        public int ReceiverId { get; set; }

        [Required]
       
        public string Title { get; set; }

        [Required]
        public string Message { get; set; }

        [Required]
       
        public string Severity { get; set; } 

        [Required]
        public int EscalationLevel { get; set; } 

        [Required]
      
        public string Status { get; set; } = "Active"; 

        public DateTime CreatedDate { get; set; } = DateTime.UtcNow;

        public bool IsRead { get; set; } = false;
    }
    public class Notification
{
    [Key]
    public long Id { get; set; }


    [Required]
    [MaxLength(255)]
    public string Title { get; set; } = string.Empty;

    [Required]
    public string Message { get; set; } = string.Empty;

    public long? SenderId { get; set; }

    [Required]
    public long? ReceiverId { get; set; }

   public string? RelatedId { get; set; }

    public bool IsRead { get; set; } = false;

}
    public class MonthlyProductivity
    {
        public int Id { get; set; }

        public int StaffId { get; set; }

        public int Month { get; set; }

        public int Year { get; set; }

        // Task /40 or /70
        public decimal TaskPoints { get; set; }

        // Goal /30 or /70
        public decimal GoalPoints { get; set; }

        // Attitude & Behaviour /15
        public decimal AttitudeScore { get; set; }

        // Task removal penalty
        public decimal TaskPenaltyPoints { get; set; }

        public decimal WarningPenaltyPoints { get; set; }


        // Productivity /85
        public decimal Productivity { get; set; }

        // Final score /100
        public decimal TotalScore { get; set; }
    }
    /// <summary>
    /// One 5S score per group per department/year/month.
    /// Department 5S = average of group Points (not stored separately).
    /// </summary>
    public class FiveSPoints
    {
        public int Id { get; set; }
        public string Department { get; set; } = string.Empty;
        public int Year { get; set; }
        public int Month { get; set; }
        public int? GroupId { get; set; }
        public decimal Points { get; set; }
    }

    public class FiveSGroup
    {
        public int Id { get; set; }
        public string Department { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public bool IsActive { get; set; } = true;
        public string? ZoneNo { get; set; }
        public string? Floor { get; set; }
        public string? TeamName { get; set; }
        public int? AuditorId { get; set; }
        public int? LeaderId { get; set; }
    }

    public class FiveSGroupMember
    {
        public int Id { get; set; }
        public int GroupId { get; set; }
        public int UserId { get; set; }
    }

    public class CreateFiveSGroupDto
    {
        public string Department { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public List<int> MemberIds { get; set; } = new();
        public string? ZoneNo { get; set; }
        public string? Floor { get; set; }
        public string? TeamName { get; set; }
        public int? AuditorId { get; set; }
        public int? LeaderId { get; set; }
    }

    public class SaveFiveSPointsDto
    {
        public string Department { get; set; } = string.Empty;
        public int Year { get; set; }
        public int Month { get; set; }
        public int GroupId { get; set; }
        public decimal Points { get; set; }
    }
    public class QualityMetrics
    {
        public int Id { get; set; }

        public int StaffId { get; set; }

        public DateTime DateTime { get; set; }

        public int TotalWork { get; set; }

        public int Complaints { get; set; }

        public double Points { get; set; }

    }
    public class LeaveForm
    {
        public int Id { get; set; }
        public int SenderId { get; set; }
        public int ReceiverId { get; set; }

        public string? Name { get; set; }
        public string? Designation { get; set; }
        public string? Reason { get; set; }

        public DateTime FromDate { get; set; }
        public DateTime ToDate { get; set; }

        public string? LeaveType { get; set; }
        public decimal? TotalDays { get; set; }

        public string? ContactNumber { get; set; }

        public string? Status { get; set; }    
        public DateTime? ApprovedDate { get; set; }
        public string? RejectionReason { get; set; }
        public DateTime? SubmittedDate { get; set; }
        public string? ApplicationSource { get; set; }
        public string LeaveTyp { get; set; }
        public int? CompensationExtraWorkId { get; set; }
    }
    public class PermissionForm
    {
        public int Id { get; set; }

        public int SenderId { get; set; }
        public int ReceiverId { get; set; }
        public string? Name { get; set; }
        public string? Designation { get; set; }
        public string? Reason { get; set; }

        public DateTime Date { get; set; }

        public TimeSpan FromTime { get; set; }
        public TimeSpan ToTime { get; set; }

        public decimal TotalHours { get; set; }

        public string? Status { get; set; }
        public DateTime? SubmittedDate { get; set; }
    }
    public class UserProfile
    {
        public int Id { get; set; }
        public int UserId { get; set; }

        public string? Name { get; set; }
        public string? Email { get; set; }
        public string? BloodGroup { get; set; }
        public DateTime? DateOfBirth { get; set; }
        public string? Gender { get; set; }
        public string? ContactNumber { get; set; }
        public string? EmergencyContact { get; set; }
        public string? Address { get; set; }

        public string? EmployeeId { get; set; }
        public string? Designation { get; set; }
        public string? Department { get; set; }
        public DateTime? DateOfJoining { get; set; }
        public string? ReportingManager { get; set; }

        public string? ProfileImage { get; set; }

        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
    }
    public class OverTime
        {
            public int Id { get; set; }

            // Staff who is expected to do overtime
            public int Uid { get; set; }

            // Department
            public string Dept { get; set; }

            // Overtime date and time
            public DateTime Date { get; set; }

            public TimeSpan FromTime { get; set; }

            public TimeSpan ToTime { get; set; }

            public decimal TotalHours { get; set; }

            // Manager's reason for requesting overtime
            public string Reason { get; set; }
        public int? Approved_by { get; set; }

        // Pending / Accepted / Rejected
        public string StaffStatus { get; set; }

            // If staff rejects, store the reason

            // Pending / Approved / Rejected
            public string ManagerStatus { get; set; }

        // If manager rejects after overtime
        public string? StaffResponseReason { get; set; }
        public string? ManagerResponseReason { get; set; }
        // Manager who created the overtime request
        public int? RequestedBy { get; set; }
        }
    public class TaskMemberRemoval
    {
        [Key]
        public int Id { get; set; }

        public string TaskCode { get; set; }

        public int UserId { get; set; }

        public decimal PenaltyPoints { get; set; }

        public string? Reason { get; set; }

        public int RemovedBy { get; set; }

        public DateTime RemovedDate { get; set; }

        public bool IsPenaltyApplied { get; set; }
    }
    public class Roles
    {
        public int Id { get; set; }

        public string RoleName { get; set; }
        public int Position { get; set; }

        public bool Status { get; set; } 
    }
    public class ExtraWork
    {
        public int Id { get; set; }
        public int ManagerId { get; set; }
        public int StaffId { get; set; }
        public string? TaskId { get; set; }
        public string WorkType { get; set; }
        public DateTime WorkDate { get; set; }
        public decimal ExpectedHours { get; set; }
        public TimeSpan StartTime { get; set; }

        public TimeSpan EndTime { get; set; }
        public string Reason { get; set; }
        public string Status { get; set; }
        public string? StaffRemarks { get; set; }
        public string? ManagerRemarks { get; set; }
        public int? VerifiedBy { get; set; }
        public bool IsCompensationUsed { get; set; }
    }
    public class PunchCorrection
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        public DateTime Date { get; set; }

        public string CorrectionType { get; set; }

        public TimeSpan PunchTime { get; set; }

        public string Reason { get; set; } 

        public string Status { get; set; } 

        public int? ApprovedById { get; set; }

    }
    public class AttitudeBehaviourScore
    {
        public int Id { get; set; }

        public int StaffId { get; set; }

        public string Department { get; set; }
        public DateTime Date { get; set; }

        public int Communication { get; set; }

        public int Punctuality { get; set; }

        public int Integrity { get; set; }

        public int Total { get; set; }

       
    }
    public class DepartmentAccess
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        public int RoleId { get; set; }

        public int HeadDepartmentId { get; set; }

        public int SubDepartmentId { get; set; }
    }
  
    //---------------------------------------------------------------------------------//



    public class VerifyOtp
    {
        public string EmailorName { get; set; }
        public string Otp { get; set; }
    }
    public class CreateUser
    {
        public int UserId { get; set; }
        public string Name { get; set; }
        public string Email { get; set; }
        public string Department { get; set; }
        public string Role { get; set; }
    }
    public class ApproveUser
    {
        public int UserId { get; set; }
        public bool Approve { get; set; }
    }
   
    public class CreateTaskDto
    {
        public string Task { get; set; }

        public string? GoalCode { get; set; }

        public string Description { get; set; }

        public string Priority { get; set; }

        public DateTime Start_date { get; set; }

        public DateTime Due_Date { get; set; }

        public string PerformanceType { get; set; }

        // Task total quantity
        public int? Quantity { get; set; }

        public TimeSpan? StartTime { get; set; }

        public TimeSpan? EndTime { get; set; }

        // Users assigned to the task
        public List<int> AssignedToIds { get; set; } = new();

        // Quantity shares
        public List<QuantitySplitDto>? QuantitySplits { get; set; }

        /// <summary>
        /// Opt-in: assignees can add dated subtasks under this main task.
        /// </summary>
        public bool AllowSubtasks { get; set; }

        // Percent performance type
        public decimal? TargetPercent { get; set; }
        public string? PercentDirection { get; set; }
    }

    public class CreateSubTaskDto
    {
        public string ParentTaskCode { get; set; }
        public string Task { get; set; }
        public string Description { get; set; }
        public string? Priority { get; set; }
        public DateTime Start_date { get; set; }
        public DateTime Due_Date { get; set; }
    }

    public class QuantitySplitDto
    {
        public int Quantity { get; set; }

        public List<int> MemberIds { get; set; } = new();
    }
    public class UpdateTaskStatusDto
    {
        public string TaskCode { get; set; }
        public string Status { get; set; }

        public int? CompletedQuantity { get; set; }

        // Required when completing a Percent task
        public decimal? CompletedPercent { get; set; }

        // Required when the task has quantity splits
        public int? SplitId { get; set; }
    }
    public class StatusUpdateDto
    {
        public string Status { get; set; }
    }
    public class EditTaskDto
    {
        public string TaskCode { get; set; }
        public string Task { get; set; }
        public string Description { get; set; }
        public string Priority { get; set; }
        public DateTime Due_Date { get; set; }
        public List<int> AssignedToIds { get; set; }
        public List<RemoveTaskMemberDto> RemovedMembers { get; set; }
        public string? PerformanceType { get; set; }
        public int? Quantity { get; set; }

        public TimeSpan? StartTime { get; set; }

        public TimeSpan? EndTime { get; set; }

        public decimal? TargetPercent { get; set; }
        public string? PercentDirection { get; set; }
    }
    public class UpdateUserDto
    {
        public string Name { get; set; }
        public string Email { get; set; }
        public string Department { get; set; }
        public string Role { get; set; }
    }
    public class ReviewTaskDto
    {
        public string TaskCode { get; set; }
        public int StaffId { get; set; }
        public bool IsDelayJustified { get; set; }

        public int? ManagerPoints { get; set; }

        public string? DelayReason { get; set; }

        public string? Comment { get; set; }
    }
    public class CreateWorkLogDto
    {
        public DateTime WorkDate { get; set; }

        // Actual work title
        public string Title { get; set; }

        // IN or OUT
        public string WorkType { get; set; }

        public string Description { get; set; }

        public bool IsSubmit { get; set; }

        public double Latitude { get; set; }

        public double Longitude { get; set; }

        public string LocationName { get; set; }

        public IFormFile? Image { get; set; }
    }
    public class CheckOutWorkLogDto
    {
        public double Latitude { get; set; }

        public double Longitude { get; set; }

        public string? LocationName { get; set; }

        public IFormFile? Image { get; set; }
    }
    public class UpdateGoalDto
    {
        public string? Title { get; set; }

        public string? Priority { get; set; }

        public DateTime? DueDate { get; set; }

        public int? TargetQuantity { get; set; }

        public decimal? TargetPercent { get; set; }
        public string? PercentDirection { get; set; }

        // New assigned staff
        public List<int>? AssignedUserIds { get; set; }
    }
    public class UpdateUserProfileDto
    {
        public string? Name { get; set; }
        public string? Email { get; set; }
        public string? BloodGroup { get; set; }
        public DateTime? DateOfBirth { get; set; }
        public string? Gender { get; set; }
        public string? ContactNumber { get; set; }
        public string? EmergencyContact { get; set; }
        public string? Address { get; set; }

        public string? EmployeeId { get; set; }
        public string? Designation { get; set; }
        public string? Department { get; set; }
        public DateTime? DateOfJoining { get; set; }
        public string? ReportingManager { get; set; }
        public IFormFile? ProfileImage { get; set; }
    }
    public class RemoveTaskMemberDto
    {
        public int UserId { get; set; }

        public string? Reason { get; set; }
    }
    public class PunchCorrectionDto
    {
        public int UserId { get; set; }

        public DateTime Date { get; set; }

        public string CorrectionType { get; set; } 

        public TimeSpan PunchTime { get; set; }

        public string Reason { get; set; }
    }
    public class PunchCorrectionActionDto
    {
        public bool Approved { get; set; }

    }
    public class AttitudeBehaviourScoreDto
    {
        public int StaffId { get; set; }

        public int Communication { get; set; }

        public int Punctuality { get; set; }

        public int Integrity { get; set; }

        public DateTime Date { get; set; }
    }
    public class RegisterFcmTokenRequest
    {
        public string FcmToken { get; set; } 
    }
    public class CreateOvertimeDto
    {
        public int Uid { get; set; }
        public string Dept { get; set; }
        public DateTime Date { get; set; }
        public TimeSpan FromTime { get; set; }
        public TimeSpan ToTime { get; set; }
        public string Reason { get; set; }
    }
    public class StaffOvertimeResponseDto
    {
        public string Status { get; set; }
        public string? Reason { get; set; }
    }
    public class ManagerOvertimeResponseDto
    {
        public string Status { get; set; }
        public string? Reason { get; set; }
    }
    public class CreateExtraWorkRequest
    {
        public int StaffId { get; set; }

        public string? TaskId { get; set; }

        public string WorkType { get; set; } 

        public DateTime WorkDate { get; set; }

        public decimal ExpectedHours { get; set; }

        public TimeSpan StartTime { get; set; }

        public TimeSpan EndTime { get; set; }

        public string Reason { get; set; }
    }
    public class StaffExtraWorkResponseDto
    {
        public string Status { get; set; } 
        public string? StaffRemarks { get; set; }
    }
    public class ManagerExtraWorkResponseRequest
    {
        public string Status { get; set; } = string.Empty;
        public string? ManagerRemarks { get; set; }
    }
    public class DepartmentAccessRequest
    {
        public int UserId { get; set; }
        public int RoleId { get; set; }

        public int HeadDepartmentId { get; set; }

        public List<int> SubDepartmentIds { get; set; } = new();
    }
    public class ConsultantDepartmentRequest
    {
        public int UserId { get; set; }
        public List<int> DepartmentIds { get; set; } = new();
        public List<string> DepartmentNames { get; set; } = new();
    }
    public class CreateGoalRequest
    {
        public string GoalType { get; set; }

        public string Title { get; set; }

        public string? Priority { get; set; }

        public DateTime StartDate { get; set; }

        public DateTime DueDate { get; set; }

        public int? TargetQuantity { get; set; }

        // Percent performance type (Default or Percent)
        public string? PerformanceType { get; set; }
        public decimal? TargetPercent { get; set; }
        public string? PercentDirection { get; set; }

        public int? ParentGoalId { get; set; }

        public List<int>? AssignedUserIds { get; set; }
        public List<int>? YearlyAssignedUserIds { get; set; }
        public List<MonthlyGoalRequest>? MonthlyGoals { get; set; }
    }
    public class MonthlyGoalRequest
    {
        public string Title { get; set; }

        public string? Priority { get; set; }

        public DateTime StartDate { get; set; }

        public DateTime DueDate { get; set; }

        public List<int> AssignedUserIds { get; set; } = new();
        public int? TargetQuantity { get; set; }
    }

    public class ServiceComplaint
    {
        public int Id { get; set; }
        public string ItemName { get; set; } = "";
        public int Year { get; set; }
        public int Month { get; set; }
        public int ComplaintCount { get; set; }
        public int SalesCount { get; set; }
        public int CreatedByUserId { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    public class ServiceComplaintRequest
    {
        public string ItemName { get; set; } = "";
        public int Year { get; set; }
        public int Month { get; set; }
        public int ComplaintCount { get; set; }
        public int SalesCount { get; set; }
    }

    public class ServiceItem
    {
        public int Id { get; set; }
        public string ItemName { get; set; } = "";
        public int CreatedByUserId { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class ServiceItemRequest
    {
        public string ItemName { get; set; } = "";
    }
}


