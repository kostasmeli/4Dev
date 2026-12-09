-- Durable receipt for SQL-queued player mail operations (issue #63: send, take, pay a bill).
-- The Map journals a version-5 character save record (snapshot + item ops + one mail operation) and applies the
-- operation behind a row here, so a replay after a crash or a lost connection never runs the procs twice.
-- Receipts are kept after the mail is collected or deleted. Schema only; no data changes.
-- Drain the Map save queue before deploying the Map image that writes version-5 records.
USE [TGame_gsp];
GO
SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF OBJECT_ID(N'dbo.TPostOperation', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.TPostOperation(
        OperationId uniqueidentifier NOT NULL CONSTRAINT PK_TPostOperation PRIMARY KEY,
        CharId int NOT NULL,
        Kind tinyint NOT NULL,
        PayloadHash char(64) NOT NULL, -- SHA-256 of the operation content, stamped when the Map created it
        Result int NOT NULL,
        PostId int NOT NULL CONSTRAINT DF_TPostOperation_PostId DEFAULT 0,
        NewId int NOT NULL CONSTRAINT DF_TPostOperation_NewId DEFAULT 0,
        Sender varchar(50) NOT NULL CONSTRAINT DF_TPostOperation_Sender DEFAULT '',
        RecvName varchar(50) NOT NULL CONSTRAINT DF_TPostOperation_RecvName DEFAULT '',
        Title varchar(256) NOT NULL CONSTRAINT DF_TPostOperation_Title DEFAULT '',
        CompletedAt datetime2 NOT NULL CONSTRAINT DF_TPostOperation_CompletedAt DEFAULT SYSUTCDATETIME(),
        CONSTRAINT CK_TPostOperation_Kind CHECK (Kind IN (1, 2, 3))
    );
END;
COMMIT;
GO
