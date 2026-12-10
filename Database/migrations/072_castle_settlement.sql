-- Durable castle-war settlement (issues #73, #78).
-- TSaveCastleOccupy is neither transactional nor re-runnable (each call moves dateWarTime a week on), so the Map now
-- journals one settlement per war end under a GUID minted at that moment. The Map then runs the occupation proc, the
-- winners' reward letters (TSavePost + attachments) and the settlement's completion mark in ONE transaction, keyed by the
-- GUID: a replay after a crash or a lost connection returns the stored outcome and never runs the proc twice.
-- Also stored: which snapshotted winners still owe their stat exp (always added to the stored character by SQL, in the same
-- transaction that marks it applied; a winner in the game gets it in memory as well) and whether the World has echoed the
-- result (a Map restart resends the pending ones). A settlement whose replay can never succeed is parked (QuarantinedAt).
-- Schema only; no data changes, no procedure changes.
USE [TGame_gsp];
GO
SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF OBJECT_ID(N'dbo.TCastleSettlement', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.TCastleSettlement(
        SettlementId uniqueidentifier NOT NULL CONSTRAINT PK_TCastleSettlement PRIMARY KEY,
        Castle smallint NOT NULL,
        Type tinyint NOT NULL,
        Guild int NOT NULL,
        LoseGuild int NOT NULL,
        Payload nvarchar(max) NOT NULL,          -- JSON: the reward letters, frozen at war end
        Ret int NULL,                            -- TSaveCastleOccupy's result; NULL until the occupation was applied
        Country tinyint NULL,
        CreatedAt datetime2 NOT NULL CONSTRAINT DF_TCastleSettlement_CreatedAt DEFAULT SYSUTCDATETIME(),
        AppliedAt datetime2 NULL,
        WorldAckedAt datetime2 NULL,
        QuarantinedAt datetime2 NULL,            -- parked by the Map: its replay can never succeed (see the migrations README)
        LastError nvarchar(max) NULL
    );
END;
IF OBJECT_ID(N'dbo.TCastleSettlementStatExp', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.TCastleSettlementStatExp(
        SettlementId uniqueidentifier NOT NULL CONSTRAINT FK_TCastleSettlementStatExp FOREIGN KEY REFERENCES dbo.TCastleSettlement(SettlementId),
        CharId int NOT NULL,
        Inc int NOT NULL,
        AppliedAt datetime2 NULL,
        CONSTRAINT PK_TCastleSettlementStatExp PRIMARY KEY(SettlementId, CharId)
    );
END;
COMMIT;
GO
