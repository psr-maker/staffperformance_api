using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json;
using OfficeOpenXml;
using staff_work_tracking.Data;
using StaffWork_Track.Services;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Security.Claims;
using System.Text.Json;

namespace staff.Controllers
{
    [Route("api/Announcement")]
    [ApiController]
    [TypeFilter(typeof(ConsultantReadOnlyFilter))]
    public class AnnouncementsController : ControllerBase
    {

        private readonly AppDbContext _context;
        private readonly IWebHostEnvironment _env;
        private readonly GeoService _geoService;
        private readonly FirebaseNotificationService _firebaseNotificationService;
        private readonly IAmazonS3 _s3;
        private readonly IConfiguration _configuration;

        public AnnouncementsController(
     AppDbContext context,
     IWebHostEnvironment env,
     GeoService geoService,
     FirebaseNotificationService firebaseNotificationService,
     IAmazonS3 s3,
     IConfiguration configuration)
        {
            _context = context;
            _env = env;
            _geoService = geoService;
            _firebaseNotificationService = firebaseNotificationService;
            _s3 = s3;
            _configuration = configuration;
        }


        [Authorize]
        [HttpPost("postannouncements")]
        [RequestSizeLimit(50_000_000)]
        public async Task<IActionResult> UploadAnnouncement([FromForm] string title,[FromForm] string? description,[FromForm] string targetRole,IFormFile? file)
        {
            var userIdClaim = User.FindFirst("UserId")?.Value;
            if (userIdClaim == null)
                return Unauthorized();

            long senderId = long.Parse(userIdClaim);
            string? filePath = null;
            string fileType = "text";
            string? jsonData = null;
            string? ext = null; // ✅ MOVE HERE

            // 📁 FILE UPLOAD
            if (file != null && file.Length > 0)
            {
                ext = Path.GetExtension(file.FileName).ToLower(); // ✅ assign here

                var folder = "/var/www/uploads/announcements";
                if (!Directory.Exists(folder))
                    Directory.CreateDirectory(folder);

                var fileName = Guid.NewGuid() + ext;
                var fullPath = Path.Combine(folder, fileName);

                using (var stream = new FileStream(fullPath, FileMode.Create))
                {
                    await file.CopyToAsync(stream);
                }

                filePath = $"/uploads/announcements/{fileName}";

                fileType = ext switch
                {
                    ".pdf" => "pdf",
                    ".jpg" or ".jpeg" or ".png" => "image",
                    ".csv" => "excel",
                    ".xls" or ".xlsx" => "excel",
                    _ => "file"
                };

                // ✅ MOVE CSV LOGIC INSIDE SAME BLOCK (BEST PRACTICE)
                if (ext == ".csv")
                {
                    using (var reader = new StreamReader(file.OpenReadStream()))
                    {
                        var lines = new List<string>();
                        while (!reader.EndOfStream)
                            lines.Add(await reader.ReadLineAsync());

                        var headers = lines[0].Split(',');

                        var result = new List<Dictionary<string, string>>();

                        for (int i = 1; i < lines.Count; i++)
                        {
                            var values = lines[i].Split(',');
                            var obj = new Dictionary<string, string>();

                            for (int j = 0; j < headers.Length; j++)
                            {
                                obj[headers[j]] = values[j];
                            }

                            result.Add(obj);
                        }

                        jsonData = JsonConvert.SerializeObject(result);
                    }
                }
            }

            var announcement = new Announcement
            {
                Title = title,
                Description = description,
                TargetRole = targetRole,
                FileType = fileType,
                FilePath = filePath,
                FileName = file?.FileName,
                JsonData = jsonData,
                CreatedBy = senderId.ToString(),
                CreatedDate = DateTime.UtcNow
            };

            _context.Announcements.Add(announcement);
            await _context.SaveChangesAsync();
            // =====================================================
            // SEND ANNOUNCEMENT NOTIFICATION TO TARGET ROLE
            // =====================================================

            //       var targetUsers = await _context.Users
            //.Where(u =>
            //    !string.IsNullOrWhiteSpace(u.FcmToken) &&
            //    (
            //        targetRole == "All" ||
            //        u.Role == targetRole
            //    )
            //)
            //.ToListAsync();

            //       foreach (var user in targetUsers)
            //       {
            //           try
            //           {
            //               await _firebaseNotificationService.SendNotificationAsync(
            //                   user.FcmToken!,
            //                   "New Announcement",
            //                   title
            //               );

            //               Console.WriteLine(
            //                   $"Announcement notification sent to {user.Name} ({user.UserId})"
            //               );
            //           }
            //           catch (Exception ex)
            //           {
            //               Console.WriteLine(
            //                   $"FCM Error for user {user.UserId}: {ex.Message}"
            //               );
            //           }
            //       }

            // =====================================================
            // SEND ANNOUNCEMENT NOTIFICATION TO TARGET ROLE
            // =====================================================

            var targetUsers = await _context.Users
                .Where(u =>
                    !string.IsNullOrWhiteSpace(u.FcmToken)
                    &&
                    (
                        // -----------------------------------------
                        // ALL
                        // -----------------------------------------
                        targetRole == "All"

                        ||

                        // -----------------------------------------
                        // MANAGER (ROLE 3) 
                        // Send to Manager (3)
                        // AND Operation Head (2)
                        // -----------------------------------------
                        (
                            targetRole == "3"
                            &&
                            (
                                u.Role == "3" ||
                                u.Role == "2"
                            )
                        )

                        ||

                        // -----------------------------------------
                        // OTHER ROLES
                        // -----------------------------------------
                        (
                            targetRole != "All"
                            &&
                            targetRole != "3"
                            &&
                            u.Role == targetRole
                        )
                    )
                )
                .ToListAsync();


            // =====================================================
            // SEND NOTIFICATION
            // =====================================================

            foreach (var user in targetUsers)
            {
                try
                {
                    await _firebaseNotificationService.SendNotificationAsync(
                        user.FcmToken!,
                        "New Announcement",
                        title
                    );

                    Console.WriteLine(
                        $"Announcement notification sent to " +
                        $"{user.Name} ({user.UserId})"
                    );
                }
                catch (Exception ex)
                {
                    Console.WriteLine(
                        $"FCM Error for user {user.UserId}: {ex.Message}"
                    );
                }
            }
            return Ok(new
            {
                message = "Announcement created",
                id = announcement.Id
            });
        }


