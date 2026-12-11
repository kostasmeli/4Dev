-- Character save fence (issue #16, phase 1: one map server per channel).
-- Each Map server has its own durable save queue (TCharacterSaveQueue, one OwnerKey per server). A character moving to a server of
-- another channel is read back from SQL by the new server; while the old server still has a save of that character queued, the row
-- is stale. The Map writes one fence row per affected character in the same batch as every queue append (the snapshot, both sides
-- of an exchange, direct item changes, a mail or auction operation); the row is deleted with its queue entry (ON DELETE CASCADE) when
-- the entry is applied. A server about to load a character refuses while a row of ANOTHER owner fences it.
-- Schema only; no data changes, no procedure changes. Apply it before the Map image, which writes the fence.
USE [TGame_gsp];
GO
SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF OBJECT_ID(N'dbo.TCharacterSaveQueue', N'U') IS NULL
    THROW 51077, 'Migration 043 (the character save queue) must be applied first', 1;
IF OBJECT_ID(N'dbo.TCharacterSaveFence', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.TCharacterSaveFence
    (
        Sequence bigint NOT NULL
            CONSTRAINT FK_TCharacterSaveFence_Queue REFERENCES dbo.TCharacterSaveQueue(Sequence) ON DELETE CASCADE,
        OwnerKey nvarchar(200) COLLATE Latin1_General_100_BIN2 NOT NULL,
        CharId int NOT NULL,
        CONSTRAINT PK_TCharacterSaveFence PRIMARY KEY (Sequence, CharId)
    );
    CREATE INDEX IX_TCharacterSaveFence_Char ON dbo.TCharacterSaveFence(CharId, OwnerKey);
END;
IF COL_LENGTH(N'dbo.TCharacterSaveFence', N'Sequence') IS NULL
    OR COL_LENGTH(N'dbo.TCharacterSaveFence', N'OwnerKey') IS NULL
    OR COL_LENGTH(N'dbo.TCharacterSaveFence', N'CharId') IS NULL
    THROW 51077, 'Unexpected character save fence schema', 1;
COMMIT;
GO
