-- Run once on MySQL / RDS for WorkPulse 5S groups.

CREATE TABLE IF NOT EXISTS FiveSGroups (
  Id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
  Department VARCHAR(255) NOT NULL,
  Name VARCHAR(255) NOT NULL,
  CreatedAt DATETIME(6) NOT NULL,
  IsActive TINYINT(1) NOT NULL DEFAULT 1
);

CREATE TABLE IF NOT EXISTS FiveSGroupMembers (
  Id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
  GroupId INT NOT NULL,
  UserId INT NOT NULL,
  INDEX IX_FiveSGroupMembers_GroupId (GroupId),
  INDEX IX_FiveSGroupMembers_UserId (UserId)
);

-- Skip this line if GroupId already exists on FiveSPoints.
ALTER TABLE FiveSPoints ADD COLUMN GroupId INT NULL;