        [Authorize]
        [HttpGet("GetAnouncements")]
        public async Task<IActionResult> GetAllAnnouncements()
        {
            var role = User.FindFirst("Role")?.Value;
            var userId = User.FindFirst("UserId")?.Value;

            if (string.IsNullOrEmpty(role))
            {
                return Unauthorized("Role not found.");
            }

            var query = _context.Announcements.AsQueryable();

            // Director = Role 1
            // Director can see every announcement
            if (role != "1")
            {
                query = query.Where(a =>
                    a.TargetRole == "All" ||
                    a.TargetRole == role ||
                    a.CreatedBy == userId
                );
            }

            var announcements = await query
                .OrderByDescending(a => a.CreatedDate)
                .Select(a => new
                {
                    a.Id,
                    a.Title,
                    a.Description,
                    a.FileType,
                    a.FilePath,
                    a.FileName,
                    a.JsonData,
                    a.TargetRole,
                    a.CreatedBy,
                    a.CreatedDate
                })
                .ToListAsync();

            return Ok(announcements);
        }

        [Authorize]
        [HttpDelete("delete-announcement/{id}")]
        public async Task<IActionResult> DeleteAnnouncement(int id)
        {
            var announcement = await _context.Announcements
                .FirstOrDefaultAsync(a => a.Id == id);

            if (announcement == null)
                return NotFound("Announcement not found");

            // Delete file from disk
            if (!string.IsNullOrEmpty(announcement.FilePath))
            {
                var fullPath = Path.Combine(_env.WebRootPath, announcement.FilePath.TrimStart('/'));

                if (System.IO.File.Exists(fullPath))
                {
                    System.IO.File.Delete(fullPath);
                }
            }

            _context.Announcements.Remove(announcement);
            await _context.SaveChangesAsync();

            return Ok(new { message = "Announcement deleted successfully" });
        }


