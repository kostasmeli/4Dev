-- Fix for migration 093 (review-major): delete-item helpers 11644/11645 were restored
-- with triggerType 1 (ExecQuest on parent accept), where their type-3 siblings GIVE
-- item 9898 on the same accept - the delete then fires immediately on the just-given
-- parchment (order-dependent). Live precedents with a give+delete sibling pair use
-- trigger 9 (on parent completion: 7104 under 6907, 4910 under 4843). This migration
-- switches both helpers to trigger 9; terms/conditions unchanged.
USE [TGame_gsp];
GO
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @lock int;
EXEC @lock=sys.sp_getapplock @Resource=N'4Dev.QuestTemplateImport',@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=15000;
IF @lock<0 THROW 51096,'Delete-item trigger fix lock unavailable',1;
IF EXISTS(SELECT 1 FROM dbo.TCharacterSaveQueue WITH(UPDLOCK,HOLDLOCK)) THROW 51096,'Pending character snapshots must drain',1;
IF (SELECT COUNT(*) FROM dbo.TQUESTCHART WITH(UPDLOCK,HOLDLOCK) WHERE (dwQuestID=11644 AND dwParentID=11307 AND dwTriggerID=11307)
 OR (dwQuestID=11645 AND dwParentID=11317 AND dwTriggerID=11317))<>2
 THROW 51096,'Delete-item helper identity baseline differs',1;
IF (SELECT COUNT(*) FROM dbo.TQUESTCHART WITH(UPDLOCK,HOLDLOCK) WHERE dwQuestID IN(11644,11645) AND bType=16 AND bTriggerType IN(1,9))<>2
 THROW 51096,'Delete-item helper type baseline differs',1;
UPDATE dbo.TQUESTCHART SET bTriggerType=9 WHERE dwQuestID IN(11644,11645) AND bTriggerType=1;
IF (SELECT COUNT(*) FROM dbo.TQUESTCHART WHERE dwQuestID IN(11644,11645) AND bType=16 AND bTriggerType=9)<>2
 THROW 51096,'Delete-item trigger postcondition differs',1;
COMMIT TRANSACTION;
GO
SELECT dwQuestID,bTriggerType,dwTriggerID FROM dbo.TQUESTCHART WHERE dwQuestID IN(11644,11645) ORDER BY dwQuestID;
GO
