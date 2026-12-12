-- Percent performance type (MySQL / AWS RDS)
-- Run manually. App code does not CREATE/ALTER tables.
-- Existing rows keep NULL / 'Default', so old tasks and goals are unchanged.

ALTER TABLE Tasks
  ADD COLUMN TargetPercent DECIMAL(8,2) NULL,
  ADD COLUMN PercentDirection VARCHAR(10) NULL,
  ADD COLUMN AchievedPercent DECIMAL(8,2) NULL;

ALTER TABLE Goal
  ADD COLUMN PerformanceType VARCHAR(20) NOT NULL DEFAULT 'Default',
  ADD COLUMN TargetPercent DECIMAL(8,2) NULL,
  ADD COLUMN PercentDirection VARCHAR(10) NULL,
  ADD COLUMN AchievedPercent DECIMAL(8,2) NULL;