        [Authorize]
        [HttpPost("addworklog")]
        [RequestSizeLimit(50_000_000)]
        public async Task<IActionResult> AddWorkLog(
       [FromForm] CreateWorkLogDto dto)
        {
            try
            {
            
                var userIdClaim = User.FindFirst("UserId")?.Value;

                if (userIdClaim == null)
                    return Unauthorized("Invalid token.");

                if (!int.TryParse(userIdClaim, out int userId))
                    return Unauthorized("Invalid User ID.");

                var user = await _context.Users
                    .FirstOrDefaultAsync(u => u.UserId == userId);

                if (user == null)
                    return Unauthorized("User not found.");


                if (string.IsNullOrWhiteSpace(dto.Title))
                {
                    return BadRequest(
                        "Work title is required."
                    );
                }

                if (string.IsNullOrWhiteSpace(dto.WorkType))
                {
                    return BadRequest(
                        "Work type is required."
                    );
                }

                var workType =
                    dto.WorkType.Trim().ToUpper();

                if (workType != "IN" &&
     workType != "OUT")
                {
                    return BadRequest(
                        "WorkType must be IN or OUT."
                    );
                }

                if (workType == "OUT")
                {
                    return BadRequest(
                        "Check out from the existing worklog."
                    );
                }


                if (dto.Latitude == 0 ||
                    dto.Longitude == 0)
                {
                    return BadRequest(
                        "Location is required."
                    );
                }

                if (dto.Image == null)
                {
                    return BadRequest(
                        "Photo is required."
                    );
                }
                var workDate = DateTime.SpecifyKind(dto.WorkDate.Date, DateTimeKind.Unspecified);
                var currentTime = DateTime.SpecifyKind(DateTime.Now, DateTimeKind.Unspecified);

                var imagePath = await UploadWorkLogImageAsync(dto.Image);

                var workLog = new WorkLog
                {
                    UserId = userId,

                    WorkDate = workDate,

                    Title = dto.Title.Trim(),

                    WorkType = workType,

                    Time = currentTime,

                    Description =
                        dto.Description?.Trim(),

                    DepartmentName =
                        user.Department,

                    Status =
                        dto.IsSubmit
                            ? "Submitted"
                            : "Draft",

                    Latitude =
                        dto.Latitude,

                    Longitude =
                        dto.Longitude,

                    LocationName =
                        dto.LocationName,

                    ImageUrl =
                        imagePath
                };


                _context.WorkLog.Add(workLog);

                await _context.SaveChangesAsync();

                return Ok(new
                {
                    message =
                        $"{workType} worklog saved successfully.",

                    id = workLog.Id,

                    title = workLog.Title,

                    workType = workLog.WorkType,

                    time = workLog.Time,

                    status = workLog.Status,

                    imageUrl = GetWorkLogImageUrl(workLog.ImageUrl)
                });
            }
            catch (Exception ex)
            {
                return StatusCode(
                    500,
                    new
                    {
                        message =
                            "Error while creating worklog.",

                        error = ex.Message
                    }
                );
            }
        }
       
        
        [Authorize]
        [HttpPost("checkout/{id}")]
        [RequestSizeLimit(50_000_000)]
        public async Task<IActionResult> CheckOut(int id,[FromForm] CheckOutWorkLogDto dto)
        {
            try
            {
                // =====================================================
                // 1. GET LOGGED-IN USER
                // =====================================================

                var userIdClaim = User.FindFirst("UserId")?.Value;

                if (userIdClaim == null)
                    return Unauthorized("Invalid token.");

                if (!int.TryParse(userIdClaim, out int userId))
                    return Unauthorized("Invalid User ID.");


                // =====================================================
                // 2. FIND EXISTING WORKLOG
                // =====================================================

                var workLog = await _context.WorkLog
                    .FirstOrDefaultAsync(w =>
                        w.Id == id &&
                        w.UserId == userId);

                if (workLog == null)
                {
                    return NotFound("Worklog not found.");
                }


                // =====================================================
                // 3. CHECK ALREADY CHECKED OUT
                // =====================================================

                if (!string.IsNullOrWhiteSpace(workLog.OutImageUrl))
                {
                    return BadRequest(
                        "This worklog is already checked out."
                    );
                }


                // =====================================================
                // 4. VALIDATE LOCATION
                // =====================================================

                if (dto.Latitude == 0 ||
                    dto.Longitude == 0)
                {
                    return BadRequest(
                        "Location is required."
                    );
                }


                // =====================================================
                // 5. VALIDATE PHOTO
                // =====================================================

                if (dto.Image == null)
                {
                    return BadRequest(
                        "Photo is required."
                    );
                }


                // =====================================================
                // 6. SAVE CHECK-OUT IMAGE
                // =====================================================

                var imagePath = await UploadWorkLogImageAsync(dto.Image);


                // =====================================================
                // 7. UPDATE SAME WORKLOG ROW
                // =====================================================

                workLog.OutTime = DateTime.Now;

                workLog.OutLatitude =
                    dto.Latitude;

                workLog.OutLongitude =
                    dto.Longitude;

                workLog.OutLocationName =
                    dto.LocationName;

                workLog.OutImageUrl =
                    imagePath;


                // =====================================================
                // 8. SAVE
                // =====================================================

                await _context.SaveChangesAsync();


                // =====================================================
                // 9. RESPONSE
                // =====================================================

                return Ok(new
                {
                    message = "Worklog checked out successfully.",

                    id = workLog.Id,

                    outTime = workLog.OutTime,

                    outLocationName =
                        workLog.OutLocationName,

                    outImageUrl = GetWorkLogImageUrl(workLog.OutImageUrl)
                });
            }
            catch (Exception ex)
            {
                return StatusCode(
                    500,
                    new
                    {
                        message =
                            "Error while checking out worklog.",

                        error = ex.Message
                    }
                );
            }
        }

