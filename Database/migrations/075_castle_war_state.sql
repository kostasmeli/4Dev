-- Castle war resume (issue #74).
-- A castle war interrupted by a Map restart resumes with its score and remaining time. The Map snapshots each running war here
-- (one row per castle, replaced as the war goes on): the power of both sides, the kill points, the war's records, the sides and the
-- opened gates as JSON in Payload, and the absolute end time (EndUnix, Unix seconds: the Map's own clock restarts at 0).
-- WarId is the id the war's settlement (TCastleSettlement.SettlementId, migration 072) will carry; the Map deletes the row in the
-- same transaction that journals the settlement, and never writes a snapshot for a war that already has a settlement.
-- Schema only; no data changes, no procedure changes.
USE [TGame_gsp];
GO
SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF OBJECT_ID(N'dbo.TCastleWar', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.TCastleWar(
        Castle smallint NOT NULL CONSTRAINT PK_TCastleWar PRIMARY KEY,
        WarId uniqueidentifier NOT NULL,
        EndUnix bigint NOT NULL,
        Payload nvarchar(max) NOT NULL,
        UpdatedAt datetime2 NOT NULL CONSTRAINT DF_TCastleWar_UpdatedAt DEFAULT SYSUTCDATETIME()
    );
END;
COMMIT;
GO
