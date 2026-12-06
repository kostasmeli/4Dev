-- 065: GM/testing-only gift catalogue. USER-REQUESTED CUSTOM content, NOT Gameforge baseline content
-- (like migration 048). Adds prebuilt +24 gear (the level-34 tier) with magic options and upgrade consumables to
-- the cash-mall gift catalogue (TCMGIFTCHART, bToolOnly=1: sendable only from the Happy operator console, never
-- from the player-facing mall). The source item rows are inherited RageZone data, not publisher-verified. In this
-- build an upgrade-scroll success sets an item straight to +24 (inherited custom behaviour, see the
-- MapService.Craft.cs header), so +24 is the normal top level here. Level-120 items are tournament gear and are
-- deliberately not used.
--
-- Source items (TITEMCHART joined to TITEMATTRCHART on wAttrID, bLevel 34, bCanGrade=1, bCanMagic=1):
--   gear      bType 1,2,4,6 with a non-zero revision column, top bGrade per (bType,bKind,dwClassID,dwSlotID): 86 -> +24
--   necklaces bType 3, bKind 20, same top-grade rule, no revision condition: 2 -> +24, x4 stat profiles
--   rings 7210/7212/7213 and earrings 7310/7311/7312: +0, x4 stat profiles
-- IDs (a conflicting row in these ranges makes the migration fail instead of overwriting it):
--   TQUESTITEMCHART.dwID 50001..50118      one magic-item template per gear/accessory gift
--   TCMGIFTCHART.wGiftID 2000..2117        gear gifts (type 2 magic item), same order as the templates
--   TCMGIFTCHART.wGiftID 3000..3009        consumables (type 1 plain item)
-- Order of the 118 gear rows: category (gear, necklace, ring, earring), wItemID, stat profile.
-- bTakeType/bMaxTakeCount = 0: World delivers without the DB take-check, so a gift can be sent repeatedly.
-- Option values are TITEMMAGICCHART.wRareBound. A gear option with bRvType<>0 is only used when the item's
-- matching revision column (1=fRevision, 2=fMRevision, 3=fAtRate, 4=fMAtRate; Item.Revision[bRvType-1]) is > 0,
-- otherwise MagicValue would compute 1. Remaining options are renumbered into consecutive slots.
-- Notes: options 32/33 (HPR/MPR) are not naturally rollable (bIsMagic=0, bIsRare=0). Gear carries bOptionKind=1
-- options (7/8/9/16/17), which blocks gem/upgrade/downgrade scrolls on it (MapService.Craft.cs hasOptionKind).
-- bGradeEffect=0 (no glow; cosmetic). Items tied on top bGrade (country variants, Dawn/Twilight pairs) are all included;
-- items with dwClassID=0 (no class can equip them) are excluded. Titles are not cut: a guard throws if one does not round-trip.
USE [TGame_gsp];
GO
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET IDENTITY_INSERT dbo.TCMGIFTCHART OFF; -- defensive: a failed hand run can leave it ON for the session
BEGIN TRANSACTION;
DECLARE @lock int;
EXEC @lock=sys.sp_getapplock @Resource=N'4Dev.QuestTemplateImport',@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=15000;
IF @lock<0 THROW 51065,'GM gift catalogue lock unavailable',1;
IF EXISTS(SELECT 1 FROM dbo.TCharacterSaveQueue WITH(UPDLOCK,HOLDLOCK)) THROW 51065,'Pending character snapshots must drain',1;

DROP TABLE IF EXISTS #src,#prof,#opt,#t,#to,#q,#c,#g;
-- Source items. cat: 1 gear, 2 necklace, 3 ring, 4 earring.
CREATE TABLE #src(cat tinyint,wItemID smallint,bKind tinyint,upg tinyint,dura int,nm nvarchar(100) COLLATE DATABASE_DEFAULT,rv1 float,rv2 float,rv3 float,rv4 float);
;WITH c AS(
 SELECT i.wItemID,i.bType,i.bKind,i.dwDuraMax,i.szNAME,i.fRevision,i.fMRevision,i.fAtRate,i.fMAtRate,
  CASE WHEN a.bGrade=MAX(a.bGrade) OVER(PARTITION BY i.bType,i.bKind,i.dwClassID,i.dwSlotID) THEN 1 ELSE 0 END top1
 FROM dbo.TITEMCHART i JOIN dbo.TITEMATTRCHART a ON a.wID=i.wAttrID
 WHERE i.bLevel=34 AND i.bType IN(1,2,3,4,6) AND i.bCanGrade=1 AND i.bCanMagic=1 AND i.dwClassID<>0 AND (i.bType<>3 OR i.bKind=20)
   AND (i.bType=3 OR i.fRevision>0 OR i.fMRevision>0 OR i.fAtRate>0 OR i.fMAtRate>0))
