-- Cash shop operations (issue #64): the Map journals them in its SQL save queue (version 6, no character snapshot) and applies each
-- once behind the TPostOperation receipt. Kind 9 SendBack mails a cash cabinet item the player could not receive (the row moves into
-- the letter in one transaction); kind 10 CashBonus runs TGainCashBonus and its receipt in one transaction and returns the used-up
-- item by letter only when the proc refuses. Only the Kind check changes; schema only, no data changes.
-- Drain the Map save queue before deploying the Map image that writes these records.
USE [TGame_gsp];
GO
SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF OBJECT_ID(N'dbo.TPostOperation', N'U') IS NULL
    THROW 51074, 'TPostOperation is missing: apply migration 070 first', 1;
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_TPostOperation_Kind'
           AND parent_object_id = OBJECT_ID(N'dbo.TPostOperation') AND definition NOT LIKE N'%10%')
    ALTER TABLE dbo.TPostOperation DROP CONSTRAINT CK_TPostOperation_Kind;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_TPostOperation_Kind'
               AND parent_object_id = OBJECT_ID(N'dbo.TPostOperation'))
    ALTER TABLE dbo.TPostOperation WITH CHECK ADD CONSTRAINT CK_TPostOperation_Kind CHECK (Kind IN (1, 2, 3, 4, 5, 6, 7, 8, 9, 10));
COMMIT;
GO