        [Authorize]
        [HttpGet("myworklogs")]
        public async Task<IActionResult> GetMyWorkLogs([FromQuery] DateTime date)
        {
            var userIdClaim = User.FindFirst("UserId")?.Value;

            if (userIdClaim == null)
                return Unauthorized("Invalid token.");

            if (!int.TryParse(userIdClaim, out int userId))
                return Unauthorized("Invalid User ID.");

            var logs = await _context.WorkLog
                .Where(w =>
                    w.UserId == userId &&
                    w.WorkDate.Date == date.Date
                )
                .OrderBy(w => w.Time)
                .Select(w => new
                {
                    w.Id,

                    // Actual work title
                    w.Title,

                    // IN
                    w.WorkType,

                    w.Description,

                    // Check-in time
                    w.Time,

                    w.Status,

                    // Check-in location
                    w.Latitude,
                    w.Longitude,
                    w.LocationName,
                    w.ImageUrl,

                    // Check-out details
                    w.OutTime,
                    w.OutLatitude,
                    w.OutLongitude,
                    w.OutLocationName,
                    w.OutImageUrl,

                    w.WorkDate
                })
                .ToListAsync();

            var response = logs.Select(w => new
            {
                w.Id,
                w.Title,
                w.WorkType,
                w.Description,
                w.Time,
                w.Status,
                w.Latitude,
                w.Longitude,
                w.LocationName,

                ImageUrl = GetWorkLogImageUrl(w.ImageUrl),

                w.OutTime,
                w.OutLatitude,
                w.OutLongitude,
                w.OutLocationName,

                OutImageUrl = GetWorkLogImageUrl(w.OutImageUrl),

                w.WorkDate
            });

            return Ok(response);
        }

