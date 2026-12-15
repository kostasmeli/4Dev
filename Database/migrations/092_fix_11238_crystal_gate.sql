-- Fix for migration 088 (review-critical): type-4 routing helper 11238 carried a
-- QCT_HAVEITEM-fail condition (type 13, item 9940) copied from quests 699/700, whose
-- parents need only x1. Parent 11236 needs x10 crystals, but cond 13 blocks every drop
-- while one crystal is carried, making the chain uncompletable. Live precedents with
-- multi-count parents never combine cond 13 with count > 1 (they use conds 3+12 only).
-- This migration removes exactly that condition row; prob-20 (cond 12) is retained as
-- copied from 699/700 (expected ~50 kills for 10 crystals at the 4-slot spawn).
-- Evidence amendment: Gameforge/regional-chain-sliceE-20261215.json (fix_092 note).
USE [TGame_gsp];
GO
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @lock int;
EXEC @lock=sys.sp_getapplock @Resource=N'4Dev.QuestTemplateImport',@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=15000;
IF @lock<0 THROW 51092,'Crystal gate fix import lock unavailable',1;
IF EXISTS(SELECT 1 FROM dbo.TCharacterSaveQueue WITH(UPDLOCK,HOLDLOCK)) THROW 51092,'Pending character snapshots must drain',1;
IF (SELECT COUNT(*) FROM dbo.TQUESTCHART WITH(UPDLOCK,HOLDLOCK) WHERE dwQuestID=11238 AND bType=4)<>1
 THROW 51092,'Routing helper 11238 baseline differs',1;
IF (SELECT COUNT(*) FROM dbo.TQCONDITIONCHART WITH(UPDLOCK,HOLDLOCK) WHERE dwQuestID=11238 AND bConditionType=12 AND dwConditionID=20 AND bCount=0)<>1
 OR (SELECT COUNT(*) FROM dbo.TQCONDITIONCHART WITH(UPDLOCK,HOLDLOCK) WHERE dwQuestID=11238 AND bConditionType=3 AND dwConditionID=11236 AND bCount=0)<>1
 THROW 51092,'Routing helper sibling conditions baseline differs',1;
DECLARE @gateRows int=(SELECT COUNT(*) FROM dbo.TQCONDITIONCHART WITH(UPDLOCK,HOLDLOCK) WHERE dwID=9895 AND dwQuestID=11238 AND bConditionType=13 AND dwConditionID=9940 AND bCount=1);
IF @gateRows NOT IN (0,1) THROW 51092,'Crystal gate row baseline differs',1;
IF @gateRows=1 DELETE dbo.TQCONDITIONCHART WHERE dwID=9895 AND dwQuestID=11238 AND bConditionType=13 AND dwConditionID=9940 AND bCount=1;
IF EXISTS(SELECT 1 FROM dbo.TQCONDITIONCHART WHERE dwQuestID=11238 AND bConditionType=13 AND dwConditionID=9940)
 OR (SELECT COUNT(*) FROM dbo.TQCONDITIONCHART WHERE dwQuestID=11238)<>2
 THROW 51092,'Crystal gate postcondition differs',1;
COMMIT TRANSACTION;
GO
SELECT dwID,bConditionType,dwConditionID,bCount FROM dbo.TQCONDITIONCHART WHERE dwQuestID=11238 ORDER BY dwID;
GO
