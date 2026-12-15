-- Approved functional reconstruction, slice D of issue #18 (pattern: migration 063).
-- Restores the 8 spawn-instance (term type 21) pair missions plus their type-7 completion
-- helpers. Term 21 counts kills of the named kind anchored at its spawn (native rule);
-- migration 081's spawns anchor these kinds. Rewards are pinned-client values (publisher
-- pages carry no EXP/gold here); eligibility follows the 063 reconstructed rule.
-- Frozen evidence: Gameforge/regional-spawnid-pairs-20261215.json.
USE [TGame_gsp];
GO
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @lock int;
EXEC @lock=sys.sp_getapplock @Resource=N'4Dev.QuestTemplateImport',@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=15000;
IF @lock<0 THROW 51087,'Regional spawnid-pair import lock unavailable',1;
IF EXISTS(SELECT 1 FROM dbo.TCharacterSaveQueue WITH(UPDLOCK,HOLDLOCK)) THROW 51087,'Pending character snapshots must drain',1;
IF (SELECT COUNT(*) FROM dbo.TNPCCHART WITH(UPDLOCK,HOLDLOCK) WHERE wID IN(26424,26425,26427,26428) AND wMapID=0)<>4
 THROW 51087,'Regional spawnid-pair NPC baseline differs',1;
IF (SELECT COUNT(DISTINCT m.wKind) FROM dbo.TMAPMONCHART mm JOIN dbo.TMONSTERCHART m ON m.wID=mm.wMonID WHERE m.wKind IN(3539,3555,3568,3580))<>4
 THROW 51087,'Regional spawnid-pair spawn baseline differs',1;
