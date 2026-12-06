-- 067: remove seven unfinished items from the 065 GM gift catalogue. USER-REQUESTED CUSTOM GM/testing content
-- (like 065/066), NOT Gameforge baseline content. These 065 gifts point at inherited RageZone grade-42 items that
-- have no visual in the client's Game/Tcd/TItem.tcd (all five visual slots 0, or visual 13028 which maps to index 0
-- in TItemVisual.tcd), so the client shows an empty or stale icon and crashes when the item is deleted:
--   22406 Rahu Slaughterer, 23206 Pendatron's Mercy, 23306 Pendatron's Revenge, 23506 Derion's Soul,
--   23606 Pauldron's Protection, 23706 Pauldron's Soul, 23906 Pauldron's Revenge.
-- The twin Rahu Slaughterer 27132 stays. Only the 7 TQUESTITEMCHART templates (50001..50118 range) and their 7 gifts
-- (TCMGIFTCHART bGiftType 2, 2000..2117) are deleted; no replacements, so daggers and wands have no gift afterwards.
-- TITEMCHART rows are NOT touched (not baseline work). Gaps in the 2000.. gift ID range are expected.
-- Already delivered copies are not removed and still have no icon. Evidence: WEB/script/steps/gameData.ts loadGameData() (g.tcd / g.visuals).
-- Afterwards: 111 templates in 50001..50118 and 122 GM gifts in 2000..3010. The identity counter is not touched.
USE [TGame_gsp];
GO
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET IDENTITY_INSERT dbo.TCMGIFTCHART OFF; -- defensive: a failed hand run can leave it ON for the session
BEGIN TRANSACTION;
DECLARE @lock int;
EXEC @lock=sys.sp_getapplock @Resource=N'4Dev.QuestTemplateImport',@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=15000;
IF @lock<0 THROW 51067,'GM gift cleanup lock unavailable',1;
IF EXISTS(SELECT 1 FROM dbo.TCharacterSaveQueue WITH(UPDLOCK,HOLDLOCK)) THROW 51067,'Pending character snapshots must drain',1;
DROP TABLE IF EXISTS #items,#q,#g;
CREATE TABLE #items(wItemID smallint PRIMARY KEY);
INSERT #items VALUES(22406),(23206),(23306),(23506),(23606),(23706),(23906);
CREATE TABLE #q(dwID int PRIMARY KEY);
INSERT #q SELECT dwID FROM dbo.TQUESTITEMCHART WITH(UPDLOCK,HOLDLOCK) WHERE dwID BETWEEN 50001 AND 50118 AND wItemID IN(SELECT wItemID FROM #items);
CREATE TABLE #g(wGiftID smallint PRIMARY KEY);
INSERT #g SELECT wGiftID FROM dbo.TCMGIFTCHART WITH(UPDLOCK,HOLDLOCK) WHERE bGiftType=2 AND dwValue IN(SELECT dwID FROM #q);
-- Either the original state (7 templates, 7 gifts) or already applied (0, 0).
IF NOT((SELECT COUNT(*) FROM #q)=7 AND (SELECT COUNT(*) FROM #g)=7) AND NOT((SELECT COUNT(*) FROM #q)=0 AND (SELECT COUNT(*) FROM #g)=0)
 THROW 51067,'GM gift cleanup targets differ from the expected 7 templates and 7 gifts',1;
IF EXISTS(SELECT 1 FROM dbo.TCMGIFTCHART g JOIN #g x ON x.wGiftID=g.wGiftID WHERE g.bToolOnly<>1 OR g.wGiftID NOT BETWEEN 2000 AND 2117)
 THROW 51067,'A GM gift to remove no longer has the 065 shape',1;
DELETE g FROM dbo.TCMGIFTCHART g JOIN #g x ON x.wGiftID=g.wGiftID;
DECLARE @ng int=@@ROWCOUNT;
DELETE q FROM dbo.TQUESTITEMCHART q JOIN #q x ON x.dwID=q.dwID;
DECLARE @nq int=@@ROWCOUNT;
IF EXISTS(SELECT 1 FROM dbo.TCMGIFTCHART g JOIN dbo.TQUESTITEMCHART q ON g.bGiftType=2 AND q.dwID=g.dwValue WHERE q.wItemID IN(SELECT wItemID FROM #items))
 OR EXISTS(SELECT 1 FROM dbo.TQUESTITEMCHART WHERE dwID BETWEEN 50001 AND 50118 AND wItemID IN(SELECT wItemID FROM #items))
 OR (SELECT COUNT(*) FROM dbo.TQUESTITEMCHART WHERE dwID BETWEEN 50001 AND 50118)<>111
 OR (SELECT COUNT(*) FROM dbo.TCMGIFTCHART WHERE wGiftID BETWEEN 2000 AND 3010)<>122
 THROW 51067,'GM gift cleanup postcondition differs',1;
PRINT CONCAT('067: deleted ',@nq,' TQUESTITEMCHART rows and ',@ng,' TCMGIFTCHART rows');
COMMIT TRANSACTION;
GO
