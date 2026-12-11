-- Run once on AWS RDS (MySQL) for WorkPulse 5S groups.
-- Required for /api/Manager/fives-groups and /api/Manager/fiveSpoints.
-- Department 5S score = average of each group's points for that month.

CREATE TABLE IF NOT EXISTS FiveSGroups (
  Id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
  Department VARCHAR(255) NOT NULL,
  Name VARCHAR(255) NOT NULL,
  CreatedAt DATETIME(6) NOT NULL,
  IsActive TINYINT(1) NOT NULL DEFAULT 1,
  INDEX IX_FiveSGroups_Department (Department),
  INDEX IX_FiveSGroups_IsActive (IsActive)
);

CREATE TABLE IF NOT EXISTS FiveSGroupMembers (
  Id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
  GroupId INT NOT NULL,
  UserId INT NOT NULL,
  INDEX IX_FiveSGroupMembers_GroupId (GroupId),
  INDEX IX_FiveSGroupMembers_UserId (UserId)
);

-- Add GroupId to FiveSPoints if missing (needed to save group scores).
SET @col_exists := (
  SELECT COUNT(*)
  FROM INFORMATION_SCHEMA.COLUMNS
  WHERE TABLE_SCHEMA = DATABASE()
    AND TABLE_NAME = 'FiveSPoints'
    AND COLUMN_NAME = 'GroupId'
);

SET @sql := IF(
  @col_exists = 0,
  'ALTER TABLE FiveSPoints ADD COLUMN GroupId INT NULL',
  'SELECT ''GroupId already exists'''
);

PREPARE stmt FROM @sql;
EXECUTE stmt;
DEALLOCATE PREPARE stmt;
