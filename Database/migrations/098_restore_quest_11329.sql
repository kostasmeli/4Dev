-- Approved functional reconstruction completing slice G (issue #18).
-- Restores quest 11329 (collect 20x item 9558) plus its type-7 completion helper and
-- three type-4 routing-drop helpers. The helpers' trigger kinds are the publisher
-- objective's three linked monsters (3568/3569/3570, all spawned by migration 081);
-- the bijection to helper ids is arbitrary but functionally irrelevant (identical
-- terms/conditions). Prob-20 copied from the 699/700 precedent; no HaveNoItem gate
-- (x20 objective, post-092 policy). Header/terms/rewards are pinned-client values
-- cross-checked against publisher data (giver 26677, EXP/gold agree).
-- Frozen evidence: Gameforge/regional-chain-sliceG-20261215.json (excluded list amended).
USE [TGame_gsp];
GO
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @lock int;
EXEC @lock=sys.sp_getapplock @Resource=N'4Dev.QuestTemplateImport',@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=15000;
IF @lock<0 THROW 51098,'Quest 11329 import lock unavailable',1;
IF EXISTS(SELECT 1 FROM dbo.TCharacterSaveQueue WITH(UPDLOCK,HOLDLOCK)) THROW 51098,'Pending character snapshots must drain',1;
IF (SELECT COUNT(*) FROM dbo.TQUESTCHART WITH(UPDLOCK,HOLDLOCK) WHERE dwQuestID=11327 AND bType=8)<>1
 OR (SELECT COUNT(*) FROM dbo.TNPCCHART WITH(UPDLOCK,HOLDLOCK) WHERE wID=26677 AND wMapID=0)<>1
 THROW 51098,'Quest 11329 parent or NPC baseline differs',1;
IF (SELECT COUNT(DISTINCT m.wKind) FROM dbo.TMAPMONCHART mm JOIN dbo.TMONSTERCHART m ON m.wID=mm.wMonID WHERE m.wKind IN(3568,3569,3570))<>3
 THROW 51098,'Quest 11329 source kind spawn baseline differs',1;
DECLARE @newQuest TABLE(dwQuestID int,dwParentID int,bType tinyint,bForceRun tinyint,bTriggerType tinyint,dwTriggerID int,bCountMax int,bLevel tinyint,bMain tinyint,bConditionCheck tinyint);
INSERT @newQuest(dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck) VALUES
(11329,11327,8,0,3,26677,1,127,1,0),
(11330,11329,7,0,3,26677,0,1,0,0),
(11333,11329,4,0,5,3568,0,1,0,0),
(11334,11329,4,0,5,3569,0,1,0,0),
(11335,11329,4,0,5,3570,0,1,0,0);
DECLARE @newTerm TABLE(dwID int,dwQuestID int,bTermType tinyint,dwTermID int,bCount int);
INSERT @newTerm(dwID,dwQuestID,bTermType,dwTermID,bCount) VALUES
(31896,11329,2,9558,20),
(31897,11330,1,11329,0),
(31898,11333,5,9558,1),
(31899,11334,5,9558,1),
(31900,11335,5,9558,1);
DECLARE @newCond TABLE(dwID int,dwQuestID int,bConditionType tinyint,dwConditionID int,bCount int);
INSERT @newCond(dwID,dwQuestID,bConditionType,dwConditionID,bCount) VALUES
(9969,11329,1,127,0),
(9970,11333,12,20,0),
(9971,11333,3,11329,0),
(9972,11334,12,20,0),
(9973,11334,3,11329,0),
(9974,11335,12,20,0),
(9975,11335,3,11329,0);
DECLARE @newRew TABLE(dwID int,dwQuestID int,bRewardType tinyint,dwRewardID int,bTakeMethod tinyint,bTakeData int,bCount int,dwQuestMob int,dwQuestTime int,dwQuestPathMob int,dwTicketID int,bSendQ tinyint);
INSERT @newRew(dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ) VALUES
(6511,11329,1,53947,1,0,0,0,0,0,0,0),
(6512,11329,6,428215,1,0,0,0,0,0,0,0),
(6513,11329,9,4971,1,0,0,0,0,0,0,0);
DECLARE @applied bit=CASE WHEN NOT EXISTS(SELECT dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck FROM @newQuest EXCEPT SELECT dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck FROM dbo.TQUESTCHART WHERE dwQuestID IN(11329,11330,11333,11334,11335)) AND NOT EXISTS(SELECT dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck FROM dbo.TQUESTCHART WHERE dwQuestID IN(11329,11330,11333,11334,11335) EXCEPT SELECT dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck FROM @newQuest) AND NOT EXISTS(SELECT dwID,dwQuestID,bTermType,dwTermID,bCount FROM @newTerm EXCEPT SELECT dwID,dwQuestID,bTermType,dwTermID,bCount FROM dbo.TQUESTTERMCHART WHERE dwQuestID IN(11329,11330,11333,11334,11335)) AND NOT EXISTS(SELECT dwID,dwQuestID,bTermType,dwTermID,bCount FROM dbo.TQUESTTERMCHART WHERE dwQuestID IN(11329,11330,11333,11334,11335) EXCEPT SELECT dwID,dwQuestID,bTermType,dwTermID,bCount FROM @newTerm) AND NOT EXISTS(SELECT dwID,dwQuestID,bConditionType,dwConditionID,bCount FROM @newCond EXCEPT SELECT dwID,dwQuestID,bConditionType,dwConditionID,bCount FROM dbo.TQCONDITIONCHART WHERE dwQuestID IN(11329,11330,11333,11334,11335)) AND NOT EXISTS(SELECT dwID,dwQuestID,bConditionType,dwConditionID,bCount FROM dbo.TQCONDITIONCHART WHERE dwQuestID IN(11329,11330,11333,11334,11335) EXCEPT SELECT dwID,dwQuestID,bConditionType,dwConditionID,bCount FROM @newCond) AND NOT EXISTS(SELECT dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ FROM @newRew EXCEPT SELECT dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ FROM dbo.TQREWARDCHART WHERE dwQuestID IN(11329,11330,11333,11334,11335)) AND NOT EXISTS(SELECT dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ FROM dbo.TQREWARDCHART WHERE dwQuestID IN(11329,11330,11333,11334,11335) EXCEPT SELECT dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ FROM @newRew) THEN 1 ELSE 0 END;
DECLARE @pristine bit=CASE WHEN NOT EXISTS(SELECT 1 FROM dbo.TQUESTCHART WITH(UPDLOCK,HOLDLOCK) WHERE dwQuestID IN(11329,11330,11333,11334,11335))
 AND NOT EXISTS(SELECT 1 FROM dbo.TQUESTTERMCHART WITH(UPDLOCK,HOLDLOCK) WHERE dwQuestID IN(11329,11330,11333,11334,11335) OR dwID BETWEEN 31896 AND 31900)
 AND NOT EXISTS(SELECT 1 FROM dbo.TQCONDITIONCHART WITH(UPDLOCK,HOLDLOCK) WHERE dwQuestID IN(11329,11330,11333,11334,11335) OR dwID BETWEEN 9969 AND 9975)
 AND NOT EXISTS(SELECT 1 FROM dbo.TQREWARDCHART WITH(UPDLOCK,HOLDLOCK) WHERE dwQuestID IN(11329,11330,11333,11334,11335) OR dwID BETWEEN 6511 AND 6513)
 THEN 1 ELSE 0 END;
IF @applied=0 AND @pristine=0 THROW 51098,'Quest 11329 baseline differs',1;
IF @applied=0 AND (EXISTS(SELECT 1 FROM dbo.TQUESTTABLE WITH(UPDLOCK,HOLDLOCK) WHERE dwQuestID IN(11329,11330,11333,11334,11335))
 OR EXISTS(SELECT 1 FROM dbo.TQUESTTERMTABLE WITH(UPDLOCK,HOLDLOCK) WHERE dwQuestID IN(11329,11330,11333,11334,11335)))
 THROW 51098,'Saved quest progress already references quest 11329',1;
IF @pristine=1
BEGIN
INSERT dbo.TQUESTCHART(dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck) SELECT dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck FROM @newQuest;
INSERT dbo.TQUESTTERMCHART(dwID,dwQuestID,bTermType,dwTermID,bCount) SELECT dwID,dwQuestID,bTermType,dwTermID,bCount FROM @newTerm;
INSERT dbo.TQCONDITIONCHART(dwID,dwQuestID,bConditionType,dwConditionID,bCount) SELECT dwID,dwQuestID,bConditionType,dwConditionID,bCount FROM @newCond;
INSERT dbo.TQREWARDCHART(dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ) SELECT dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ FROM @newRew;
END
IF EXISTS(SELECT dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck FROM @newQuest EXCEPT SELECT dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck FROM dbo.TQUESTCHART WHERE dwQuestID IN(11329,11330,11333,11334,11335)) OR EXISTS(SELECT dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck FROM dbo.TQUESTCHART WHERE dwQuestID IN(11329,11330,11333,11334,11335) EXCEPT SELECT dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck FROM @newQuest) OR EXISTS(SELECT dwID,dwQuestID,bTermType,dwTermID,bCount FROM @newTerm EXCEPT SELECT dwID,dwQuestID,bTermType,dwTermID,bCount FROM dbo.TQUESTTERMCHART WHERE dwQuestID IN(11329,11330,11333,11334,11335)) OR EXISTS(SELECT dwID,dwQuestID,bTermType,dwTermID,bCount FROM dbo.TQUESTTERMCHART WHERE dwQuestID IN(11329,11330,11333,11334,11335) EXCEPT SELECT dwID,dwQuestID,bTermType,dwTermID,bCount FROM @newTerm) OR EXISTS(SELECT dwID,dwQuestID,bConditionType,dwConditionID,bCount FROM @newCond EXCEPT SELECT dwID,dwQuestID,bConditionType,dwConditionID,bCount FROM dbo.TQCONDITIONCHART WHERE dwQuestID IN(11329,11330,11333,11334,11335)) OR EXISTS(SELECT dwID,dwQuestID,bConditionType,dwConditionID,bCount FROM dbo.TQCONDITIONCHART WHERE dwQuestID IN(11329,11330,11333,11334,11335) EXCEPT SELECT dwID,dwQuestID,bConditionType,dwConditionID,bCount FROM @newCond) OR EXISTS(SELECT dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ FROM @newRew EXCEPT SELECT dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ FROM dbo.TQREWARDCHART WHERE dwQuestID IN(11329,11330,11333,11334,11335)) OR EXISTS(SELECT dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ FROM dbo.TQREWARDCHART WHERE dwQuestID IN(11329,11330,11333,11334,11335) EXCEPT SELECT dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ FROM @newRew) THROW 51098,'Quest 11329 postcondition differs',1;
COMMIT TRANSACTION;
GO
SELECT (SELECT COUNT(*) FROM dbo.TQUESTCHART WHERE dwQuestID IN(11329,11330,11333,11334,11335)) AS NewQuestRows,
 (SELECT COUNT(*) FROM dbo.TQUESTTERMCHART WHERE dwQuestID IN(11329,11330,11333,11334,11335)) AS NewTermRows,
 (SELECT COUNT(*) FROM dbo.TQCONDITIONCHART WHERE dwQuestID IN(11329,11330,11333,11334,11335)) AS NewCondRows,
 (SELECT COUNT(*) FROM dbo.TQREWARDCHART WHERE dwQuestID IN(11329,11330,11333,11334,11335)) AS NewRewRows;
GO
