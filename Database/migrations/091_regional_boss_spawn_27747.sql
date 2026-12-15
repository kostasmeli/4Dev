-- Approved functional reconstruction. NOT a certified Gameforge population export.
-- Creates boss spawn instance 27747 (kind 3583) at the pinned quest-11368 hunt point;
-- type-5 helper 11374 (migration 090) summons it via ExecSpawnMon. The id is the exact
-- client term reference, currently unused in the chart.
-- Frozen evidence: Gameforge/regional-boss-spawn-27747-20261215.json.
USE [TGame_gsp];
GO
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @lock int;
EXEC @lock=sys.sp_getapplock @Resource=N'4Dev.QuestTemplateImport',@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=15000;
IF @lock<0 THROW 51091,'Boss spawn import lock unavailable',1;
IF EXISTS(SELECT 1 FROM dbo.TCharacterSaveQueue WITH(UPDLOCK,HOLDLOCK)) THROW 51091,'Pending character snapshots must drain',1;
IF (SELECT COUNT(*) FROM dbo.TMONSTERCHART WITH(UPDLOCK,HOLDLOCK) WHERE wID=3583 AND wKind=wID)<>1
 THROW 51091,'Boss monster template baseline differs',1;
IF (SELECT COUNT(*) FROM dbo.TMONSTERCHART m WITH(UPDLOCK,HOLDLOCK) WHERE m.wID=3583
 AND EXISTS(SELECT 1 FROM dbo.TMONATTRCHART a WHERE a.wID=m.wMonAttr AND a.bLevel=m.bLevel))<>1
 THROW 51091,'Boss monster attribute baseline differs',1;
DECLARE @newSpawn TABLE(wID smallint,wGroup smallint,wLocalID smallint,wMapID smallint,fPosX real,fPosY real,fPosZ real,wDir smallint,bCountry tinyint,bCount tinyint,bRange tinyint,bArea tinyint,bLink tinyint,bProb tinyint,bRoamType tinyint,dwRegion int,dwDelay int,bEvent tinyint,wPartyID smallint);
INSERT @newSpawn(wID,wGroup,wLocalID,wMapID,fPosX,fPosY,fPosZ,wDir,bCountry,bCount,bRange,bArea,bLink,bProb,bRoamType,dwRegion,dwDelay,bEvent,wPartyID) VALUES
(27747,0,0,0,4008.43994140625,48.029998779296875,2374.590087890625,0,3,1,0,0,0,100,0,0,60000,0,0);
DECLARE @newMapMon TABLE(wSpawnID smallint,wMonID smallint,bEssential tinyint,bLeader tinyint,bProb tinyint);
INSERT @newMapMon(wSpawnID,wMonID,bEssential,bLeader,bProb) VALUES
(27747,3583,0,0,100);
DECLARE @applied bit=CASE WHEN NOT EXISTS(SELECT wID,wGroup,wLocalID,wMapID,fPosX,fPosY,fPosZ,wDir,bCountry,bCount,bRange,bArea,bLink,bProb,bRoamType,dwRegion,dwDelay,bEvent,wPartyID FROM @newSpawn EXCEPT SELECT wID,wGroup,wLocalID,wMapID,fPosX,fPosY,fPosZ,wDir,bCountry,bCount,bRange,bArea,bLink,bProb,bRoamType,dwRegion,dwDelay,bEvent,wPartyID FROM dbo.TMONSPAWNCHART WHERE wID=27747)
 AND NOT EXISTS(SELECT wID,wGroup,wLocalID,wMapID,fPosX,fPosY,fPosZ,wDir,bCountry,bCount,bRange,bArea,bLink,bProb,bRoamType,dwRegion,dwDelay,bEvent,wPartyID FROM dbo.TMONSPAWNCHART WHERE wID=27747 EXCEPT SELECT wID,wGroup,wLocalID,wMapID,fPosX,fPosY,fPosZ,wDir,bCountry,bCount,bRange,bArea,bLink,bProb,bRoamType,dwRegion,dwDelay,bEvent,wPartyID FROM @newSpawn)
 AND NOT EXISTS(SELECT wSpawnID,wMonID,bEssential,bLeader,bProb FROM @newMapMon EXCEPT SELECT wSpawnID,wMonID,bEssential,bLeader,bProb FROM dbo.TMAPMONCHART WHERE wSpawnID=27747)
 AND NOT EXISTS(SELECT wSpawnID,wMonID,bEssential,bLeader,bProb FROM dbo.TMAPMONCHART WHERE wSpawnID=27747 EXCEPT SELECT wSpawnID,wMonID,bEssential,bLeader,bProb FROM @newMapMon)
 THEN 1 ELSE 0 END;