DECLARE @newQuest TABLE(dwQuestID int,dwParentID int,bType tinyint,bForceRun tinyint,bTriggerType tinyint,dwTriggerID int,bCountMax int,bLevel tinyint,bMain tinyint,bConditionCheck tinyint);
INSERT @newQuest(dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck) VALUES
(11509,0,8,0,3,26424,1,100,0,0),
(11528,11509,7,0,3,26427,0,1,0,0),
(11523,0,8,0,3,26425,1,100,0,0),
(11545,11523,7,0,3,26428,0,1,0,0),
(11510,0,8,0,3,26424,1,110,0,0),
(11529,11510,7,0,3,26427,0,1,0,0),
(11524,0,8,0,3,26425,1,110,0,0),
(11541,11524,7,0,3,26428,0,1,0,0),
(11511,0,8,0,3,26424,1,120,0,0),
(11547,11511,7,0,3,26427,0,1,0,0),
(11530,0,8,0,3,26425,1,120,0,0),
(11542,11530,7,0,3,26428,0,1,0,0),
(11512,0,8,0,3,26424,1,130,0,0),
(11548,11512,7,0,3,26427,0,1,0,0),
(11531,0,8,0,3,26425,1,130,0,0),
(11525,11531,7,0,3,26428,0,1,0,0);
DECLARE @newTerm TABLE(dwID int,dwQuestID int,bTermType tinyint,dwTermID int,bCount int);
INSERT @newTerm(dwID,dwQuestID,bTermType,dwTermID,bCount) VALUES
(31764,11509,21,3539,50),
(31765,11528,1,11509,0),
(31766,11523,21,3539,50),
(31767,11545,1,11523,0),
(31768,11510,21,3555,50),
(31769,11529,1,11510,0),
(31770,11524,21,3555,50),
(31771,11541,1,11524,0),
(31772,11511,21,3568,50),
(31773,11547,1,11511,0),
(31774,11530,21,3568,50),
(31775,11542,1,11530,0),
(31776,11512,21,3580,50),
(31777,11548,1,11512,0),
(31778,11531,21,3580,50),
(31779,11525,1,11531,0);
DECLARE @newCond TABLE(dwID int,dwQuestID int,bConditionType tinyint,dwConditionID int,bCount int);
INSERT @newCond(dwID,dwQuestID,bConditionType,dwConditionID,bCount) VALUES
(9873,11509,1,100,0),
(9874,11509,2,109,0),
(9875,11523,1,100,0),
(9876,11523,2,109,0),
(9877,11510,1,110,0),
(9878,11510,2,119,0),
(9879,11524,1,110,0),
(9880,11524,2,119,0),
(9881,11511,1,120,0),
(9882,11511,2,129,0),
(9883,11530,1,120,0),
(9884,11530,2,129,0),
(9885,11512,1,130,0),
(9886,11512,2,140,0),
(9887,11531,1,130,0),
(9888,11531,2,140,0);
DECLARE @newRew TABLE(dwID int,dwQuestID int,bRewardType tinyint,dwRewardID int,bTakeMethod tinyint,bTakeData int,bCount int,dwQuestMob int,dwQuestTime int,dwQuestPathMob int,dwTicketID int,bSendQ tinyint);
INSERT @newRew(dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ) VALUES
(6374,11509,10,100,1,0,0,0,0,0,0,0),
(6375,11523,10,100,1,0,0,0,0,0,0,0),
(6376,11510,10,100,1,0,0,0,0,0,0,0),
(6377,11524,10,100,1,0,0,0,0,0,0,0),
(6378,11511,10,100,1,0,0,0,0,0,0,0),
(6379,11530,10,100,1,0,0,0,0,0,0,0),
(6380,11512,10,100,1,0,0,0,0,0,0,0),
(6381,11531,10,100,1,0,0,0,0,0,0,0);
DECLARE @applied bit=CASE WHEN NOT EXISTS(SELECT dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck FROM @newQuest EXCEPT SELECT dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck FROM dbo.TQUESTCHART WHERE dwQuestID IN(11509,11510,11511,11512,11523,11524,11525,11528,11529,11530,11531,11541,11542,11545,11547,11548)) AND NOT EXISTS(SELECT dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck FROM dbo.TQUESTCHART WHERE dwQuestID IN(11509,11510,11511,11512,11523,11524,11525,11528,11529,11530,11531,11541,11542,11545,11547,11548) EXCEPT SELECT dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck FROM @newQuest) AND NOT EXISTS(SELECT dwID,dwQuestID,bTermType,dwTermID,bCount FROM @newTerm EXCEPT SELECT dwID,dwQuestID,bTermType,dwTermID,bCount FROM dbo.TQUESTTERMCHART WHERE dwQuestID IN(11509,11510,11511,11512,11523,11524,11525,11528,11529,11530,11531,11541,11542,11545,11547,11548)) AND NOT EXISTS(SELECT dwID,dwQuestID,bTermType,dwTermID,bCount FROM dbo.TQUESTTERMCHART WHERE dwQuestID IN(11509,11510,11511,11512,11523,11524,11525,11528,11529,11530,11531,11541,11542,11545,11547,11548) EXCEPT SELECT dwID,dwQuestID,bTermType,dwTermID,bCount FROM @newTerm) AND NOT EXISTS(SELECT dwID,dwQuestID,bConditionType,dwConditionID,bCount FROM @newCond EXCEPT SELECT dwID,dwQuestID,bConditionType,dwConditionID,bCount FROM dbo.TQCONDITIONCHART WHERE dwQuestID IN(11509,11510,11511,11512,11523,11524,11525,11528,11529,11530,11531,11541,11542,11545,11547,11548)) AND NOT EXISTS(SELECT dwID,dwQuestID,bConditionType,dwConditionID,bCount FROM dbo.TQCONDITIONCHART WHERE dwQuestID IN(11509,11510,11511,11512,11523,11524,11525,11528,11529,11530,11531,11541,11542,11545,11547,11548) EXCEPT SELECT dwID,dwQuestID,bConditionType,dwConditionID,bCount FROM @newCond) AND NOT EXISTS(SELECT dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ FROM @newRew EXCEPT SELECT dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ FROM dbo.TQREWARDCHART WHERE dwQuestID IN(11509,11510,11511,11512,11523,11524,11525,11528,11529,11530,11531,11541,11542,11545,11547,11548)) AND NOT EXISTS(SELECT dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ FROM dbo.TQREWARDCHART WHERE dwQuestID IN(11509,11510,11511,11512,11523,11524,11525,11528,11529,11530,11531,11541,11542,11545,11547,11548) EXCEPT SELECT dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ FROM @newRew) THEN 1 ELSE 0 END;
DECLARE @pristine bit=CASE WHEN NOT EXISTS(SELECT 1 FROM dbo.TQUESTCHART WITH(UPDLOCK,HOLDLOCK) WHERE dwQuestID IN(11509,11510,11511,11512,11523,11524,11525,11528,11529,11530,11531,11541,11542,11545,11547,11548))
 AND NOT EXISTS(SELECT 1 FROM dbo.TQUESTTERMCHART WITH(UPDLOCK,HOLDLOCK) WHERE dwQuestID IN(11509,11510,11511,11512,11523,11524,11525,11528,11529,11530,11531,11541,11542,11545,11547,11548) OR dwID BETWEEN 31764 AND 31779)
 AND NOT EXISTS(SELECT 1 FROM dbo.TQCONDITIONCHART WITH(UPDLOCK,HOLDLOCK) WHERE dwQuestID IN(11509,11510,11511,11512,11523,11524,11525,11528,11529,11530,11531,11541,11542,11545,11547,11548) OR dwID BETWEEN 9873 AND 9888)
 AND NOT EXISTS(SELECT 1 FROM dbo.TQREWARDCHART WITH(UPDLOCK,HOLDLOCK) WHERE dwQuestID IN(11509,11510,11511,11512,11523,11524,11525,11528,11529,11530,11531,11541,11542,11545,11547,11548) OR dwID BETWEEN 6374 AND 6381)
 THEN 1 ELSE 0 END;
