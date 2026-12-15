-- Fix for migration 094 (review-critical): quest 11292's giver was set to NPC 26666
-- from the client navigation npc_id, but every other source says 26673: the publisher
-- giver_id, the navigation point's own coordinates (exactly 26673's position; 26666
-- stands elsewhere as 11298's turn-in), and the accept dialogue speaker (the Wounded
-- expedition member = 26673's title). Talking to 26673 offered nothing for 11292.
-- This migration repoints the trigger to 26673. Evidence amendment:
-- Gameforge/regional-chain-sliceH-20261215.json (corrections_099).
USE [TGame_gsp];
GO
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @lock int;
EXEC @lock=sys.sp_getapplock @Resource=N'4Dev.QuestTemplateImport',@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=15000;
IF @lock<0 THROW 51099,'Giver fix lock unavailable',1;
IF EXISTS(SELECT 1 FROM dbo.TCharacterSaveQueue WITH(UPDLOCK,HOLDLOCK)) THROW 51099,'Pending character snapshots must drain',1;
IF (SELECT COUNT(*) FROM dbo.TQUESTCHART WITH(UPDLOCK,HOLDLOCK) WHERE dwQuestID=11292 AND bType=8 AND bTriggerType=3)<>1
 THROW 51099,'Quest 11292 identity baseline differs',1;
IF (SELECT COUNT(*) FROM dbo.TNPCCHART WITH(UPDLOCK,HOLDLOCK) WHERE wID=26673 AND wMapID=0)<>1
 THROW 51099,'Giver NPC 26673 baseline differs',1;
IF NOT EXISTS(SELECT 1 FROM dbo.TQUESTCHART WHERE dwQuestID=11292 AND dwTriggerID IN(26666,26673))
 THROW 51099,'Quest 11292 trigger baseline differs',1;
UPDATE dbo.TQUESTCHART SET dwTriggerID=26673 WHERE dwQuestID=11292 AND dwTriggerID=26666;
IF (SELECT COUNT(*) FROM dbo.TQUESTCHART WHERE dwQuestID=11292 AND bTriggerType=3 AND dwTriggerID=26673)<>1
 THROW 51099,'Giver fix postcondition differs',1;
COMMIT TRANSACTION;
GO
SELECT dwQuestID,bTriggerType,dwTriggerID FROM dbo.TQUESTCHART WHERE dwQuestID=11292;
GO