DECLARE @pristine bit=CASE WHEN NOT EXISTS(SELECT 1 FROM dbo.TMONSPAWNCHART WITH(UPDLOCK,HOLDLOCK) WHERE wID=27747)
 AND NOT EXISTS(SELECT 1 FROM dbo.TMAPMONCHART WITH(UPDLOCK,HOLDLOCK) WHERE wSpawnID=27747)
 THEN 1 ELSE 0 END;
IF @applied=0 AND @pristine=0 THROW 51091,'Boss spawn baseline differs',1;
IF @pristine=1
BEGIN
INSERT dbo.TMONSPAWNCHART(wID,wGroup,wLocalID,wMapID,fPosX,fPosY,fPosZ,wDir,bCountry,bCount,bRange,bArea,bLink,bProb,bRoamType,dwRegion,dwDelay,bEvent,wPartyID) SELECT wID,wGroup,wLocalID,wMapID,fPosX,fPosY,fPosZ,wDir,bCountry,bCount,bRange,bArea,bLink,bProb,bRoamType,dwRegion,dwDelay,bEvent,wPartyID FROM @newSpawn;
INSERT dbo.TMAPMONCHART(wSpawnID,wMonID,bEssential,bLeader,bProb) SELECT wSpawnID,wMonID,bEssential,bLeader,bProb FROM @newMapMon;
END
IF EXISTS(SELECT wID,wGroup,wLocalID,wMapID,fPosX,fPosY,fPosZ,wDir,bCountry,bCount,bRange,bArea,bLink,bProb,bRoamType,dwRegion,dwDelay,bEvent,wPartyID FROM @newSpawn EXCEPT SELECT wID,wGroup,wLocalID,wMapID,fPosX,fPosY,fPosZ,wDir,bCountry,bCount,bRange,bArea,bLink,bProb,bRoamType,dwRegion,dwDelay,bEvent,wPartyID FROM dbo.TMONSPAWNCHART WHERE wID=27747)
 OR EXISTS(SELECT wID,wGroup,wLocalID,wMapID,fPosX,fPosY,fPosZ,wDir,bCountry,bCount,bRange,bArea,bLink,bProb,bRoamType,dwRegion,dwDelay,bEvent,wPartyID FROM dbo.TMONSPAWNCHART WHERE wID=27747 EXCEPT SELECT wID,wGroup,wLocalID,wMapID,fPosX,fPosY,fPosZ,wDir,bCountry,bCount,bRange,bArea,bLink,bProb,bRoamType,dwRegion,dwDelay,bEvent,wPartyID FROM @newSpawn)
 OR EXISTS(SELECT wSpawnID,wMonID,bEssential,bLeader,bProb FROM @newMapMon EXCEPT SELECT wSpawnID,wMonID,bEssential,bLeader,bProb FROM dbo.TMAPMONCHART WHERE wSpawnID=27747)
 OR EXISTS(SELECT wSpawnID,wMonID,bEssential,bLeader,bProb FROM dbo.TMAPMONCHART WHERE wSpawnID=27747 EXCEPT SELECT wSpawnID,wMonID,bEssential,bLeader,bProb FROM @newMapMon)
 THROW 51091,'Boss spawn postcondition differs',1;
COMMIT TRANSACTION;
GO
SELECT (SELECT COUNT(*) FROM dbo.TMONSPAWNCHART WHERE wID=27747) AS NewSpawnRows;
GO
