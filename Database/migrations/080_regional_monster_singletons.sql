-- Regional singleton monsters 3538/3557: publisher detail and catalogue agree on exact
-- level/HP (3538: 107/13654; 3557: 120/9146), and the pinned client names match.
-- Evidence: Gameforge/combined-evidence/joined.json (monster:3538, monster:3557) and
-- Gameforge/monster-conflicts-20261215.json. Same pattern as migration 037: clone the
-- monster's own attribute family row, set only the evidenced level/HP, retain every
-- other (still unverified) combat field, and repoint the monster chart level.
-- 3538 references attr 32617 (sole referrer) whose only row is level 80; the chart
-- level 90 has no attribute pair. 3557 references attr 32611 (level-90 row) at chart
-- level 83, which also has no pair. Range-only conflicts (3527, 3546, 3547) and the
-- HP-range singletons (3595, 3597) are deliberately not touched here.
USE [TGame_gsp];
GO
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @lock int;
EXEC @lock = sys.sp_getapplock @Resource = N'4Dev.QuestTemplateImport', @LockMode = 'Exclusive',
     @LockOwner = 'Transaction', @LockTimeout = 15000;
IF @lock < 0 THROW 51080, 'Regional monster import lock unavailable', 1;
IF EXISTS (SELECT 1 FROM dbo.TCharacterSaveQueue WITH (UPDLOCK, HOLDLOCK))
    THROW 51080, 'Pending character snapshots must drain', 1;

-- 3538: source attr (32617,80) -> target (32617,107), dwMaxHP 13654.
DECLARE @Src3538 TABLE (wID smallint, bLevel tinyint, wAP smallint, wLAP smallint, dwAtkSpeed int,
    wAL smallint, wDL smallint, bCriticalPP tinyint, dwMaxHP int, bHPRecover tinyint, wMAP smallint,
    bCriticalMP smallint, dwMaxMP int, bMPRecover tinyint, wDP smallint, wMDP smallint,
    wMinWAP smallint, wMaxWAP smallint, wWDP smallint, wMAL smallint, wMDL smallint);
INSERT INTO @Src3538 VALUES
    (32617, 80, 250, 250, 0, 57, 57, 15, 3000000, 255, 900, 15, 15428, 255, 150, 150, 150, 100, 100, 200, 124);
DECLARE @Tgt3538 TABLE (wID smallint, bLevel tinyint, wAP smallint, wLAP smallint, dwAtkSpeed int,
    wAL smallint, wDL smallint, bCriticalPP tinyint, dwMaxHP int, bHPRecover tinyint, wMAP smallint,
    bCriticalMP smallint, dwMaxMP int, bMPRecover tinyint, wDP smallint, wMDP smallint,
    wMinWAP smallint, wMaxWAP smallint, wWDP smallint, wMAL smallint, wMDL smallint);
INSERT INTO @Tgt3538 SELECT * FROM @Src3538;
UPDATE @Tgt3538 SET bLevel = 107, dwMaxHP = 13654;

IF (SELECT COUNT(*) FROM dbo.TMONSTERCHART WITH (UPDLOCK, HOLDLOCK)
    WHERE wID = 3538 AND szName2 = N'Guardian' AND wKind = 3538 AND wMonAttr = 32617
      AND wExp = 0 AND wSkill1 = 1598 AND wSkill2 = 700 AND wSkill3 = 0 AND wSkill4 = 0
      AND bLevel IN (90, 107)) <> 1
    THROW 51080, 'Monster 3538 identity differs', 1;
IF EXISTS (SELECT * FROM dbo.TMONATTRCHART WITH (UPDLOCK, HOLDLOCK) WHERE wID = 32617 AND bLevel = 80
           EXCEPT SELECT * FROM @Src3538)
   OR EXISTS (SELECT * FROM @Src3538
              EXCEPT SELECT * FROM dbo.TMONATTRCHART WHERE wID = 32617 AND bLevel = 80)
    THROW 51080, 'Monster 3538 source attribute (32617,80) differs', 1;
IF EXISTS (SELECT * FROM dbo.TMONATTRCHART WHERE wID = 32617 AND bLevel = 107
           EXCEPT SELECT * FROM @Tgt3538)
    THROW 51080, 'Monster 3538 target attribute (32617,107) differs', 1;
INSERT INTO dbo.TMONATTRCHART (wID, bLevel, wAP, wLAP, dwAtkSpeed, wAL, wDL, bCriticalPP, dwMaxHP,
    bHPRecover, wMAP, bCriticalMP, dwMaxMP, bMPRecover, wDP, wMDP, wMinWAP, wMaxWAP, wWDP, wMAL, wMDL)
SELECT wID, 107, wAP, wLAP, dwAtkSpeed, wAL, wDL, bCriticalPP, 13654, bHPRecover, wMAP, bCriticalMP,
    dwMaxMP, bMPRecover, wDP, wMDP, wMinWAP, wMaxWAP, wWDP, wMAL, wMDL
