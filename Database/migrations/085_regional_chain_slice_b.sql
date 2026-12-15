-- Approved functional reconstruction, slice B of issue #18 (pattern: migration 063).
-- Restores two regional chains (11251>11253>11255 and 11344>11346>11351>11352) plus their
-- type-7 completion helpers, and restores quest 11349's client parent (11346), severed to
-- 0 in slice A. Headers/terms/rewards are pinned-client values cross-checked against
-- publisher data; eligibility conditions follow the 063 reconstructed rule.
-- Frozen evidence: Gameforge/regional-chain-sliceB-20261215.json.
USE [TGame_gsp];
GO
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @lock int;
EXEC @lock=sys.sp_getapplock @Resource=N'4Dev.QuestTemplateImport',@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=15000;
IF @lock<0 THROW 51085,'Regional chain import lock unavailable',1;
IF EXISTS(SELECT 1 FROM dbo.TCharacterSaveQueue WITH(UPDLOCK,HOLDLOCK)) THROW 51085,'Pending character snapshots must drain',1;
IF (SELECT COUNT(*) FROM dbo.TQUESTCHART WITH(UPDLOCK,HOLDLOCK) WHERE dwQuestID IN(11249,11342))<>2
 OR (SELECT COUNT(*) FROM dbo.TNPCCHART WITH(UPDLOCK,HOLDLOCK) WHERE wID IN(26656,26658,26676,26678,26682))<>5
 THROW 51085,'Regional chain parent or NPC baseline differs',1;
IF (SELECT COUNT(DISTINCT m.wKind) FROM dbo.TMAPMONCHART mm JOIN dbo.TMONSTERCHART m ON m.wID=mm.wMonID WHERE m.wKind IN(3542,3549,3572,3573,3575))<>5
 THROW 51085,'Regional chain hunt kind spawn baseline differs',1;
