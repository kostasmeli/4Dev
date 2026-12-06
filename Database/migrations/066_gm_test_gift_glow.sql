-- 066: GM/testing-only glow for the 065 gift gear. USER-REQUESTED CUSTOM content, NOT Gameforge baseline content.
-- Follows 065_gm_test_gift_catalog.sql (never edited once applied).
--  1. TQUESTITEMCHART.bGradeEffect = 10 for the 065 templates (dwID 50001..50118) with bLevel >= 17
--     (MinGradeEffectLevel, MapService.Craft.cs:46) whose item is not a cloak (bKind 19 never glows): the +24
--     gear and +24 necklaces (93 templates = 85 gear + 8 necklaces). Rings, earrings (+0) and the cloak stay 0.
--     Mails already delivered before this migration keep their old item (no glow).
--  2. New tool-only gift 3010: Formula of Transformation (item 7663, bKind 83 glow-change scroll; each use
--     rolls a random glow 1-39) x200, to reroll the glow.
--  3. Reseeds IDENT_CURRENT(TCMGIFTCHART) to the highest wGiftID below 2000. Inserting 065/066 rows with
--     IDENTITY_INSERT bumps the identity counter to the highest explicit ID; this keeps new identity-assigned
--     gifts (Happy console "new gift") in the normal range on fresh installs as well as live.
USE [TGame_gsp];
GO
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET IDENTITY_INSERT dbo.TCMGIFTCHART OFF; -- defensive: a failed hand run can leave it ON for the session
BEGIN TRANSACTION;
DECLARE @lock int;
EXEC @lock=sys.sp_getapplock @Resource=N'4Dev.QuestTemplateImport',@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=15000;
IF @lock<0 THROW 51066,'GM gift glow lock unavailable',1;
IF EXISTS(SELECT 1 FROM dbo.TCharacterSaveQueue WITH(UPDLOCK,HOLDLOCK)) THROW 51066,'Pending character snapshots must drain',1;

-- Targeted 065 templates.
IF (SELECT COUNT(*) FROM dbo.TQUESTITEMCHART WHERE dwID BETWEEN 50001 AND 50118)<>118
 THROW 51066,'The 065 GM gift templates are missing; apply 065 first',1;
DROP TABLE IF EXISTS #tgt;
CREATE TABLE #tgt(dwID int PRIMARY KEY);
INSERT #tgt SELECT q.dwID FROM dbo.TQUESTITEMCHART q JOIN dbo.TITEMCHART i ON i.wItemID=q.wItemID
 WHERE q.dwID BETWEEN 50001 AND 50118 AND q.bLevel>=17 AND i.bKind<>19;
IF (SELECT COUNT(*) FROM #tgt)<>93 THROW 51066,'Expected 93 glow targets (85 gear + 8 necklaces)',1;
IF EXISTS(SELECT 1 FROM dbo.TQUESTITEMCHART q JOIN #tgt t ON t.dwID=q.dwID WHERE q.bGradeEffect NOT IN(0,10))
 THROW 51066,'A GM gift template has a grade effect other than 0 or 10',1;
UPDATE q SET bGradeEffect=10 FROM dbo.TQUESTITEMCHART q JOIN #tgt t ON t.dwID=q.dwID WHERE q.bGradeEffect<>10;
DECLARE @nq int=@@ROWCOUNT;
IF (SELECT COUNT(*) FROM dbo.TQUESTITEMCHART q JOIN #tgt t ON t.dwID=q.dwID WHERE q.bGradeEffect=10)<>93
 OR EXISTS(SELECT 1 FROM dbo.TQUESTITEMCHART WHERE dwID BETWEEN 50001 AND 50118 AND bGradeEffect<>0 AND dwID NOT IN(SELECT dwID FROM #tgt))
 THROW 51066,'GM gift glow postcondition differs',1;

-- Gift 3010.
IF NOT EXISTS(SELECT 1 FROM dbo.TITEMCHART WHERE wItemID=7663 AND bKind=83 AND bStack>=200)
 THROW 51066,'Formula of Transformation (7663) is missing or its stack size is below 200',1;
IF EXISTS(SELECT 1 FROM dbo.TCMGIFTCHART WHERE wGiftID=3010 AND NOT(bGiftType=1 AND dwValue=7663 AND bCount=200
   AND bTakeType=0 AND bMaxTakeCount=0 AND bLevel=0 AND bToolOnly=1 AND wErrGiftID=0))
 THROW 51066,'TCMGIFTCHART 3010 holds a row that differs from the GM gift',1;
SET IDENTITY_INSERT dbo.TCMGIFTCHART ON;
INSERT dbo.TCMGIFTCHART(wGiftID,bGiftType,dwValue,bCount,bTakeType,bMaxTakeCount,bLevel,bToolOnly,wErrGiftID,szTitle,szMsg)
SELECT 3010,1,7663,200,0,0,0,1,0,'GM: Formula of Transformation','GM test item'
WHERE NOT EXISTS(SELECT 1 FROM dbo.TCMGIFTCHART WHERE wGiftID=3010);
DECLARE @ng int=@@ROWCOUNT;
SET IDENTITY_INSERT dbo.TCMGIFTCHART OFF;

-- Identity back to the highest wGiftID below 2000 (DBCC CHECKIDENT is allowed inside a transaction).
DECLARE @max int=ISNULL((SELECT MAX(wGiftID) FROM dbo.TCMGIFTCHART WHERE wGiftID<2000),0);
DBCC CHECKIDENT('dbo.TCMGIFTCHART',RESEED,@max) WITH NO_INFOMSGS;
IF CONVERT(int,IDENT_CURRENT('dbo.TCMGIFTCHART'))<>@max THROW 51066,'TCMGIFTCHART identity reseed failed',1;
PRINT CONCAT('066: updated ',@nq,' TQUESTITEMCHART rows, inserted ',@ng,' TCMGIFTCHART rows, identity ',@max);
COMMIT TRANSACTION;
GO
