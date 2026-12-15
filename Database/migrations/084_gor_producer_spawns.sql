-- Approved functional reconstruction. NOT a certified Gameforge population export.
-- Populations for the six Gor kinds hunted by seal producer 11388 (migration 083),
-- at pinned TQNode hunt points; templates existed with zero spawns. One slot per point
-- (largest objective 10), 60000 ms delay, country 3, map 0 (Gor 054 precedent).
-- Frozen evidence: Gameforge/gor-producer-spawns-20261215.json.
USE [TGame_gsp];
GO
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @lock int;
EXEC @lock=sys.sp_getapplock @Resource=N'4Dev.QuestTemplateImport',@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=15000;
IF @lock<0 THROW 51084,'Gor producer spawn import lock unavailable',1;
IF EXISTS(SELECT 1 FROM dbo.TCharacterSaveQueue WITH(UPDLOCK,HOLDLOCK)) THROW 51084,'Pending character snapshots must drain',1;
IF (SELECT COUNT(*) FROM dbo.TMONSTERCHART WITH(UPDLOCK,HOLDLOCK) WHERE wID IN(3501,3500,3509,3508,3518,3516) AND wKind=wID)<>6
 THROW 51084,'Gor producer monster template baseline differs',1;
IF (SELECT COUNT(*) FROM dbo.TMONSTERCHART m WITH(UPDLOCK,HOLDLOCK) WHERE m.wID IN(3501,3500,3509,3508,3518,3516)
 AND EXISTS(SELECT 1 FROM dbo.TMONATTRCHART a WHERE a.wID=m.wMonAttr AND a.bLevel=m.bLevel))<>6
 THROW 51084,'Gor producer monster attribute baseline differs',1;
DECLARE @newSpawn TABLE(wID smallint,wGroup smallint,wLocalID smallint,wMapID smallint,fPosX real,fPosY real,fPosZ real,wDir smallint,bCountry tinyint,bCount tinyint,bRange tinyint,bArea tinyint,bLink tinyint,bProb tinyint,bRoamType tinyint,dwRegion int,dwDelay int,bEvent tinyint,wPartyID smallint);
INSERT @newSpawn(wID,wGroup,wLocalID,wMapID,fPosX,fPosY,fPosZ,wDir,bCountry,bCount,bRange,bArea,bLink,bProb,bRoamType,dwRegion,dwDelay,bEvent,wPartyID) VALUES
(32465,0,0,0,5588.27978515625,30.34000015258789,6837.77978515625,0,3,1,0,0,0,100,0,0,60000,0,0),
(32466,0,0,0,5588.27978515625,30.34000015258789,6837.77978515625,0,3,1,0,0,0,100,0,0,60000,0,0),
(32467,0,0,0,5646.77978515625,62.040000915527344,6996.85009765625,0,3,1,0,0,0,100,0,0,60000,0,0),
(32468,0,0,0,5646.77978515625,62.040000915527344,6996.85009765625,0,3,1,0,0,0,100,0,0,60000,0,0),
(32469,0,0,0,5230.669921875,97.62000274658203,6851.25,0,3,1,0,0,0,100,0,0,60000,0,0),
(32470,0,0,0,5230.669921875,97.62000274658203,6851.25,0,3,1,0,0,0,100,0,0,60000,0,0);
DECLARE @newMapMon TABLE(wSpawnID smallint,wMonID smallint,bEssential tinyint,bLeader tinyint,bProb tinyint);
INSERT @newMapMon(wSpawnID,wMonID,bEssential,bLeader,bProb) VALUES
(32465,3501,0,0,100),
(32466,3500,0,0,100),
(32467,3509,0,0,100),
(32468,3508,0,0,100),
(32469,3518,0,0,100),
(32470,3516,0,0,100);
DECLARE @applied bit=CASE WHEN NOT EXISTS(SELECT wID,wGroup,wLocalID,wMapID,fPosX,fPosY,fPosZ,wDir,bCountry,bCount,bRange,bArea,bLink,bProb,bRoamType,dwRegion,dwDelay,bEvent,wPartyID FROM @newSpawn EXCEPT SELECT wID,wGroup,wLocalID,wMapID,fPosX,fPosY,fPosZ,wDir,bCountry,bCount,bRange,bArea,bLink,bProb,bRoamType,dwRegion,dwDelay,bEvent,wPartyID FROM dbo.TMONSPAWNCHART WHERE wID BETWEEN 32465 AND 32470)
 AND NOT EXISTS(SELECT wID,wGroup,wLocalID,wMapID,fPosX,fPosY,fPosZ,wDir,bCountry,bCount,bRange,bArea,bLink,bProb,bRoamType,dwRegion,dwDelay,bEvent,wPartyID FROM dbo.TMONSPAWNCHART WHERE wID BETWEEN 32465 AND 32470 EXCEPT SELECT wID,wGroup,wLocalID,wMapID,fPosX,fPosY,fPosZ,wDir,bCountry,bCount,bRange,bArea,bLink,bProb,bRoamType,dwRegion,dwDelay,bEvent,wPartyID FROM @newSpawn)
 AND NOT EXISTS(SELECT wSpawnID,wMonID,bEssential,bLeader,bProb FROM @newMapMon EXCEPT SELECT wSpawnID,wMonID,bEssential,bLeader,bProb FROM dbo.TMAPMONCHART WHERE wSpawnID BETWEEN 32465 AND 32470)
 AND NOT EXISTS(SELECT wSpawnID,wMonID,bEssential,bLeader,bProb FROM dbo.TMAPMONCHART WHERE wSpawnID BETWEEN 32465 AND 32470 EXCEPT SELECT wSpawnID,wMonID,bEssential,bLeader,bProb FROM @newMapMon)
 THEN 1 ELSE 0 END;
