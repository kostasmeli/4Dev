-- Channel servers (issue #16, phase 1): the server list the Map servers 1, 2 and 3 run on, and no channel without a server.
--   1. TSERVER has to list the Map servers 2 and 3 for TRoute (the world's route answer and the login's start answer). The inherited
--      database already carries both rows (TMAP2_GSP 5819, TMAP3_GSP 5820, machine 1); a missing one is added with exactly those
--      values, an existing one is not touched. Their addresses are machine 1's TIPADDR row, which configure-local-server.ps1 sets.
--   2. The Battle Royale channel (TCHANNEL 50, server 50) has no container before phase 3, and TLoginSvr offers every TCHANNEL row
--      with a status other than 0: a player choosing it would be routed to a server that does not exist. It is switched off (status 0)
--      until phase 3 starts that server. The BoW server (30) has no TCHANNEL row.
-- Idempotent; no schema change. Restart the login, patch and control servers after applying (topology tables).
USE [TGlobal_gsp];
GO
SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF OBJECT_ID(N'dbo.TSERVER', N'U') IS NULL OR OBJECT_ID(N'dbo.TCHANNEL', N'U') IS NULL
    THROW 51078, 'TSERVER and TCHANNEL are required', 1;

IF NOT EXISTS (SELECT 1 FROM dbo.TSERVER WHERE bGroupID = 1 AND bServerID = 2 AND bType = 4)
    INSERT dbo.TSERVER (bGroupID, bServerID, bType, bMachineID, wPort, szName) VALUES (1, 2, 4, 1, 5819, 'TMAP2_GSP');
IF NOT EXISTS (SELECT 1 FROM dbo.TSERVER WHERE bGroupID = 1 AND bServerID = 3 AND bType = 4)
    INSERT dbo.TSERVER (bGroupID, bServerID, bType, bMachineID, wPort, szName) VALUES (1, 3, 4, 1, 5820, 'TMAP3_GSP');

UPDATE dbo.TCHANNEL SET bStatus = 0 WHERE bGroupID = 1 AND bChannel = 50 AND bStatus <> 0;
COMMIT;
GO