FROM dbo.TMONATTRCHART
WHERE wID = 32617 AND bLevel = 80
  AND NOT EXISTS (SELECT 1 FROM dbo.TMONATTRCHART WHERE wID = 32617 AND bLevel = 107);
UPDATE dbo.TMONSTERCHART SET bLevel = 107 WHERE wID = 3538 AND bLevel = 90;
IF (SELECT COUNT(*) FROM dbo.TMONSTERCHART WHERE wID = 3538 AND bLevel = 107) <> 1
   OR EXISTS (SELECT * FROM @Tgt3538 EXCEPT SELECT * FROM dbo.TMONATTRCHART WHERE wID = 32617 AND bLevel = 107)
    THROW 51080, 'Monster 3538 postcondition differs', 1;

-- 3557: source attr (32611,90) -> target (32611,120), dwMaxHP 9146. Only 3557 is repointed.
DECLARE @Src3557 TABLE (wID smallint, bLevel tinyint, wAP smallint, wLAP smallint, dwAtkSpeed int,
    wAL smallint, wDL smallint, bCriticalPP tinyint, dwMaxHP int, bHPRecover tinyint, wMAP smallint,
    bCriticalMP smallint, dwMaxMP int, bMPRecover tinyint, wDP smallint, wMDP smallint,
    wMinWAP smallint, wMaxWAP smallint, wWDP smallint, wMAL smallint, wMDL smallint);
INSERT INTO @Src3557 VALUES
    (32611, 90, 900, 900, 0, 600, 200, 15, 10000000, 255, 900, 15, 15428, 255, 900, 900, 450, 250, 100, 249, 124);
DECLARE @Tgt3557 TABLE (wID smallint, bLevel tinyint, wAP smallint, wLAP smallint, dwAtkSpeed int,
    wAL smallint, wDL smallint, bCriticalPP tinyint, dwMaxHP int, bHPRecover tinyint, wMAP smallint,
    bCriticalMP smallint, dwMaxMP int, bMPRecover tinyint, wDP smallint, wMDP smallint,
    wMinWAP smallint, wMaxWAP smallint, wWDP smallint, wMAL smallint, wMDL smallint);
INSERT INTO @Tgt3557 SELECT * FROM @Src3557;
UPDATE @Tgt3557 SET bLevel = 120, dwMaxHP = 9146;

IF (SELECT COUNT(*) FROM dbo.TMONSTERCHART WITH (UPDLOCK, HOLDLOCK)
    WHERE wID = 3557 AND szName2 = N'Crimson Devilwing' AND wKind = 3557 AND wMonAttr = 32611
      AND wExp = 0 AND wSkill1 = 700 AND wSkill2 = 0 AND wSkill3 = 0 AND wSkill4 = 0
      AND bLevel IN (83, 120)) <> 1
    THROW 51080, 'Monster 3557 identity differs', 1;
IF EXISTS (SELECT * FROM dbo.TMONATTRCHART WITH (UPDLOCK, HOLDLOCK) WHERE wID = 32611 AND bLevel = 90
           EXCEPT SELECT * FROM @Src3557)
   OR EXISTS (SELECT * FROM @Src3557
              EXCEPT SELECT * FROM dbo.TMONATTRCHART WHERE wID = 32611 AND bLevel = 90)
    THROW 51080, 'Monster 3557 source attribute (32611,90) differs', 1;
IF EXISTS (SELECT * FROM dbo.TMONATTRCHART WHERE wID = 32611 AND bLevel = 120
           EXCEPT SELECT * FROM @Tgt3557)
    THROW 51080, 'Monster 3557 target attribute (32611,120) differs', 1;
INSERT INTO dbo.TMONATTRCHART (wID, bLevel, wAP, wLAP, dwAtkSpeed, wAL, wDL, bCriticalPP, dwMaxHP,
    bHPRecover, wMAP, bCriticalMP, dwMaxMP, bMPRecover, wDP, wMDP, wMinWAP, wMaxWAP, wWDP, wMAL, wMDL)
SELECT wID, 120, wAP, wLAP, dwAtkSpeed, wAL, wDL, bCriticalPP, 9146, bHPRecover, wMAP, bCriticalMP,
    dwMaxMP, bMPRecover, wDP, wMDP, wMinWAP, wMaxWAP, wWDP, wMAL, wMDL
FROM dbo.TMONATTRCHART
WHERE wID = 32611 AND bLevel = 90
  AND NOT EXISTS (SELECT 1 FROM dbo.TMONATTRCHART WHERE wID = 32611 AND bLevel = 120);
UPDATE dbo.TMONSTERCHART SET bLevel = 120 WHERE wID = 3557 AND bLevel = 83;
IF (SELECT COUNT(*) FROM dbo.TMONSTERCHART WHERE wID = 3557 AND bLevel = 120) <> 1
   OR EXISTS (SELECT * FROM @Tgt3557 EXCEPT SELECT * FROM dbo.TMONATTRCHART WHERE wID = 32611 AND bLevel = 120)
    THROW 51080, 'Monster 3557 postcondition differs', 1;

COMMIT TRANSACTION;
GO
