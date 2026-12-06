-- 068: audit log for the GM item grant (Happy -> Control -> World -> Map, docs/development/gm-item-grant.md).
-- Custom GM tooling, NOT Gameforge baseline content. One row per attempt, including every failure; World writes
-- the rows it rejects itself (target not online, no map), Map writes the rest. wItemID and wValue1..6 are int, not
-- smallint, so an out-of-range value from a rejected attempt is logged as sent. dwCharID is 0 when the target was not
-- found. bResult is the GMITEMGRANT result: 0 Success, 1 Target, 2 InvalidItem, 3 InvalidValue, 4 MailFailed, 5 Fail.
-- Idempotent: table and procedure are created only when missing / replaced in place.
USE [TGame_gsp];
GO
IF OBJECT_ID(N'dbo.TGMITEMGRANTLOG', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.TGMITEMGRANTLOG
    (
        dwID         bigint        IDENTITY(1,1) NOT NULL CONSTRAINT PK_TGMITEMGRANTLOG PRIMARY KEY,
        dtTime       datetime      NOT NULL CONSTRAINT DF_TGMITEMGRANTLOG_dtTime DEFAULT (GETDATE()),
        szOperator   nvarchar(64)  NOT NULL,
        dwCharID     int           NOT NULL,
        szTarget     nvarchar(64)  NOT NULL,
        wItemID      int           NOT NULL,
        bCount       tinyint       NOT NULL,
        bLevel       tinyint       NOT NULL,
        bGradeEffect tinyint       NOT NULL,
        bGem         tinyint       NOT NULL,
        bRefine      tinyint       NOT NULL,
        bMagic1 tinyint NOT NULL, bMagic2 tinyint NOT NULL, bMagic3 tinyint NOT NULL,
        bMagic4 tinyint NOT NULL, bMagic5 tinyint NOT NULL, bMagic6 tinyint NOT NULL,
        wValue1 int NOT NULL, wValue2 int NOT NULL, wValue3 int NOT NULL,
        wValue4 int NOT NULL, wValue5 int NOT NULL, wValue6 int NOT NULL,
        bResult      tinyint       NOT NULL
    );
END
GO
CREATE OR ALTER PROCEDURE dbo.TGmItemGrantLogAdd
    @szOperator nvarchar(64), @dwCharID int, @szTarget nvarchar(64), @wItemID int,
    @bCount tinyint, @bLevel tinyint, @bGradeEffect tinyint, @bGem tinyint, @bRefine tinyint,
    @bMagic1 tinyint, @bMagic2 tinyint, @bMagic3 tinyint, @bMagic4 tinyint, @bMagic5 tinyint, @bMagic6 tinyint,
    @wValue1 int, @wValue2 int, @wValue3 int, @wValue4 int, @wValue5 int, @wValue6 int,
    @bResult tinyint
AS
INSERT dbo.TGMITEMGRANTLOG (szOperator, dwCharID, szTarget, wItemID, bCount, bLevel, bGradeEffect, bGem, bRefine,
    bMagic1, bMagic2, bMagic3, bMagic4, bMagic5, bMagic6, wValue1, wValue2, wValue3, wValue4, wValue5, wValue6, bResult)
VALUES (@szOperator, @dwCharID, @szTarget, @wItemID, @bCount, @bLevel, @bGradeEffect, @bGem, @bRefine,
    @bMagic1, @bMagic2, @bMagic3, @bMagic4, @bMagic5, @bMagic6, @wValue1, @wValue2, @wValue3, @wValue4, @wValue5, @wValue6, @bResult);
GO