        [Authorize]
        [HttpGet("department-worklogs")]
        public async Task<IActionResult> GetDepartmentWorkLogs( [FromQuery] DateTime? date)
        {
            var userIdClaim = User.FindFirst("UserId");

            if (userIdClaim == null)
                return Unauthorized();

            int userId = int.Parse(userIdClaim.Value);

            var user = await _context.Users
                .FirstOrDefaultAsync(u => u.UserId == userId);

            if (user == null)
                return NotFound("User not found");

            var query =
                from w in _context.WorkLog
                join u in _context.Users
                    on w.UserId equals u.UserId
                where w.DepartmentName == user.Department
                      && w.Status == "Submitted"
                select new
                {
                    w.Id,

                    // Work title
                    w.Title,

                    // IN
                    w.WorkType,

                    w.Description,

                    // Check-in time
                    w.Time,

                    w.Status,

                    // Check-in location
                    w.Latitude,
                    w.Longitude,
                    w.LocationName,
                    w.ImageUrl,

                    // Check-out details
                    w.OutTime,
                    w.OutLatitude,
                    w.OutLongitude,
                    w.OutLocationName,
                    w.OutImageUrl,

                    w.WorkDate,

                    // Staff details
                    u.UserId,
                    u.Name
                };

            // Optional date filter
            if (date.HasValue)
            {
                query = query.Where(
                    w => w.WorkDate.Date == date.Value.Date
                );
            }

            var result = await query
                .OrderByDescending(w => w.WorkDate)
                .ThenBy(w => w.Time)
                .ToListAsync();

            var response = result.Select(w => new
            {
                w.Id,
                w.Title,
                w.WorkType,
                w.Description,
                w.Time,
                w.Status,
                w.Latitude,
                w.Longitude,
                w.LocationName,

                ImageUrl = GetWorkLogImageUrl(w.ImageUrl),

                w.OutTime,
                w.OutLatitude,
                w.OutLongitude,
                w.OutLocationName,

                OutImageUrl = GetWorkLogImageUrl(w.OutImageUrl),

                w.WorkDate,
                w.UserId,
                w.Name
            });

            return Ok(response);
        }

        [HttpGet("all-worklogs")]
        public async Task<IActionResult> GetAllWorkLogs(
        [FromQuery] string? department,
        [FromQuery] DateTime? date)
        {
            var query =
                from w in _context.WorkLog
                join u in _context.Users
                    on w.UserId equals u.UserId
                where w.Status == "Submitted"
                select new
                {
                    w.Id,

                    // Staff details
                    UserId = u.UserId,
                    Name = u.Name,

                    // Actual work title
                    w.Title,

                    // IN
                    w.WorkType,

                    w.Description,

                    // Check-in time
                    w.Time,

                    w.Status,

                    // Check-in location
                    w.Latitude,
                    w.Longitude,
                    w.LocationName,
                    w.ImageUrl,

                    // Check-out details
                    w.OutTime,
                    w.OutLatitude,
                    w.OutLongitude,
                    w.OutLocationName,
                    w.OutImageUrl,

                    w.WorkDate,
                    w.DepartmentName
                };

            // Optional date filter
            if (date.HasValue)
            {
                query = query.Where(
                    w => w.WorkDate.Date == date.Value.Date
                );
            }

            // Optional department filter
            if (!string.IsNullOrEmpty(department))
            {
                query = query.Where(
                    w => w.DepartmentName == department
                );
            }

            var result = await query
                .OrderByDescending(w => w.WorkDate)
                .ThenBy(w => w.Time)
                .ToListAsync();

            var response = result.Select(w => new
            {
                w.Id,
                w.UserId,
                w.Name,
                w.Title,
                w.WorkType,
                w.Description,
                w.Time,
                w.Status,
                w.Latitude,
                w.Longitude,
                w.LocationName,

                ImageUrl = GetWorkLogImageUrl(w.ImageUrl),

                w.OutTime,
                w.OutLatitude,
                w.OutLongitude,
                w.OutLocationName,

                OutImageUrl = GetWorkLogImageUrl(w.OutImageUrl),

                w.WorkDate,
                w.DepartmentName
            });

            return Ok(response);
        }

