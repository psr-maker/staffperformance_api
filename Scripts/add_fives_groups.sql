-- WorkPulse 5S schema (MySQL / AWS RDS)
-- Department 5S = AVG of group points (not stored).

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

-- Proper FiveSPoints (no Week column)
CREATE TABLE IF NOT EXISTS FiveSPoints (
  Id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
  Department VARCHAR(255) NOT NULL,
  Year INT NOT NULL,
  Month INT NOT NULL,
  GroupId INT NULL,
  Points DECIMAL(10,2) NOT NULL DEFAULT 0,
  INDEX IX_FiveSPoints_Dept (Department),
  INDEX IX_FiveSPoints_YearMonth (Year, Month),
  INDEX IX_FiveSPoints_GroupId (GroupId)
);

-- If FiveSPoints already exists without GroupId:
-- ALTER TABLE FiveSPoints ADD COLUMN GroupId INT NULL;

-- If old Week column exists and you want it gone (optional):
-- ALTER TABLE FiveSPoints DROP COLUMN Week;

-- Group details: zone, floor, team, auditor, leader.
-- Run this once on the live database before using the new group form.
ALTER TABLE FiveSGroups
  ADD COLUMN ZoneNo VARCHAR(50) NULL,
  ADD COLUMN Floor VARCHAR(50) NULL,
  ADD COLUMN TeamName VARCHAR(255) NULL,
  ADD COLUMN AuditorId INT NULL,
  ADD COLUMN LeaderId INT NULL;