INSERT #src SELECT CASE WHEN bType=3 THEN 2 ELSE 1 END,wItemID,bKind,24,dwDuraMax,szNAME,fRevision,fMRevision,fAtRate,fMAtRate FROM c WHERE top1=1;
INSERT #src SELECT 3,wItemID,bKind,0,dwDuraMax,szNAME,fRevision,fMRevision,fAtRate,fMAtRate FROM dbo.TITEMCHART WHERE wItemID IN(7210,7212,7213);
INSERT #src SELECT 4,wItemID,bKind,0,dwDuraMax,szNAME,fRevision,fMRevision,fAtRate,fMAtRate FROM dbo.TITEMCHART WHERE wItemID IN(7310,7311,7312);
IF (SELECT COUNT(*) FROM #src WHERE cat=1)<>86 OR (SELECT COUNT(*) FROM #src WHERE cat=2)<>2
 OR (SELECT COUNT(*) FROM #src WHERE cat=3 AND bKind=21)<>3 OR (SELECT COUNT(*) FROM #src WHERE cat=4 AND bKind=22)<>3
 THROW 51065,'GM gift source item set differs from the expected 86 gear, 2 necklaces, 3 rings, 3 earrings',1;
IF EXISTS(SELECT 1 FROM #src s JOIN dbo.TITEMCHART i ON i.wItemID=s.wItemID WHERE i.bCanMagic<>1 OR i.bCanRare<>1)
 THROW 51065,'A GM gift source item cannot take magic/rare options',1;

-- Stat profiles: 0 = single gear profile, 1..4 = accessory profiles.
CREATE TABLE #prof(profile tinyint,pname varchar(20) COLLATE DATABASE_DEFAULT);
INSERT #prof VALUES(0,''),(1,'Warrior'),(2,'Ranger/Archer'),(3,'Wizard/Sorcerer'),(4,'Priest');
-- Option sets by item kind range and profile; slot = bMagicN position.
CREATE TABLE #opt(kLo tinyint,kHi tinyint,profile tinyint,slot tinyint,bMagic tinyint);
INSERT #opt VALUES
(1,5,0,1,7),(1,5,0,2,11),(1,5,0,3,13),(1,5,0,4,54),
(6,7,0,1,9),(6,7,0,2,11),(6,7,0,3,13),(6,7,0,4,55),
(8,9,0,1,17),(8,9,0,2,20),(8,9,0,3,21),(8,9,0,4,56),(8,9,0,5,86),
(13,19,0,1,8),(13,19,0,2,16),(13,19,0,3,12),(13,19,0,4,87),
(12,12,0,1,12),(12,12,0,2,34),
(11,11,0,1,34),(11,11,0,2,87),
(20,22,1,1,1),(20,22,1,2,3),(20,22,1,3,32),(20,22,1,4,50),(20,22,1,5,51),
(20,22,2,1,2),(20,22,2,2,3),(20,22,2,3,32),(20,22,2,4,50),(20,22,2,5,51),
(20,22,3,1,4),(20,22,3,2,6),(20,22,3,3,33),(20,22,3,4,50),(20,22,3,5,51),
(20,22,4,1,5),(20,22,4,2,6),(20,22,4,3,33),(20,22,4,4,50),(20,22,4,5,51);

-- Expanded rows: gear uses profile 0, accessories profiles 1..4.
CREATE TABLE #t(n int,cat tinyint,wItemID smallint,bKind tinyint,upg tinyint,dura int,nm nvarchar(100) COLLATE DATABASE_DEFAULT,profile tinyint,pname varchar(20) COLLATE DATABASE_DEFAULT,rv1 float,rv2 float,rv3 float,rv4 float);
INSERT #t SELECT ROW_NUMBER() OVER(ORDER BY s.cat,s.wItemID,p.profile),s.cat,s.wItemID,s.bKind,s.upg,s.dura,s.nm,p.profile,p.pname,s.rv1,s.rv2,s.rv3,s.rv4
FROM #src s JOIN #prof p ON (s.cat=1 AND p.profile=0) OR (s.cat>1 AND p.profile>0);
IF (SELECT COUNT(*) FROM #t)<>118 THROW 51065,'GM gift row count is not 118',1;

-- Chosen options per item: gear drops options whose revision column is 0; slots are renumbered 1..n.
CREATE TABLE #to(n int,slot tinyint,bMagic tinyint,val smallint);
INSERT #to
SELECT t.n,ROW_NUMBER() OVER(PARTITION BY t.n ORDER BY o.slot),o.bMagic,m.wRareBound
FROM #t t JOIN #opt o ON t.bKind BETWEEN o.kLo AND o.kHi AND o.profile=t.profile JOIN dbo.TITEMMAGICCHART m ON m.bMagic=o.bMagic
WHERE m.bRvType=0 OR CASE m.bRvType WHEN 1 THEN t.rv1 WHEN 2 THEN t.rv2 WHEN 3 THEN t.rv3 WHEN 4 THEN t.rv4 END>0;
-- Every item must keep at least one option, each option must exist once for that kind, and no exclusion group repeats.
IF EXISTS(SELECT 1 FROM #t t WHERE NOT EXISTS(SELECT 1 FROM #to x WHERE x.n=t.n)) THROW 51065,'A GM gift item has no option left',1;
IF EXISTS(SELECT 1 FROM #opt o WHERE (SELECT COUNT(*) FROM dbo.TITEMMAGICCHART m WHERE m.bMagic=o.bMagic)<>1)
 THROW 51065,'A GM gift option is missing or duplicated in TITEMMAGICCHART',1;
IF EXISTS(SELECT 1 FROM #t t JOIN #to x ON x.n=t.n JOIN dbo.TITEMMAGICCHART m ON m.bMagic=x.bMagic
          WHERE (m.dwKind & POWER(CAST(2 AS bigint),t.bKind-1))=0 OR m.wRareBound NOT BETWEEN 1 AND 32767)
 THROW 51065,'A GM gift option does not apply to the item kind',1;
IF EXISTS(SELECT 1 FROM #t t JOIN #to x ON x.n=t.n JOIN dbo.TITEMMAGICCHART m ON m.bMagic=x.bMagic AND m.bRvType<>0
          WHERE CASE m.bRvType WHEN 1 THEN t.rv1 WHEN 2 THEN t.rv2 WHEN 3 THEN t.rv3 WHEN 4 THEN t.rv4 END IS NULL
             OR CASE m.bRvType WHEN 1 THEN t.rv1 WHEN 2 THEN t.rv2 WHEN 3 THEN t.rv3 WHEN 4 THEN t.rv4 END<=0)
 THROW 51065,'A GM gift option has a revision type whose item revision is 0',1;
IF EXISTS(SELECT 1 FROM #t t JOIN #to x ON x.n=t.n JOIN dbo.TITEMMAGICCHART m ON m.bMagic=x.bMagic AND m.bExclIndex<>0
          GROUP BY t.n,m.bExclIndex HAVING COUNT(*)>1)
 THROW 51065,'A GM gift item gets two options of one exclusion group',1;

-- Target quest-item templates.
CREATE TABLE #q(dwID int,wItemID smallint,bLevel tinyint,dwDura int,bMagic1 tinyint,bMagic2 tinyint,bMagic3 tinyint,bMagic4 tinyint,bMagic5 tinyint,bMagic6 tinyint,
 wValue1 smallint,wValue2 smallint,wValue3 smallint,wValue4 smallint,wValue5 smallint,wValue6 smallint);
INSERT #q
SELECT 50000+t.n,t.wItemID,t.upg,t.dura,
 MAX(CASE WHEN x.slot=1 THEN x.bMagic ELSE 0 END),MAX(CASE WHEN x.slot=2 THEN x.bMagic ELSE 0 END),MAX(CASE WHEN x.slot=3 THEN x.bMagic ELSE 0 END),
 MAX(CASE WHEN x.slot=4 THEN x.bMagic ELSE 0 END),MAX(CASE WHEN x.slot=5 THEN x.bMagic ELSE 0 END),0,
 MAX(CASE WHEN x.slot=1 THEN x.val ELSE 0 END),MAX(CASE WHEN x.slot=2 THEN x.val ELSE 0 END),MAX(CASE WHEN x.slot=3 THEN x.val ELSE 0 END),
 MAX(CASE WHEN x.slot=4 THEN x.val ELSE 0 END),MAX(CASE WHEN x.slot=5 THEN x.val ELSE 0 END),0
FROM #t t JOIN #to x ON x.n=t.n
GROUP BY t.n,t.wItemID,t.upg,t.dura;
-- Target gifts: 118 gear (type 2) then 10 consumables (type 1).
CREATE TABLE #c(ord int,wItemID smallint,cnt tinyint);
INSERT #c VALUES(0,7602,200),(1,9584,30),(2,8505,30),(3,18191,30),(4,11604,30),(5,7654,200),(6,7863,200),(7,7611,200),(8,7612,200),(9,7613,200);
IF EXISTS(SELECT 1 FROM #c c LEFT JOIN dbo.TITEMCHART i ON i.wItemID=c.wItemID WHERE i.wItemID IS NULL OR c.cnt>i.bStack)
 THROW 51065,'A GM consumable gift item is missing or over its stack size',1;
CREATE TABLE #g(wGiftID smallint,bGiftType tinyint,dwValue int,bCount tinyint,szTitle varchar(256) COLLATE DATABASE_DEFAULT,szMsg varchar(1024) COLLATE DATABASE_DEFAULT);
INSERT #g
SELECT 1999+t.n,2,50000+t.n,1,
 CAST(N'GM: '+LEFT(t.nm,100)+CASE WHEN t.upg=24 THEN N' +24' ELSE N'' END+CASE WHEN t.profile>0 THEN N' ['+t.pname+N']' ELSE N'' END AS varchar(256)),
 'GM test item'
FROM #t t
UNION ALL
SELECT 3000+c.ord,1,c.wItemID,c.cnt,CAST(N'GM: '+i.szNAME AS varchar(256)),'GM test item'
FROM #c c JOIN dbo.TITEMCHART i ON i.wItemID=c.wItemID;
IF (SELECT COUNT(*) FROM #g)<>128 THROW 51065,'GM gift row count is not 128',1;
-- Titles must survive the nvarchar -> varchar conversion unchanged.
IF EXISTS(SELECT 1 FROM #g g JOIN #t t ON g.wGiftID=1999+t.n
          WHERE CAST(g.szTitle AS nvarchar(256))<>N'GM: '+t.nm+CASE WHEN t.upg=24 THEN N' +24' ELSE N'' END+CASE WHEN t.profile>0 THEN N' ['+t.pname+N']' ELSE N'' END)
 THROW 51065,'A GM gift title does not fit szTitle unchanged',1;

-- Occupied target IDs must already equal what this migration would insert; anything else stops the run.
IF EXISTS(SELECT * FROM (SELECT dwID,wItemID,bLevel,bGLevel,bDropLevel,dwDuraMax,dwDuraCur,bRefineCur,wUseTime,bGradeEffect,bMagic1,bMagic2,bMagic3,bMagic4,bMagic5,bMagic6,
   wValue1,wValue2,wValue3,wValue4,wValue5,wValue6,dwTime1,dwTime2,dwTime3,dwTime4,dwTime5,dwTime6,dwMoney,bGem FROM dbo.TQUESTITEMCHART WHERE dwID BETWEEN 50001 AND 50118) e
   WHERE NOT EXISTS(SELECT 1 FROM #q q WHERE q.dwID=e.dwID AND q.wItemID=e.wItemID AND q.bLevel=e.bLevel AND q.dwDura=e.dwDuraMax AND q.dwDura=e.dwDuraCur
     AND e.bGLevel=0 AND e.bDropLevel=0 AND e.bRefineCur=0 AND e.wUseTime=0 AND e.bGradeEffect=0 AND e.dwMoney=0 AND e.bGem=0
     AND e.dwTime1=0 AND e.dwTime2=0 AND e.dwTime3=0 AND e.dwTime4=0 AND e.dwTime5=0 AND e.dwTime6=0
     AND q.bMagic1=e.bMagic1 AND q.bMagic2=e.bMagic2 AND q.bMagic3=e.bMagic3 AND q.bMagic4=e.bMagic4 AND q.bMagic5=e.bMagic5 AND q.bMagic6=e.bMagic6
     AND q.wValue1=e.wValue1 AND q.wValue2=e.wValue2 AND q.wValue3=e.wValue3 AND q.wValue4=e.wValue4 AND q.wValue5=e.wValue5 AND q.wValue6=e.wValue6))
 THROW 51065,'TQUESTITEMCHART 50001-50118 holds a row that differs from the GM gift template',1;
IF EXISTS(SELECT 1 FROM dbo.TCMGIFTCHART e WHERE e.wGiftID BETWEEN 2000 AND 3009
   AND NOT EXISTS(SELECT 1 FROM #g g WHERE g.wGiftID=e.wGiftID AND g.bGiftType=e.bGiftType AND g.dwValue=e.dwValue AND g.bCount=e.bCount
     AND e.bTakeType=0 AND e.bMaxTakeCount=0 AND e.bLevel=0 AND e.bToolOnly=1 AND e.wErrGiftID=0)) -- title text may be edited later
 THROW 51065,'TCMGIFTCHART 2000-3009 holds a row that differs from the GM gift',1;

INSERT dbo.TQUESTITEMCHART(dwID,wItemID,bLevel,bGLevel,bDropLevel,dwDuraMax,dwDuraCur,bRefineCur,wUseTime,bGradeEffect,
 bMagic1,bMagic2,bMagic3,bMagic4,bMagic5,bMagic6,wValue1,wValue2,wValue3,wValue4,wValue5,wValue6,dwTime1,dwTime2,dwTime3,dwTime4,dwTime5,dwTime6,dwMoney,bGem)
SELECT dwID,wItemID,bLevel,0,0,dwDura,dwDura,0,0,0,bMagic1,bMagic2,bMagic3,bMagic4,bMagic5,bMagic6,wValue1,wValue2,wValue3,wValue4,wValue5,wValue6,0,0,0,0,0,0,0,0
FROM #q q WHERE NOT EXISTS(SELECT 1 FROM dbo.TQUESTITEMCHART e WHERE e.dwID=q.dwID);
DECLARE @nq int=@@ROWCOUNT;

SET IDENTITY_INSERT dbo.TCMGIFTCHART ON;
INSERT dbo.TCMGIFTCHART(wGiftID,bGiftType,dwValue,bCount,bTakeType,bMaxTakeCount,bLevel,bToolOnly,wErrGiftID,szTitle,szMsg)
SELECT wGiftID,bGiftType,dwValue,bCount,0,0,0,1,0,szTitle,szMsg FROM #g g WHERE NOT EXISTS(SELECT 1 FROM dbo.TCMGIFTCHART e WHERE e.wGiftID=g.wGiftID);
DECLARE @ng int=@@ROWCOUNT;
SET IDENTITY_INSERT dbo.TCMGIFTCHART OFF;

IF (SELECT COUNT(*) FROM dbo.TQUESTITEMCHART WHERE dwID BETWEEN 50001 AND 50118)<>118
 OR (SELECT COUNT(*) FROM dbo.TCMGIFTCHART WHERE wGiftID BETWEEN 2000 AND 3009)<>128
 THROW 51065,'GM gift catalogue postcondition differs',1;
PRINT CONCAT('065: inserted ',@nq,' TQUESTITEMCHART rows and ',@ng,' TCMGIFTCHART rows');
COMMIT TRANSACTION;
GO
