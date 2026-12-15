-- Approved functional reconstruction completing the regional missing list (issue #18).
-- Restores quest 11174 (collect 20x item 9746 from kind 3529) plus type-7 completion
-- helper 11175 and type-4 routing-drop helper 11206 (prob-20 precedent, no HaveNoItem
-- gate for the x20 objective). Header/terms/rewards are pinned-client values
-- cross-checked against publisher data; eligibility follows the 063 reconstructed rule.
-- Frozen evidence: Gameforge/regional-last-mission-20261215.json.
USE [TGame_gsp];
GO
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @lock int;
EXEC @lock=sys.sp_getapplock @Resource=N'4Dev.QuestTemplateImport',@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=15000;
IF @lock<0 THROW 51101,'Regional last mission import lock unavailable',1;
IF EXISTS(SELECT 1 FROM dbo.TCharacterSaveQueue WITH(UPDLOCK,HOLDLOCK)) THROW 51101,'Pending character snapshots must drain',1;
IF (SELECT COUNT(*) FROM dbo.TQUESTCHART WITH(UPDLOCK,HOLDLOCK) WHERE dwQuestID=11172 AND bType=8)<>1
 OR (SELECT COUNT(*) FROM dbo.TNPCCHART WITH(UPDLOCK,HOLDLOCK) WHERE wID IN(26655) AND wMapID=0)<>1
 THROW 51101,'Regional last mission parent or NPC baseline differs',1;
IF (SELECT COUNT(DISTINCT m.wKind) FROM dbo.TMAPMONCHART mm JOIN dbo.TMONSTERCHART m ON m.wID=mm.wMonID WHERE m.wKind=3529)<>1
 THROW 51101,'Regional last mission source kind spawn baseline differs',1;
DECLARE @newQuest TABLE(dwQuestID int,dwParentID int,bType tinyint,bForceRun tinyint,bTriggerType tinyint,dwTriggerID int,bCountMax int,bLevel tinyint,bMain tinyint,bConditionCheck tinyint);
INSERT @newQuest(dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck) VALUES
(11174,11172,8,0,3,26655,1,102,1,0),
(11175,11174,7,0,3,26655,0,1,0,0),
(11206,11174,4,0,5,3529,0,1,0,0);
DECLARE @newTerm TABLE(dwID int,dwQuestID int,bTermType tinyint,dwTermID int,bCount int);
INSERT @newTerm(dwID,dwQuestID,bTermType,dwTermID,bCount) VALUES
(31901,11174,2,9746,20),
(31902,11175,1,11174,0),
(31903,11206,5,9746,1);
DECLARE @newCond TABLE(dwID int,dwQuestID int,bConditionType tinyint,dwConditionID int,bCount int);
INSERT @newCond(dwID,dwQuestID,bConditionType,dwConditionID,bCount) VALUES
(9976,11174,1,102,0),
(9977,11206,12,20,0),
(9978,11206,3,11174,0);
DECLARE @newRew TABLE(dwID int,dwQuestID int,bRewardType tinyint,dwRewardID int,bTakeMethod tinyint,bTakeData int,bCount int,dwQuestMob int,dwQuestTime int,dwQuestPathMob int,dwTicketID int,bSendQ tinyint);
INSERT @newRew(dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ) VALUES
(7750,11174,1,49693,1,0,0,0,0,0,0,0),
(7751,11174,6,271585,1,0,0,0,0,0,0,0),
(7752,11174,9,5059,1,0,0,0,0,0,0,0);
DECLARE @applied bit=CASE WHEN NOT EXISTS(SELECT dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck FROM @newQuest EXCEPT SELECT dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck FROM dbo.TQUESTCHART WHERE dwQuestID IN(11174,11175,11206)) AND NOT EXISTS(SELECT dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck FROM dbo.TQUESTCHART WHERE dwQuestID IN(11174,11175,11206) EXCEPT SELECT dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck FROM @newQuest) AND NOT EXISTS(SELECT dwID,dwQuestID,bTermType,dwTermID,bCount FROM @newTerm EXCEPT SELECT dwID,dwQuestID,bTermType,dwTermID,bCount FROM dbo.TQUESTTERMCHART WHERE dwQuestID IN(11174,11175,11206)) AND NOT EXISTS(SELECT dwID,dwQuestID,bTermType,dwTermID,bCount FROM dbo.TQUESTTERMCHART WHERE dwQuestID IN(11174,11175,11206) EXCEPT SELECT dwID,dwQuestID,bTermType,dwTermID,bCount FROM @newTerm) AND NOT EXISTS(SELECT dwID,dwQuestID,bConditionType,dwConditionID,bCount FROM @newCond EXCEPT SELECT dwID,dwQuestID,bConditionType,dwConditionID,bCount FROM dbo.TQCONDITIONCHART WHERE dwQuestID IN(11174,11175,11206)) AND NOT EXISTS(SELECT dwID,dwQuestID,bConditionType,dwConditionID,bCount FROM dbo.TQCONDITIONCHART WHERE dwQuestID IN(11174,11175,11206) EXCEPT SELECT dwID,dwQuestID,bConditionType,dwConditionID,bCount FROM @newCond) AND NOT EXISTS(SELECT dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ FROM @newRew EXCEPT SELECT dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ FROM dbo.TQREWARDCHART WHERE dwQuestID IN(11174,11175,11206)) AND NOT EXISTS(SELECT dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ FROM dbo.TQREWARDCHART WHERE dwQuestID IN(11174,11175,11206) EXCEPT SELECT dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ FROM @newRew) THEN 1 ELSE 0 END;
DECLARE @pristine bit=CASE WHEN NOT EXISTS(SELECT 1 FROM dbo.TQUESTCHART WITH(UPDLOCK,HOLDLOCK) WHERE dwQuestID IN(11174,11175,11206))
 AND NOT EXISTS(SELECT 1 FROM dbo.TQUESTTERMCHART WITH(UPDLOCK,HOLDLOCK) WHERE dwQuestID IN(11174,11175,11206) OR dwID BETWEEN 31901 AND 31903)
 AND NOT EXISTS(SELECT 1 FROM dbo.TQCONDITIONCHART WITH(UPDLOCK,HOLDLOCK) WHERE dwQuestID IN(11174,11175,11206) OR dwID BETWEEN 9976 AND 9978)
 AND NOT EXISTS(SELECT 1 FROM dbo.TQREWARDCHART WITH(UPDLOCK,HOLDLOCK) WHERE dwQuestID IN(11174,11175,11206) OR dwID BETWEEN 7750 AND 7752)
 THEN 1 ELSE 0 END;
IF @applied=0 AND @pristine=0 THROW 51101,'Regional last mission baseline differs',1;
IF @applied=0 AND (EXISTS(SELECT 1 FROM dbo.TQUESTTABLE WITH(UPDLOCK,HOLDLOCK) WHERE dwQuestID IN(11174,11175,11206))
 OR EXISTS(SELECT 1 FROM dbo.TQUESTTERMTABLE WITH(UPDLOCK,HOLDLOCK) WHERE dwQuestID IN(11174,11175,11206)))
 THROW 51101,'Saved quest progress already references quest 11174',1;
IF @pristine=1
BEGIN
INSERT dbo.TQUESTCHART(dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck) SELECT dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck FROM @newQuest;
INSERT dbo.TQUESTTERMCHART(dwID,dwQuestID,bTermType,dwTermID,bCount) SELECT dwID,dwQuestID,bTermType,dwTermID,bCount FROM @newTerm;
INSERT dbo.TQCONDITIONCHART(dwID,dwQuestID,bConditionType,dwConditionID,bCount) SELECT dwID,dwQuestID,bConditionType,dwConditionID,bCount FROM @newCond;
INSERT dbo.TQREWARDCHART(dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ) SELECT dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ FROM @newRew;
END
IF EXISTS(SELECT dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck FROM @newQuest EXCEPT SELECT dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck FROM dbo.TQUESTCHART WHERE dwQuestID IN(11174,11175,11206)) OR EXISTS(SELECT dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck FROM dbo.TQUESTCHART WHERE dwQuestID IN(11174,11175,11206) EXCEPT SELECT dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck FROM @newQuest) OR EXISTS(SELECT dwID,dwQuestID,bTermType,dwTermID,bCount FROM @newTerm EXCEPT SELECT dwID,dwQuestID,bTermType,dwTermID,bCount FROM dbo.TQUESTTERMCHART WHERE dwQuestID IN(11174,11175,11206)) OR EXISTS(SELECT dwID,dwQuestID,bTermType,dwTermID,bCount FROM dbo.TQUESTTERMCHART WHERE dwQuestID IN(11174,11175,11206) EXCEPT SELECT dwID,dwQuestID,bTermType,dwTermID,bCount FROM @newTerm) OR EXISTS(SELECT dwID,dwQuestID,bConditionType,dwConditionID,bCount FROM @newCond EXCEPT SELECT dwID,dwQuestID,bConditionType,dwConditionID,bCount FROM dbo.TQCONDITIONCHART WHERE dwQuestID IN(11174,11175,11206)) OR EXISTS(SELECT dwID,dwQuestID,bConditionType,dwConditionID,bCount FROM dbo.TQCONDITIONCHART WHERE dwQuestID IN(11174,11175,11206) EXCEPT SELECT dwID,dwQuestID,bConditionType,dwConditionID,bCount FROM @newCond) OR EXISTS(SELECT dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ FROM @newRew EXCEPT SELECT dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ FROM dbo.TQREWARDCHART WHERE dwQuestID IN(11174,11175,11206)) OR EXISTS(SELECT dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ FROM dbo.TQREWARDCHART WHERE dwQuestID IN(11174,11175,11206) EXCEPT SELECT dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ FROM @newRew) THROW 51101,'Regional last mission postcondition differs',1;
COMMIT TRANSACTION;
GO
SELECT (SELECT COUNT(*) FROM dbo.TQUESTCHART WHERE dwQuestID IN(11174,11175,11206)) AS NewQuestRows,
 (SELECT COUNT(*) FROM dbo.TQUESTTERMCHART WHERE dwQuestID IN(11174,11175,11206)) AS NewTermRows,
 (SELECT COUNT(*) FROM dbo.TQCONDITIONCHART WHERE dwQuestID IN(11174,11175,11206)) AS NewCondRows,
 (SELECT COUNT(*) FROM dbo.TQREWARDCHART WHERE dwQuestID IN(11174,11175,11206)) AS NewRewRows;
GO
