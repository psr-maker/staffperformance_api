using Microsoft.EntityFrameworkCore;
using staff_work_tracking.Data;

namespace StaffWork_Track.Services
{
    public static class ServiceComplaintStore
    {
        public static async Task EnsureTable(AppDbContext context)
        {
            await context.Database.ExecuteSqlRawAsync(@"
CREATE TABLE IF NOT EXISTS ServiceComplaints (
    Id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    ItemName VARCHAR(200) NOT NULL,
    Year INT NOT NULL,
    Month INT NOT NULL,
    ComplaintCount INT NOT NULL,
    SalesCount INT NOT NULL,
    CreatedByUserId INT NOT NULL,
    UpdatedAt DATETIME NOT NULL,
    UNIQUE KEY UX_ServiceComplaints_Item_Year_Month (ItemName, Year, Month)
);");
            await context.Database.ExecuteSqlRawAsync(@"
CREATE TABLE IF NOT EXISTS ServiceItems (
    Id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    ItemName VARCHAR(200) NOT NULL,
    CreatedByUserId INT NOT NULL,
    CreatedAt DATETIME NOT NULL,
    UNIQUE KEY UX_ServiceItems_ItemName (ItemName)
);");
        }

        public static bool IsServiceDepartment(string? department)
        {
            if (string.IsNullOrWhiteSpace(department)) return false;
            var key = department.Trim().ToLowerInvariant();
            if (key.EndsWith(" department"))
                key = key[..^" department".Length].Trim();
            return key == "service";
        }
    }
}
