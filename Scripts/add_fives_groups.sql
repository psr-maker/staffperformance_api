-- WorkPulse 5S schema (MySQL / AWS RDS)
-- Run once. Department 5S = AVG of group points (not a stored column).

-- 1) Groups
CREATE TABLE IF NOT EXISTS FiveSGroups (
  Id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
  Department VARCHAR(255) NOT NULL,
  Name VARCHAR(255) NOT NULL,
  CreatedAt DATETIME(6) NOT NULL,
  IsActive TINYINT(1) NOT NULL DEFAULT 1,
  INDEX IX_FiveSGroups_Department (Department),
  INDEX IX_FiveSGroups_IsActive (IsActive)
);

-- 2) Group members
CREATE TABLE IF NOT EXISTS FiveSGroupMembers (
  Id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
  GroupId INT NOT NULL,
  UserId INT NOT NULL,
  INDEX IX_FiveSGroupMembers_GroupId (GroupId),
  INDEX IX_FiveSGroupMembers_UserId (UserId)
);

-- 3) FiveSPoints — create if missing (proper shape)
CREATE TABLE IF NOT EXISTS FiveSPoints (
  Id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
  Department VARCHAR(255) NOT NULL,
  Year INT NOT NULL,
  Month INT NOT NULL,
  Week INT NOT NULL DEFAULT 0,
  GroupId INT NULL,
  Points DECIMAL(10,2) NOT NULL DEFAULT 0,
  INDEX IX_FiveSPoints_Dept (Department),
  INDEX IX_FiveSPoints_YearMonth (Year, Month),
  INDEX IX_FiveSPoints_GroupId (GroupId)
);

-- Ensure GroupId exists on older FiveSPoints tables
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
  'SELECT ''GroupId already exists'' AS info'
);

PREPARE stmt FROM @sql;
EXECUTE stmt;
DEALLOCATE PREPARE stmt;
