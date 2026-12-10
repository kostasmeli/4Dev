-- Fort, mission and sky garden war resume (issue #106, after #74 / migration 075).
-- A fort, mission or sky garden war interrupted by a Map restart resumes like a castle war: the Map snapshots it into TCastleWar
-- (migration 075; the table is keyed by territory id, so it already holds any territory's war, the name is kept because an applied
-- table is never renamed). A castle's settlement journal row (TCastleSettlement, 072) is what stops a late snapshot from reviving a
-- settled war; the other territory types have no journal, so this table plays that part: the Map inserts the war's id here in the same
-- transaction that runs the territory's occupation proc (TSaveLocalOccupy / TSaveMissionOccupy / TSaveSkyGardenOccupy) and deletes the
-- war's TCastleWar row, and a snapshot whose war id is here is a no-op. The proc's result (Ret, Country, Guild) is kept with the id, so the retry
-- of a result that committed with its answer lost gets the same answer back instead of running the proc again. Rows older than 7 days are removed
-- by the same insert.
-- Schema only; no data changes, no procedure changes.
USE [TGame_gsp];
GO
SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF OBJECT_ID(N'dbo.TTerritoryWarSettled', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.TTerritoryWarSettled(
        WarId uniqueidentifier NOT NULL CONSTRAINT PK_TTerritoryWarSettled PRIMARY KEY,
        Territory smallint NOT NULL,
        Ret int NULL,
        Country tinyint NULL,
        Guild int NULL,
        SettledAt datetime2 NOT NULL CONSTRAINT DF_TTerritoryWarSettled_SettledAt DEFAULT SYSUTCDATETIME()
    );
END;
COMMIT;
GO
