-- Durable guild stat exp for a castle settlement (issue #92).
-- The World paid the capturing guild's stat exp once per settlement id (#73) but remembered the ids in memory only, so a
-- World restart between applying a result and the Map's echo paid again on the resend. This table records the id; the
-- procedure writes the marker and the guild's new stats in ONE transaction, so a replay of the id is a no-op and a failed
-- write leaves neither. Forts, missions and the Sky Garden have no settlement id and are not covered.
-- Idempotent (IF NOT EXISTS, CREATE OR ALTER). Does not touch 015's TSaveGuildStats.
USE [TGame_gsp];
GO
IF OBJECT_ID(N'dbo.TCastleStatExpSettlement', N'U') IS NULL
    CREATE TABLE dbo.TCastleStatExpSettlement(
        SettlementId uniqueidentifier NOT NULL CONSTRAINT PK_TCastleStatExpSettlement PRIMARY KEY,
        GuildId int NOT NULL,
        AppliedAt datetime2 NOT NULL CONSTRAINT DF_TCastleStatExpSettlement_AppliedAt DEFAULT SYSUTCDATETIME()
    );
GO
CREATE OR ALTER PROCEDURE dbo.TSaveCastleStatExp
    @SettlementId uniqueidentifier, @dwGuildID int, @bSkillPoint tinyint, @bLevel tinyint, @dwExp int,
    @bApplied bit OUTPUT
AS
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF EXISTS (SELECT 1 FROM dbo.TCastleStatExpSettlement WITH (UPDLOCK, HOLDLOCK) WHERE SettlementId = @SettlementId)
    SET @bApplied = 0;
ELSE
BEGIN
    INSERT dbo.TCastleStatExpSettlement(SettlementId, GuildId) VALUES (@SettlementId, @dwGuildID);
    EXEC dbo.TSaveGuildStats @dwGuildID, @bSkillPoint, @bLevel, @dwExp;
    SET @bApplied = 1;
END;
COMMIT;
GO