        [Authorize]
        [HttpPost("updateworklogstatus")]
        public async Task<IActionResult> UpdateWorkLogStatus([FromQuery] DateTime workDate,[FromQuery] string status)
        {
          
            var userIdClaim = User.FindFirst("UserId")?.Value;
            if (userIdClaim == null)
                return Unauthorized("Invalid token.");

            int userId = int.Parse(userIdClaim);

            if (status != "Submitted" && status != "Draft")
                return BadRequest("Status must be either 'Draft' or 'Submitted'.");

           
            var workLogs = await _context.WorkLog
                .Where(w => w.UserId == userId && w.WorkDate.Date == workDate.Date)
                .ToListAsync();

            if (!workLogs.Any())
                return NotFound("No worklogs found for this user and date.");

           
            foreach (var log in workLogs)
            {
                log.Status = status;
            }

            await _context.SaveChangesAsync();

            return Ok(new
            {
                message = $"All worklogs for user {userId} on {workDate:yyyy-MM-dd} updated to '{status}'.",
                updatedCount = workLogs.Count
            });
        }


        [Authorize]
        [HttpPost("send-warning")]
        public async Task<IActionResult> SendWarning([FromBody] Warning request)
        {
            var userIdClaim = User.FindFirst("UserId")?.Value;

            if (!int.TryParse(userIdClaim, out int senderId))
                return Unauthorized("Invalid token.");

            var sender = await _context.Users
        .FirstOrDefaultAsync(u => u.UserId == senderId);
            int previousWarningsCount = await _context.Warnings
                .Where(w => w.ReceiverId == request.ReceiverId)
                .CountAsync();

            int escalationLevel = previousWarningsCount + 1;

            var warning = new Warning
            {
                SenderId = senderId,
                ReceiverId = request.ReceiverId,
                Title = request.Title,
                Message = request.Message,
                Severity = request.Severity,
                EscalationLevel = escalationLevel,  
                CreatedDate = DateTime.Now
            };

            _context.Warnings.Add(warning);
            // ✅ Better notification message
       
            // ✅ Create notification
            //var notification = new Notification
            //{
              
            //    Title = request.Title,
            //    Message = message,
            //    SenderId = senderId,
            //    ReceiverId = request.ReceiverId,
                
            //    RelatedId = warning.WarningId.ToString(),
            
            //    IsRead = false
            //};

         //   _context.Notifications.Add(notification);

            // ✅ Save once
            await _context.SaveChangesAsync();

            // Get employee who received warning
            var employee = await _context.Users
                .FirstOrDefaultAsync(u => u.UserId == request.ReceiverId);

            if (employee == null)
            {
                return NotFound("Employee not found.");
            }

            // Notification message
            string employeeMessage =
                $"You received a warning from {sender.Name}";

            // ==========================================
            // 1. SEND NOTIFICATION TO EMPLOYEE
            // ==========================================

            if (!string.IsNullOrWhiteSpace(employee.FcmToken))
            {
                try
                {
                    await _firebaseNotificationService.SendNotificationAsync(
                        employee.FcmToken,
                        "Warning",
                        employeeMessage
                    );
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Employee FCM Error: {ex}");
                }
            }

            // ==========================================
            // 2. GET ALL DIRECTORS
            // Position = 1
            // ==========================================

            var directors = await _context.Users
   .Where(u => !string.IsNullOrWhiteSpace(u.FcmToken))
   .ToListAsync();

            var directorUsers = new List<User>();

            foreach (var user in directors)
            {
                if (int.TryParse(user.Role, out int roleId))
                {
                    var role = await _context.Roles
                        .FirstOrDefaultAsync(r => r.Id == roleId);

                    if (role != null && role.Position == 1)
                    {
                        directorUsers.Add(user);
                    }
                }
            }

            // ==========================================
            // 3. SEND NOTIFICATION TO DIRECTORS
            // ==========================================

            string directorMessage =
     $"{employee.Name} from {employee.Department} received a warning from {sender.Name}";

            foreach (var director in directors)
            {
                try
                {
                    await _firebaseNotificationService.SendNotificationAsync(
                        director.FcmToken,
                        "Employee Warning",
                        directorMessage
                    );
                }
                catch (Exception ex)
                {
                    Console.WriteLine(
                        $"Director FCM Error ({director.UserId}): {ex}"
                    );
                }
            }

         
            return Ok(new
            {
                message = "Warning sent successfully",
                escalationLevel = escalationLevel
            });
        }