DECLARE @pristine bit=CASE WHEN NOT EXISTS(SELECT 1 FROM dbo.TMONSPAWNCHART WITH(UPDLOCK,HOLDLOCK) WHERE wID BETWEEN 32465 AND 32470)
 AND NOT EXISTS(SELECT 1 FROM dbo.TMAPMONCHART WITH(UPDLOCK,HOLDLOCK) WHERE wMonID IN(3501,3500,3509,3508,3518,3516))
 THEN 1 ELSE 0 END;
IF @applied=0 AND @pristine=0 THROW 51084,'Gor producer spawn baseline differs',1;
IF @pristine=1
BEGIN
INSERT dbo.TMONSPAWNCHART(wID,wGroup,wLocalID,wMapID,fPosX,fPosY,fPosZ,wDir,bCountry,bCount,bRange,bArea,bLink,bProb,bRoamType,dwRegion,dwDelay,bEvent,wPartyID) SELECT wID,wGroup,wLocalID,wMapID,fPosX,fPosY,fPosZ,wDir,bCountry,bCount,bRange,bArea,bLink,bProb,bRoamType,dwRegion,dwDelay,bEvent,wPartyID FROM @newSpawn;
INSERT dbo.TMAPMONCHART(wSpawnID,wMonID,bEssential,bLeader,bProb) SELECT wSpawnID,wMonID,bEssential,bLeader,bProb FROM @newMapMon;
END
IF EXISTS(SELECT wID,wGroup,wLocalID,wMapID,fPosX,fPosY,fPosZ,wDir,bCountry,bCount,bRange,bArea,bLink,bProb,bRoamType,dwRegion,dwDelay,bEvent,wPartyID FROM @newSpawn EXCEPT SELECT wID,wGroup,wLocalID,wMapID,fPosX,fPosY,fPosZ,wDir,bCountry,bCount,bRange,bArea,bLink,bProb,bRoamType,dwRegion,dwDelay,bEvent,wPartyID FROM dbo.TMONSPAWNCHART WHERE wID BETWEEN 32465 AND 32470)
 OR EXISTS(SELECT wID,wGroup,wLocalID,wMapID,fPosX,fPosY,fPosZ,wDir,bCountry,bCount,bRange,bArea,bLink,bProb,bRoamType,dwRegion,dwDelay,bEvent,wPartyID FROM dbo.TMONSPAWNCHART WHERE wID BETWEEN 32465 AND 32470 EXCEPT SELECT wID,wGroup,wLocalID,wMapID,fPosX,fPosY,fPosZ,wDir,bCountry,bCount,bRange,bArea,bLink,bProb,bRoamType,dwRegion,dwDelay,bEvent,wPartyID FROM @newSpawn)
 OR EXISTS(SELECT wSpawnID,wMonID,bEssential,bLeader,bProb FROM @newMapMon EXCEPT SELECT wSpawnID,wMonID,bEssential,bLeader,bProb FROM dbo.TMAPMONCHART WHERE wSpawnID BETWEEN 32465 AND 32470)
 OR EXISTS(SELECT wSpawnID,wMonID,bEssential,bLeader,bProb FROM dbo.TMAPMONCHART WHERE wSpawnID BETWEEN 32465 AND 32470 EXCEPT SELECT wSpawnID,wMonID,bEssential,bLeader,bProb FROM @newMapMon)
 THROW 51084,'Gor producer spawn postcondition differs',1;
COMMIT TRANSACTION;
GO
SELECT (SELECT COUNT(*) FROM dbo.TMONSPAWNCHART WHERE wID BETWEEN 32465 AND 32470) AS NewSpawnRows,
 (SELECT COUNT(*) FROM dbo.TMAPMONCHART WHERE wSpawnID BETWEEN 32465 AND 32470) AS NewMapMonRows;
GO
