-- NPC 22273 (Braise): SQL position differs from the pinned original client placement.
-- Completion assignments to Braise already match the reference (migration 050);
-- only this deferred placement repair changes. Source: Tcd/TNPC00000403.tcd;
-- SHA-256: db9e52f776a5928b1416ccca13436d523e1e1ef135b0512a75dd63a0920f0309
-- (December 2026 pin; the file is unchanged from the October 2026 pin).
-- Frozen evidence: Gameforge/quest-turn-in-npcs-20261215.json.
-- Only fPosX/fPosY/fPosZ change; identity, map, country, stock and quests are retained.
USE [TGame_gsp];
GO
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @lock int;
EXEC @lock = sys.sp_getapplock @Resource = N'4Dev.QuestTemplateImport', @LockMode = 'Exclusive',
     @LockOwner = 'Transaction', @LockTimeout = 15000;
IF @lock < 0 THROW 51079, 'Braise placement lock unavailable', 1;
IF EXISTS (SELECT 1 FROM dbo.TCharacterSaveQueue WITH (UPDLOCK, HOLDLOCK))
    THROW 51079, 'Pending character snapshots must drain', 1;

DECLARE @BeforeX varbinary(8) = 0x40AC83B851EB851F, @BeforeY varbinary(8) = 0x40558B851EB851EC,
        @BeforeZ varbinary(8) = 0x40B095A3D70A3D71;
DECLARE @AfterX varbinary(8) = CONVERT(varbinary(8), CAST(3285.68994140625 AS float)),
        @AfterY varbinary(8) = CONVERT(varbinary(8), CAST(94.87000274658203125 AS float)),
        @AfterZ varbinary(8) = CONVERT(varbinary(8), CAST(4609.72998046875 AS float));

IF (SELECT COUNT(*) FROM dbo.TNPCCHART WITH (UPDLOCK, HOLDLOCK)
    WHERE wID = 22273 AND szName = N'Braise' AND NC_szName2 = N'Historian'
      AND bType = 0 AND dwClass = 255 AND bCountryID = 0 AND wLocalID = 0
      AND bCondition = 0 AND bDiscountRate = 0 AND bAddProb = 0 AND wItemID = 0
      AND wMapID = 0 AND szLocal = ''
      AND ((CONVERT(varbinary(8), fPosX) = @BeforeX AND CONVERT(varbinary(8), fPosY) = @BeforeY
            AND CONVERT(varbinary(8), fPosZ) = @BeforeZ)
        OR (CONVERT(varbinary(8), fPosX) = @AfterX AND CONVERT(varbinary(8), fPosY) = @AfterY
            AND CONVERT(varbinary(8), fPosZ) = @AfterZ))) <> 1
    THROW 51079, 'Braise NPC identity or placement baseline differs', 1;

UPDATE dbo.TNPCCHART
SET fPosX = 3285.68994140625, fPosY = 94.87000274658203125, fPosZ = 4609.72998046875
WHERE wID = 22273
  AND CONVERT(varbinary(8), fPosX) = @BeforeX
  AND CONVERT(varbinary(8), fPosY) = @BeforeY
  AND CONVERT(varbinary(8), fPosZ) = @BeforeZ;

IF (SELECT COUNT(*) FROM dbo.TNPCCHART
    WHERE wID = 22273
      AND CONVERT(varbinary(8), fPosX) = @AfterX AND CONVERT(varbinary(8), fPosY) = @AfterY
      AND CONVERT(varbinary(8), fPosZ) = @AfterZ) <> 1
    THROW 51079, 'Braise placement postcondition differs', 1;

COMMIT TRANSACTION;
GO