DECLARE @newQuest TABLE(dwQuestID int,dwParentID int,bType tinyint,bForceRun tinyint,bTriggerType tinyint,dwTriggerID int,bCountMax int,bLevel tinyint,bMain tinyint,bConditionCheck tinyint);
INSERT @newQuest(dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck) VALUES
(11251,11249,8,0,3,26658,1,109,1,0),
(11252,11251,7,0,3,26658,0,1,0,0),
(11253,11251,8,0,3,26658,1,109,2,0),
(11254,11253,7,0,3,26658,0,1,0,0),
(11255,11253,8,0,3,26658,1,110,1,0),
(11256,11255,7,0,3,26656,0,1,0,0),
(11344,11342,8,0,3,26678,1,130,1,0),
(11345,11344,7,0,3,26682,0,1,0,0),
(11346,11344,8,0,3,26682,1,130,1,0),
(11347,11346,7,0,3,26682,0,1,0,0),
(11351,11346,8,0,3,26682,1,131,2,0),
(11348,11351,7,0,3,26682,0,1,0,0),
(11352,11351,8,0,3,26682,1,131,1,0),
(11353,11352,7,0,3,26676,0,1,0,0);
DECLARE @newTerm TABLE(dwID int,dwQuestID int,bTermType tinyint,dwTermID int,bCount int);
INSERT @newTerm(dwID,dwQuestID,bTermType,dwTermID,bCount) VALUES
(31693,11251,3,3549,1),
(31694,11252,1,11251,0),
(31695,11253,3,3542,1),
(31696,11254,1,11253,0),
(31697,11255,1,11255,0),
(31698,11256,1,11255,0),
(31699,11344,1,11344,0),
(31700,11345,1,11344,0),
(31701,11346,3,3573,30),
(31702,11346,3,3572,30),
(31703,11347,1,11346,0),
(31704,11351,3,3575,1),
(31705,11348,1,11351,0),
(31706,11352,1,11352,0),
(31707,11353,1,11352,0);
DECLARE @newCond TABLE(dwID int,dwQuestID int,bConditionType tinyint,dwConditionID int,bCount int);
INSERT @newCond(dwID,dwQuestID,bConditionType,dwConditionID,bCount) VALUES
(9810,11251,1,109,0),
(9811,11253,1,109,0),
(9812,11255,1,110,0),
(9813,11344,1,130,0),
(9814,11346,1,130,0),
(9815,11351,1,131,0),
(9816,11352,1,131,0);
DECLARE @newRew TABLE(dwID int,dwQuestID int,bRewardType tinyint,dwRewardID int,bTakeMethod tinyint,bTakeData int,bCount int,dwQuestMob int,dwQuestTime int,dwQuestPathMob int,dwTicketID int,bSendQ tinyint);
INSERT @newRew(dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ) VALUES
(6295,11251,1,48586,1,0,0,0,0,0,0,0),
(6296,11251,6,264046,1,0,0,0,0,0,0,0),
(6297,11251,9,4845,1,0,0,0,0,0,0,0),
(6298,11253,1,65701,1,0,0,0,0,0,0,0),
(6299,11253,6,356803,1,0,0,0,0,0,0,0),
(6300,11253,9,8118,1,0,0,0,0,0,0,0),
(6301,11255,1,42883,1,0,0,0,0,0,0,0),
(6302,11255,6,276851,1,0,0,0,0,0,0,0),
(6303,11255,9,3037,1,0,0,0,0,0,0,0),
(6304,11344,1,43453,1,0,0,0,0,0,0,0),
(6305,11344,6,341723,1,0,0,0,0,0,0,0),
(6306,11344,9,2246,1,0,0,0,0,0,0,0),
(6307,11346,1,63878,1,0,0,0,0,0,0,0),
(6308,11346,6,502940,1,0,0,0,0,0,0,0),
(6309,11346,9,6232,1,0,0,0,0,0,0,0),
(6310,11351,1,85589,1,0,0,0,0,0,0,0),
(6311,11351,6,673047,1,0,0,0,0,0,0,0),
(6312,11351,9,10383,1,0,0,0,0,0,0,0),
(6313,11352,1,33313,1,0,0,0,0,0,0,0),
(6314,11352,6,261642,1,0,0,0,0,0,0,0),
(6315,11352,9,364,1,0,0,0,0,0,0,0);
DECLARE @applied bit=CASE WHEN NOT EXISTS(SELECT dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck FROM @newQuest EXCEPT SELECT dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck FROM dbo.TQUESTCHART WHERE dwQuestID IN(11251,11252,11253,11254,11255,11256,11344,11345,11346,11347,11348,11351,11352,11353)) AND NOT EXISTS(SELECT dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck FROM dbo.TQUESTCHART WHERE dwQuestID IN(11251,11252,11253,11254,11255,11256,11344,11345,11346,11347,11348,11351,11352,11353) EXCEPT SELECT dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck FROM @newQuest) AND NOT EXISTS(SELECT dwID,dwQuestID,bTermType,dwTermID,bCount FROM @newTerm EXCEPT SELECT dwID,dwQuestID,bTermType,dwTermID,bCount FROM dbo.TQUESTTERMCHART WHERE dwQuestID IN(11251,11252,11253,11254,11255,11256,11344,11345,11346,11347,11348,11351,11352,11353)) AND NOT EXISTS(SELECT dwID,dwQuestID,bTermType,dwTermID,bCount FROM dbo.TQUESTTERMCHART WHERE dwQuestID IN(11251,11252,11253,11254,11255,11256,11344,11345,11346,11347,11348,11351,11352,11353) EXCEPT SELECT dwID,dwQuestID,bTermType,dwTermID,bCount FROM @newTerm) AND NOT EXISTS(SELECT dwID,dwQuestID,bConditionType,dwConditionID,bCount FROM @newCond EXCEPT SELECT dwID,dwQuestID,bConditionType,dwConditionID,bCount FROM dbo.TQCONDITIONCHART WHERE dwQuestID IN(11251,11252,11253,11254,11255,11256,11344,11345,11346,11347,11348,11351,11352,11353)) AND NOT EXISTS(SELECT dwID,dwQuestID,bConditionType,dwConditionID,bCount FROM dbo.TQCONDITIONCHART WHERE dwQuestID IN(11251,11252,11253,11254,11255,11256,11344,11345,11346,11347,11348,11351,11352,11353) EXCEPT SELECT dwID,dwQuestID,bConditionType,dwConditionID,bCount FROM @newCond) AND NOT EXISTS(SELECT dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ FROM @newRew EXCEPT SELECT dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ FROM dbo.TQREWARDCHART WHERE dwQuestID IN(11251,11252,11253,11254,11255,11256,11344,11345,11346,11347,11348,11351,11352,11353)) AND NOT EXISTS(SELECT dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ FROM dbo.TQREWARDCHART WHERE dwQuestID IN(11251,11252,11253,11254,11255,11256,11344,11345,11346,11347,11348,11351,11352,11353) EXCEPT SELECT dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ FROM @newRew) THEN 1 ELSE 0 END;
DECLARE @pristine bit=CASE WHEN NOT EXISTS(SELECT 1 FROM dbo.TQUESTCHART WITH(UPDLOCK,HOLDLOCK) WHERE dwQuestID IN(11251,11252,11253,11254,11255,11256,11344,11345,11346,11347,11348,11351,11352,11353))
 AND NOT EXISTS(SELECT 1 FROM dbo.TQUESTTERMCHART WITH(UPDLOCK,HOLDLOCK) WHERE dwQuestID IN(11251,11252,11253,11254,11255,11256,11344,11345,11346,11347,11348,11351,11352,11353) OR dwID BETWEEN 31693 AND 31707)
 AND NOT EXISTS(SELECT 1 FROM dbo.TQCONDITIONCHART WITH(UPDLOCK,HOLDLOCK) WHERE dwQuestID IN(11251,11252,11253,11254,11255,11256,11344,11345,11346,11347,11348,11351,11352,11353) OR dwID BETWEEN 9810 AND 9816)
 AND NOT EXISTS(SELECT 1 FROM dbo.TQREWARDCHART WITH(UPDLOCK,HOLDLOCK) WHERE dwQuestID IN(11251,11252,11253,11254,11255,11256,11344,11345,11346,11347,11348,11351,11352,11353) OR dwID BETWEEN 6295 AND 6315)
 THEN 1 ELSE 0 END;
