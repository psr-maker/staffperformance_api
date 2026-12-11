-- Opt-in main task + subtasks (MySQL / AWS RDS)
-- Run manually. App code does not CREATE/ALTER tables.

ALTER TABLE Tasks
  ADD COLUMN AllowSubtasks TINYINT(1) NOT NULL DEFAULT 0,
  ADD COLUMN ParentTaskCode VARCHAR(10) NULL;

CREATE INDEX IX_Tasks_ParentTaskCode ON Tasks (ParentTaskCode);
