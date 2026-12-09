-- Durable auction operations (issue #13): register, bid, buy, cancel and end are journaled in the Map's SQL save queue
-- (version 5 with the character snapshot, version 6 without) and applied once behind a TPostOperation receipt, the table
-- migration 070 made for player mail. An auction receipt stores the procedure's outcome and the letters written as JSON
-- in Outcome, so a replay answers from the receipt without running anything; the Kind check admits the auction kinds
-- (4 register, 5 bid, 6 buy direct, 7 cancel, 8 end). Schema only; no data changes.
-- Drain the Map save queue before deploying the Map image that writes these records.
USE [TGame_gsp];
GO
SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF OBJECT_ID(N'dbo.TPostOperation', N'U') IS NULL
    THROW 51071, 'TPostOperation is missing: apply migration 070 first', 1;
IF COL_LENGTH(N'dbo.TPostOperation', N'Outcome') IS NULL
    ALTER TABLE dbo.TPostOperation ADD Outcome nvarchar(max) NULL;
COMMIT;
GO
SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_TPostOperation_Kind'
           AND parent_object_id = OBJECT_ID(N'dbo.TPostOperation') AND definition NOT LIKE N'%8%')
    ALTER TABLE dbo.TPostOperation DROP CONSTRAINT CK_TPostOperation_Kind;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_TPostOperation_Kind'
               AND parent_object_id = OBJECT_ID(N'dbo.TPostOperation'))
    ALTER TABLE dbo.TPostOperation WITH CHECK ADD CONSTRAINT CK_TPostOperation_Kind CHECK (Kind IN (1, 2, 3, 4, 5, 6, 7, 8));
COMMIT;
GO