        [Authorize]
        [HttpGet("get-warnings")]
        public async Task<IActionResult> GetWarnings()
        {
            try
            {
                var userIdClaim = User.FindFirst("UserId")?.Value;
                var roleClaim = User.FindFirst("Role")?.Value;

                if (!int.TryParse(userIdClaim, out int loggedInUserId) ||
                    string.IsNullOrWhiteSpace(roleClaim))
                {
                    return Unauthorized("Invalid token.");
                }

                var currentUser = await _context.Users
                    .FirstOrDefaultAsync(u => u.UserId == loggedInUserId);

                if (currentUser == null)
                    return NotFound("User not found.");

                var query =
                    from w in _context.Warnings
                    join sender in _context.Users
                        on w.SenderId equals sender.UserId
                    join receiver in _context.Users
                        on w.ReceiverId equals receiver.UserId
                    select new
                    {
                        w.WarningId,
                        w.Title,
                        w.Message,
                        w.Severity,
                        w.EscalationLevel,
                        w.CreatedDate,

                        SenderId = sender.UserId,
                        SenderName = sender.Name,
                        SenderRole = sender.Role,

                        ReceiverId = receiver.UserId,
                        ReceiverName = receiver.Name,
                        ReceiverRole = receiver.Role,
                        ReceiverDept = receiver.Department
                    };

                if (roleClaim == "1")
                {
                    // Director: all warnings.
                }
                else if (roleClaim == "2")
                {
                    // Get departments accessible to this Operation Head.
                    var departmentAccess = await _context.DepartmentAccess
                        .Where(x =>
                            x.UserId == loggedInUserId &&
                            x.RoleId == 2)
                        .ToListAsync();

                    var mySubDepartmentIds = departmentAccess
                        .Select(x => x.SubDepartmentId)
                        .Distinct()
                        .ToHashSet();

                    var departments = await _context.Departments
                        .ToListAsync();

                    var myDepartmentNames = departments
                        .Where(d => mySubDepartmentIds.Contains(d.Id))
                        .Select(d => d.DepartmentName)
                        .Where(name => !string.IsNullOrWhiteSpace(name))
                        .Select(name => name.Trim())
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);

                    // Get users belonging to accessible departments.
                    var allowedUserIds = await _context.Users
                        .Where(u =>
                            u.Department != null &&
                            myDepartmentNames.Contains(u.Department.Trim()))
                        .Select(u => u.UserId)
                        .ToListAsync();

                    // Return warnings received by users in accessible departments.
                    query = query.Where(w =>
                        allowedUserIds.Contains(w.ReceiverId));
                }
                else if (roleClaim == "3")
                {
                    // Manager: warnings for their own department.
                    query = query.Where(w =>
                        w.ReceiverDept == currentUser.Department);
                }
                else
                {
                    // Other employees: only their own warnings.
                    query = query.Where(w =>
                        w.ReceiverId == loggedInUserId);
                }

                var warnings = await query
                    .OrderByDescending(w => w.CreatedDate)
                    .ToListAsync();

                return Ok(warnings);
            }
            catch (Exception ex)
            {
                return StatusCode(500, new
                {
                    message = "Error retrieving warnings.",
                    error = ex.Message
                });
            }
        }