IF @applied=0 AND @pristine=0 THROW 51087,'Regional spawnid-pair baseline differs',1;
IF @applied=0 AND (EXISTS(SELECT 1 FROM dbo.TQUESTTABLE WITH(UPDLOCK,HOLDLOCK) WHERE dwQuestID IN(11509,11510,11511,11512,11523,11524,11525,11528,11529,11530,11531,11541,11542,11545,11547,11548))
 OR EXISTS(SELECT 1 FROM dbo.TQUESTTERMTABLE WITH(UPDLOCK,HOLDLOCK) WHERE dwQuestID IN(11509,11510,11511,11512,11523,11524,11525,11528,11529,11530,11531,11541,11542,11545,11547,11548)))
 THROW 51087,'Saved quest progress already references regional spawnid pairs',1;
IF @pristine=1
BEGIN
INSERT dbo.TQUESTCHART(dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck) SELECT dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck FROM @newQuest;
INSERT dbo.TQUESTTERMCHART(dwID,dwQuestID,bTermType,dwTermID,bCount) SELECT dwID,dwQuestID,bTermType,dwTermID,bCount FROM @newTerm;
INSERT dbo.TQCONDITIONCHART(dwID,dwQuestID,bConditionType,dwConditionID,bCount) SELECT dwID,dwQuestID,bConditionType,dwConditionID,bCount FROM @newCond;
INSERT dbo.TQREWARDCHART(dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ) SELECT dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ FROM @newRew;
END
IF EXISTS(SELECT dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck FROM @newQuest EXCEPT SELECT dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck FROM dbo.TQUESTCHART WHERE dwQuestID IN(11509,11510,11511,11512,11523,11524,11525,11528,11529,11530,11531,11541,11542,11545,11547,11548)) OR EXISTS(SELECT dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck FROM dbo.TQUESTCHART WHERE dwQuestID IN(11509,11510,11511,11512,11523,11524,11525,11528,11529,11530,11531,11541,11542,11545,11547,11548) EXCEPT SELECT dwQuestID,dwParentID,bType,bForceRun,bTriggerType,dwTriggerID,bCountMax,bLevel,bMain,bConditionCheck FROM @newQuest) OR EXISTS(SELECT dwID,dwQuestID,bTermType,dwTermID,bCount FROM @newTerm EXCEPT SELECT dwID,dwQuestID,bTermType,dwTermID,bCount FROM dbo.TQUESTTERMCHART WHERE dwQuestID IN(11509,11510,11511,11512,11523,11524,11525,11528,11529,11530,11531,11541,11542,11545,11547,11548)) OR EXISTS(SELECT dwID,dwQuestID,bTermType,dwTermID,bCount FROM dbo.TQUESTTERMCHART WHERE dwQuestID IN(11509,11510,11511,11512,11523,11524,11525,11528,11529,11530,11531,11541,11542,11545,11547,11548) EXCEPT SELECT dwID,dwQuestID,bTermType,dwTermID,bCount FROM @newTerm) OR EXISTS(SELECT dwID,dwQuestID,bConditionType,dwConditionID,bCount FROM @newCond EXCEPT SELECT dwID,dwQuestID,bConditionType,dwConditionID,bCount FROM dbo.TQCONDITIONCHART WHERE dwQuestID IN(11509,11510,11511,11512,11523,11524,11525,11528,11529,11530,11531,11541,11542,11545,11547,11548)) OR EXISTS(SELECT dwID,dwQuestID,bConditionType,dwConditionID,bCount FROM dbo.TQCONDITIONCHART WHERE dwQuestID IN(11509,11510,11511,11512,11523,11524,11525,11528,11529,11530,11531,11541,11542,11545,11547,11548) EXCEPT SELECT dwID,dwQuestID,bConditionType,dwConditionID,bCount FROM @newCond) OR EXISTS(SELECT dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ FROM @newRew EXCEPT SELECT dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ FROM dbo.TQREWARDCHART WHERE dwQuestID IN(11509,11510,11511,11512,11523,11524,11525,11528,11529,11530,11531,11541,11542,11545,11547,11548)) OR EXISTS(SELECT dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ FROM dbo.TQREWARDCHART WHERE dwQuestID IN(11509,11510,11511,11512,11523,11524,11525,11528,11529,11530,11531,11541,11542,11545,11547,11548) EXCEPT SELECT dwID,dwQuestID,bRewardType,dwRewardID,bTakeMethod,bTakeData,bCount,dwQuestMob,dwQuestTime,dwQuestPathMob,dwTicketID,bSendQ FROM @newRew) THROW 51087,'Regional spawnid-pair postcondition differs',1;
COMMIT TRANSACTION;
GO
SELECT (SELECT COUNT(*) FROM dbo.TQUESTCHART WHERE dwQuestID IN(11509,11510,11511,11512,11523,11524,11525,11528,11529,11530,11531,11541,11542,11545,11547,11548)) AS NewQuestRows,
 (SELECT COUNT(*) FROM dbo.TQUESTTERMCHART WHERE dwQuestID IN(11509,11510,11511,11512,11523,11524,11525,11528,11529,11530,11531,11541,11542,11545,11547,11548)) AS NewTermRows,
 (SELECT COUNT(*) FROM dbo.TQCONDITIONCHART WHERE dwQuestID IN(11509,11510,11511,11512,11523,11524,11525,11528,11529,11530,11531,11541,11542,11545,11547,11548)) AS NewCondRows,
 (SELECT COUNT(*) FROM dbo.TQREWARDCHART WHERE dwQuestID IN(11509,11510,11511,11512,11523,11524,11525,11528,11529,11530,11531,11541,11542,11545,11547,11548)) AS NewRewRows;
GO
