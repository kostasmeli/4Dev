-- Fix for migration 093 (review-major): quests 11257/11325/11354 were restored with
-- dwParentID 0 although their client parents exist in SQL (11255/11322/11352), because
-- publisher parent_ids are empty for them. The client unknown_prefix fields identify
-- the parents; precedent policy (063/090) links when the parent row exists. This
-- migration sets the three parents; no other fields change.
USE [TGame_gsp];
GO
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @lock int;
EXEC @lock=sys.sp_getapplock @Resource=N'4Dev.QuestTemplateImport',@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=15000;
IF @lock<0 THROW 51097,'Parent link fix lock unavailable',1;
IF EXISTS(SELECT 1 FROM dbo.TCharacterSaveQueue WITH(UPDLOCK,HOLDLOCK)) THROW 51097,'Pending character snapshots must drain',1;
IF (SELECT COUNT(*) FROM dbo.TQUESTCHART WITH(UPDLOCK,HOLDLOCK) WHERE dwQuestID IN(11255,11322,11352) AND bType=8)<>3
 THROW 51097,'Parent quest baseline differs',1;
IF (SELECT COUNT(*) FROM dbo.TQUESTCHART WITH(UPDLOCK,HOLDLOCK) WHERE dwQuestID IN(11257,11325,11354) AND bType=8)<>3
 THROW 51097,'Child quest baseline differs',1;
UPDATE dbo.TQUESTCHART SET dwParentID=11255 WHERE dwQuestID=11257 AND dwParentID=0;
UPDATE dbo.TQUESTCHART SET dwParentID=11322 WHERE dwQuestID=11325 AND dwParentID=0;
UPDATE dbo.TQUESTCHART SET dwParentID=11352 WHERE dwQuestID=11354 AND dwParentID=0;
IF (SELECT COUNT(*) FROM dbo.TQUESTCHART WHERE (dwQuestID=11257 AND dwParentID=11255) OR (dwQuestID=11325 AND dwParentID=11322) OR (dwQuestID=11354 AND dwParentID=11352))<>3
 THROW 51097,'Parent link postcondition differs',1;
COMMIT TRANSACTION;
GO
SELECT dwQuestID,dwParentID FROM dbo.TQUESTCHART WHERE dwQuestID IN(11257,11325,11354) ORDER BY dwQuestID;
GO