IF @applied=0 AND @pristine=0 THROW 51085,'Regional chain baseline differs',1;
IF @applied=0 AND EXISTS(SELECT 1 FROM dbo.TQUESTTABLE WITH(UPDLOCK,HOLDLOCK) WHERE dwQuestID IN(11251,11252,11253,11254,11255,11256,11344,11345,11346,11347,11348,11351,11352,11353))
 THROW 51085,'Saved quest progress already references regional slice B',1;
IF @pristine=1
BEGIN
INSERT dbo.TQUESTCHART(dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck) SELECT dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck FROM @newQuest;
INSERT dbo.TQUESTTERMCHART(dwID,dwQuestID,bTermType,dwTermID,bCount) SELECT dwID,dwQuestID,bTermType,dwTermID,bCount FROM @newTerm;
INSERT dbo.TQCONDITIONCHART(dwID,dwQuestID,bConditionType,dwConditionID,bCount) SELECT dwID,dwQuestID,bConditionType,dwConditionID,bCount FROM @newCond;
INSERT dbo.TQREWARDCHART(dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ) SELECT dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ FROM @newRew;
END
UPDATE dbo.TQUESTCHART SET dwParentID=11346 WHERE dwQuestID=11349 AND dwParentID=0;
IF EXISTS(SELECT dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck FROM @newQuest EXCEPT SELECT dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck FROM dbo.TQUESTCHART WHERE dwQuestID IN(11251,11252,11253,11254,11255,11256,11344,11345,11346,11347,11348,11351,11352,11353)) OR EXISTS(SELECT dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck FROM dbo.TQUESTCHART WHERE dwQuestID IN(11251,11252,11253,11254,11255,11256,11344,11345,11346,11347,11348,11351,11352,11353) EXCEPT SELECT dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck FROM @newQuest) OR EXISTS(SELECT dwID,dwQuestID,bTermType,dwTermID,bCount FROM @newTerm EXCEPT SELECT dwID,dwQuestID,bTermType,dwTermID,bCount FROM dbo.TQUESTTERMCHART WHERE dwQuestID IN(11251,11252,11253,11254,11255,11256,11344,11345,11346,11347,11348,11351,11352,11353)) OR EXISTS(SELECT dwID,dwQuestID,bTermType,dwTermID,bCount FROM dbo.TQUESTTERMCHART WHERE dwQuestID IN(11251,11252,11253,11254,11255,11256,11344,11345,11346,11347,11348,11351,11352,11353) EXCEPT SELECT dwID,dwQuestID,bTermType,dwTermID,bCount FROM @newTerm) OR EXISTS(SELECT dwID,dwQuestID,bConditionType,dwConditionID,bCount FROM @newCond EXCEPT SELECT dwID,dwQuestID,bConditionType,dwConditionID,bCount FROM dbo.TQCONDITIONCHART WHERE dwQuestID IN(11251,11252,11253,11254,11255,11256,11344,11345,11346,11347,11348,11351,11352,11353)) OR EXISTS(SELECT dwID,dwQuestID,bConditionType,dwConditionID,bCount FROM dbo.TQCONDITIONCHART WHERE dwQuestID IN(11251,11252,11253,11254,11255,11256,11344,11345,11346,11347,11348,11351,11352,11353) EXCEPT SELECT dwID,dwQuestID,bConditionType,dwConditionID,bCount FROM @newCond) OR EXISTS(SELECT dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ FROM @newRew EXCEPT SELECT dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ FROM dbo.TQREWARDCHART WHERE dwQuestID IN(11251,11252,11253,11254,11255,11256,11344,11345,11346,11347,11348,11351,11352,11353)) OR EXISTS(SELECT dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ FROM dbo.TQREWARDCHART WHERE dwQuestID IN(11251,11252,11253,11254,11255,11256,11344,11345,11346,11347,11348,11351,11352,11353) EXCEPT SELECT dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ FROM @newRew)
 OR EXISTS(SELECT 1 FROM dbo.TQUESTCHART WHERE dwQuestID=11349 AND dwParentID<>11346)
 THROW 51085,'Regional chain postcondition differs',1;
COMMIT TRANSACTION;
GO
SELECT (SELECT COUNT(*) FROM dbo.TQUESTCHART WHERE dwQuestID IN(11251,11252,11253,11254,11255,11256,11344,11345,11346,11347,11348,11351,11352,11353)) AS NewQuestRows,
 (SELECT COUNT(*) FROM dbo.TQUESTTERMCHART WHERE dwQuestID IN(11251,11252,11253,11254,11255,11256,11344,11345,11346,11347,11348,11351,11352,11353)) AS NewTermRows,
 (SELECT COUNT(*) FROM dbo.TQCONDITIONCHART WHERE dwQuestID IN(11251,11252,11253,11254,11255,11256,11344,11345,11346,11347,11348,11351,11352,11353)) AS NewCondRows,
 (SELECT COUNT(*) FROM dbo.TQREWARDCHART WHERE dwQuestID IN(11251,11252,11253,11254,11255,11256,11344,11345,11346,11347,11348,11351,11352,11353)) AS NewRewRows,
 (SELECT dwParentID FROM dbo.TQUESTCHART WHERE dwQuestID=11349) AS Quest11349Parent;
GO
