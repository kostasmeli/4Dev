-- 069_auction_buydirect_bidder_scope (issue #62)
--
-- The inherited TAuctionBuyDirect dropped the lot's best bidder with
--   DELETE TAUCTIONBIDDER WHERE dwCharID = @dwDropBidder
-- which has no auction filter: buying lot A wiped that bidder's winning bids on every other lot too, and only lot A's
-- bid was refunded, so the escrowed money for the other lots was destroyed when they ended. The delete also ran before
-- the RETURN 7 count check (no transaction), so a rejected buy still removed the bidder without a refund.
--
-- This keeps the proc's signature, return codes, outputs and tax, scopes the delete to the bought lot and checks the
-- count before any write. Functional defect fix, not a publisher balance change.
--
-- Idempotent: CREATE OR ALTER.
USE [TGame_gsp];
GO

CREATE OR ALTER PROCEDURE [dbo].[TAuctionBuyDirect]
    @wNpcID         SMALLINT,
    @dwAuctionID    INT,
    @dwCharID       INT,
    @bBuyCount      TINYINT,
    @dlBidPrice     BIGINT,
    @dwSeller       INT         OUTPUT,
    @szSeller       VARCHAR(50) OUTPUT,
    @dwDropBidder   INT         OUTPUT,
    @szDropBidder   VARCHAR(50) OUTPUT,
    @dlDropBidPrice BIGINT      OUTPUT
AS
/* RETURN 3: invalid auction, 4: same account, 7: invalid item count, 9: invalid character */
    DECLARE @bCount         TINYINT
    DECLARE @dlID           BIGINT
    DECLARE @bCountry       TINYINT
    DECLARE @dwSellerUserID INT
    DECLARE @dwBidderUserID INT

    SET @szDropBidder = ''
    SET @dwDropBidder = 0
    SET @dlDropBidPrice = 0

    SELECT @dlID = dlItemID FROM TAUCTIONTABLE WHERE dwAuctionID = @dwAuctionID
    IF (@@ROWCOUNT = 0)
        RETURN 3

    SELECT @bCountry = bCountry, @dwBidderUserID = dwUserID FROM TCHARTABLE WHERE dwCharID = @dwCharID
    IF (@@ROWCOUNT = 0)
        RETURN 9

    SELECT @dwSeller = T.dwCharID, @dwSellerUserID = T.dwUserID, @szSeller = T.szName
    FROM TAUCTIONTABLE AS A INNER JOIN TCHARTABLE AS T ON A.dwCharID = T.dwCharID WHERE A.dwAuctionID = @dwAuctionID
    IF (@@ROWCOUNT = 0)
        RETURN 9

    IF (@dwSellerUserID = @dwBidderUserID)
        RETURN 4

    SELECT @bCount = bCount FROM TITEMTABLE WHERE dlID = @dlID
    IF (@bBuyCount > @bCount)
        RETURN 7

    IF EXISTS (SELECT dwCharID FROM TAUCTIONBIDDER WHERE dwAuctionID = @dwAuctionID)
    BEGIN
        SELECT @szDropBidder = C.szName, @dwDropBidder = A.dwCharID, @dlDropBidPrice = A.dlBidPrice
        FROM TAUCTIONBIDDER AS A INNER JOIN TCHARTABLE AS C ON A.dwCharID = C.dwCharID WHERE A.dwAuctionID = @dwAuctionID

        DELETE TAUCTIONBIDDER WHERE dwAuctionID = @dwAuctionID AND dwCharID = @dwDropBidder
    END

    IF (@bBuyCount = @bCount)
        DELETE TAUCTIONTABLE WHERE dwAuctionID = @dwAuctionID
    ELSE
        UPDATE TITEMTABLE SET bCount = @bCount - @bBuyCount WHERE dlID = @dlID

    -- the tax, as before
    DECLARE @dwTex INT
    SET @dwTex = @dlBidPrice * @bBuyCount * 0.03
    EXEC TSaveTax 0, @bCountry, @wNpcID, @dwTex

    RETURN 0
GO