        [Authorize]
        [HttpGet("get-hr-warnings")]
        public async Task<IActionResult> GetHRWarnings()
        {
            try
            {
                var userIdClaim = User.FindFirst("UserId")?.Value;

                if (!int.TryParse(userIdClaim, out int userId))
                    return Unauthorized("Invalid token.");

                // Verify the logged-in user belongs to HR
                var user = await _context.Users
                    .FirstOrDefaultAsync(u => u.UserId == userId);

                if (user == null)
                    return NotFound("User not found.");

                if (string.IsNullOrWhiteSpace(user.Department) ||
                    !user.Department.Trim().Equals(
                        "HR Department",
                        StringComparison.OrdinalIgnoreCase))
                {
                    return StatusCode(403, "Access denied. HR department only.");
                }

                // Get warnings across ALL departments
                var warnings =
                    await (from w in _context.Warnings
                           join sender in _context.Users
                               on w.SenderId equals sender.UserId
                           join receiver in _context.Users
                               on w.ReceiverId equals receiver.UserId
                           select new
                           {
                               w.WarningId,
                               w.Title,
                               w.Message,
                               w.Severity,
                               w.EscalationLevel,
                               w.CreatedDate,

                               SenderId = sender.UserId,
                               SenderName = sender.Name,
                               SenderRole = sender.Role,
                               SenderDept = sender.Department,

                               ReceiverId = receiver.UserId,
                               ReceiverName = receiver.Name,
                               ReceiverRole = receiver.Role,
                               ReceiverDept = receiver.Department
                           })
                           .OrderByDescending(w => w.CreatedDate)
                           .ToListAsync();

                return Ok(warnings);
            }
            catch (Exception ex)
            {
                return StatusCode(500, new
                {
                    message = "Error retrieving HR warnings.",
                    error = ex.Message
                });
            }
        }
        private string? GetWorkLogImageUrl(string? imageKey)
        {
            if (string.IsNullOrWhiteSpace(imageKey))
                return null;

            // Keep old local image paths working.
            if (imageKey.StartsWith("/"))
                return imageKey;

            var bucketName = _configuration["AwsS3:WorkLogBucketName"];

            if (string.IsNullOrWhiteSpace(bucketName))
                throw new Exception("Worklog S3 bucket configuration missing.");

            return _s3.GetPreSignedURL(new GetPreSignedUrlRequest
            {
                BucketName = bucketName,
                Key = imageKey,
                Verb = HttpVerb.GET,
                Expires = DateTime.UtcNow.AddMinutes(30)
            });
        }
        private async Task<string> UploadWorkLogImageAsync(IFormFile image)
        {
            var bucketName = _configuration["AwsS3:WorkLogBucketName"];
            var folder = _configuration["AwsS3:WorkLogFolder"];

            if (string.IsNullOrWhiteSpace(bucketName))
                throw new Exception("Worklog S3 bucket configuration missing.");

            if (string.IsNullOrWhiteSpace(folder))
                throw new Exception("Worklog S3 folder configuration missing.");

            var extension = Path.GetExtension(image.FileName).ToLowerInvariant();
            var fileName = $"{Guid.NewGuid()}{extension}";
            var key = $"{folder.TrimEnd('/')}/{fileName}";

            using var stream = image.OpenReadStream();

            await _s3.PutObjectAsync(new PutObjectRequest
            {
                BucketName = bucketName,
                Key = key,
                InputStream = stream,
                ContentType = string.IsNullOrWhiteSpace(image.ContentType)
                    ? "application/octet-stream"
                    : image.ContentType
            });

            return key;
        }

    }

}
