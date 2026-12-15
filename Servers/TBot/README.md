# TBot — headless test client

A console "fake client" that drives the live server cluster end-to-end for automated testing:
**(optional) create account → login → reuse/create character → enter the first zone → walk around.**
No MFC/DirectX `TClient` needed.

It reuses the login server's wire toolkit (`TLogin.Protocol`: the asymmetric session cipher, packet
framing, `PacketWriter`/`PacketReader`, `Msg`/`Proto`) and adds the client-facing game-plane (`CS_MAP`)
packets the bot needs (`GamePackets.cs`).

## How it talks to the cluster

```
TBot ──CS_LOGIN plane──▶ login server (C++ TLoginSvr or .NET TLogin.Server, :4816)
     ◀── CS_START_ACK gives the game-server address
TBot ──CS_MAP plane────▶ game server (C++ TMapSvr; coordinates with TWorldSvr behind the scenes)
```

The cipher is asymmetric and **the same for both connections** (TMapSvr also marks client sessions
`SESSION_CLIENT` + `m_bUseCrypt`): send = XOR body+header then RC4 (outermost); recv = XOR only.
The map↔world handshake (`ENTERSVR → CHARINFO/ROUTE → CHARDATA → ENTERCHAR → CHECKMAIN → CONRESULT`)
runs server-side; the bot just waits for `CS_CHARINFO_ACK`, which carries the spawn `mapId`/position.

## Configure

Edit `appsettings.json` (or override on the command line with `--Bot:Key=Value`). Key settings:
`LoginHost`/`LoginPort`, `Account`/`Password`, `GroupId`/`Channel`, the `Char*` template (used only if
the chosen slot is empty), and the `Move*` params. `MoveSpeed` is hard-capped at 3.40 — the map server's
anti-cheat closes the session above that.

Accounts can't be made over the protocol. With `CreateAccount=true` and a `GlobalConnectionString`, TBot
inserts the account into `TGlobal_gsp.dbo.TACCOUNT_PW` (UPPER SHA-1 of `Password`) before logging in —
the same row the seed migration writes (`Database/migrations/001_seed_test_account.sql`).

## Run

```bash
cd Servers/TBot
dotnet run -- --Bot:LoginHost=192.168.1.37 --Bot:Account=test --Bot:Password=test123
# provision a fresh account first:
dotnet run -- --Bot:CreateAccount=true --Bot:Account=bot1 --Bot:Password=pw123 \
              --Bot:GlobalConnectionString="Server=localhost,11433;Database=TGlobal_gsp;User ID=sa;Password=...;TrustServerCertificate=True;Encrypt=False"
```

Prerequisites for a full run: a login server, **TWorldSvr**, and the **C++ TMapSvr** all running and
routed (restore the `.bak` DBs and run `Database/run-migrations.sh` for a local LAN setup).

## Scenario: two bots, every feature

`--Bot:Scenario=features` logs two accounts in side by side and drives party (invite, join, HP bars, loot type,
leader change, kick), mail (send, notify, list, open, take money, delete), hotkeys, bags and a far NPC-portal
teleport against the live cluster. Every reply is parsed the way TClient reads it and must be used up to its last
byte; every packet must decode with a valid checksum; after logout the saved rows (money, position, hotkeys, bag)
are checked in the DB. The characters' money, HP, position and test items are put back at the end.

```bash
dotnet run -- --Bot:Scenario=features --Bot:Account=tbot27 --Bot:Account2=tbot28 --Bot:Password=...               --Bot:Channel=1 --Bot:NoCrypt=false --Bot:MapNoCrypt=false               --Bot:GameConnectionString="Server=localhost,11433;Database=TGame_gsp;User ID=sa;Password=...;TrustServerCertificate=True;Encrypt=False"
```

Exit code 0 when every check passes.

## Scenario: castle (a real castle war)

`--Bot:Scenario=castle` (same arguments as `features`) plays a castle war on Chesed end to end. The database has no
guilds, so it inserts two (A chief of the defenders, B chief of the attackers) and **restarts the world container**
(`docker compose restart worldsvr`) so it loads them; it names them Chesed's sides (`CT_CASTLEGUILDCHG_REQ`), the
chiefs sign up, and the bots come in, carry, mount and knock off god balls, and the war ends on time — result, news,
save, reward mail, everyone sent out. Everything is put back after, and the world and map containers are restarted.
Needs the docker stack, and no fort war due in the next 3 minutes (castle sign-up closes once a fort's war comes first).

## Scenario: guild (a guild's life)

`--Bot:Scenario=guild` (same arguments) drives the map's guild relay against the live world: A (set to level 20)
founds "TbotGuild", invites B who accepts, opens the guild window, makes B vice-chief, gives a peerage; posts, edits
and removes a board article, contributes silver, tries a fame mark (refused: no guild points), puts a stack in the
guild cabinet (refused at guild level 1, then accepted once the test raises the cabinet size) and takes part back out,
opens the point log and PvP record; puts B out, posts a wanted ad that B applies to and A accepts, then disbands. A disbanded guild stays 7 days in the world, so the scenario deletes the guild rows and **restarts the
world container** at the end; the bots' level and guild-leave marks are put back.

A second part (`GuildTacticsScenario.cs`) needs a level-5 guild with money and PvP points, so it inserts "TbotTactics"
(A chief, 1 gold, 1000 points, 1 guild stat point, a run-out Battle Cry) and restarts the world to load it. A renews the
guild skill (300 PvP points), buys a level with the guild's stat point and casts it (the guild's cooldown comes back). A posts a mercenary ad, B applies and is taken (a
welcome letter), B leaves its contract (the guild is paid back), A invites B as a mercenary and B accepts, A fires B
(B gets its points and a letter with its pay); B joins the guild and A gives it 50 guild points; A buys a castle guard
post from the mercenary merchant (23100) with the guild's money. The contract, treasury and mails are checked in the
database. Then everything is removed, the bots' PvP points are restored, and the world **and the map** are restarted (the
bought guards go with the map). The first part also checks the founder's 10 guild skills, the second the guild falling a
level when a member joins below its level's minimum. 59 checks in all.

## Scenario: channelmail (mail between map servers, issue #16)

`--Bot:Scenario=channelmail` (two bots: `--Bot:Account`, `--Bot:Account2`, `--Bot:Password`, `--Bot:GameConnectionString`, `--Bot:ChannelPorts`;
use dedicated accounts such as `tbotml1`/`tbotml2` that already have a character) puts A on channel 1 (server 1) and B on channel 2 (server 2).
A sends B a package mail with a backpack item and money (`CS_POSTSEND_REQ`); B is told once (`CS_POSTRECV_ACK`, the packet behind the client's
new-mail notice), lists and opens it, takes the item and money (`CS_POSTGETITEM_REQ`), a second take gets nothing, and the mail is deleted. Then B
sends A one the other way. A sends B a cash-shop present, whose letter is a server letter on the Wolverine queues (`DeliverServerMail` on any
node, then `MailDelivered` to the World): B is told once, and the queues, dead letters, handled envelopes and `TOperatorPostOperation` receipts
are checked. B logs out; A sends B a mail with an item and a second present while it is offline, and B logs in on channel 3 and finds both in
its mailbox. Items and money must move once (checked in the database after logout) and both characters' `TCharacterSaveFence` and
`TCharacterSaveQueue` rows must drain. The test gives A 1000 cash (`TCASHTESTTABLE`); everything it creates is removed and the money put back. 42 checks.
The .NET map sends no `CS_POSTINFO_ACK` at login (the C++ map does), so the scenario only reports that.

Fixtures are item rows with fixed ids in backpack slots 10 (A and B) and 11 (A); the scenario refuses to start (exit 2) if one of those slots or ids is taken, and removes only those rows and the rows the server made from them (item ids above the highest one before the run), never the characters' own items. Wolverine's handled envelopes are purged after their retention time, so the run counts its own `DeliverServerMail` and `MailDelivered` envelopes by id (ids not there before the run) instead of comparing totals; the delete of each mail is sent only after the receiver's take is saved, because the map drops a delete without an answer while a mail operation of that character is unapplied.
A new character also gets a reserved letter (`TRESERVEDPOST`, a scam notice with an item) that the world delivers on a later minute tick; the
scenario waits until none is pending for either bot, so it cannot land in the middle of a run.

## Scenario: mailtake (taking a mail's contents again and again)

`--Bot:Scenario=mailtake` (same arguments as `channelmail`; `--Bot:MailTakeRounds`, default 50) passes one item and 5 copper back and forth between A
(channel 1) and B (channel 2). The receiver opens each mail and sends three `CS_POSTGETITEM_REQ` back to back without waiting. Exactly one must
succeed (the others are refused with POST_INTERNAL while the first take's save record is unapplied, or POST_NOITEM/POST_NOTFOUND), with one money
and one item notice. After the save fence and queue drain, SQL must hold the item once in the receiver's bag, none in a mail, and the money as
the sends and the single take add up to; then the mail is deleted and none may be left.

## Scenario: social (friends, messenger, block list, soulmates)

`--Bot:Scenario=social` (same arguments) needs no restart. A asks B to be friends; A makes a friend group, puts B in it,
renames it and deletes it (refused while B is in it). They talk in the messenger; B leaves and A's next line brings B
back. Then B blocks A: the friendship breaks, A's whisper, trade, duel and party invite are refused, and B can't ask A to
be friends. B logs in again: its block list comes back, and A is not told B came online. B unblocks A and the whisper
gets through again. Last, A searches for a soulmate (finds B, pays the level's fee, saved in `TSOULMATETABLE`), ends the
bond and must wait a day. The bots' friend, group, block-list and soulmate rows and A's money are put back. 37 checks.

## Scenario: corps (four bots: parties at war, member recall)

`--Bot:Scenario=corps` also needs `--Bot:Account3` and `--Bot:Account4` (same country). A and B, then C and D, make
parties (each newcomer is shown its party as a squad). A asks C to form a corps; A's order reaches all four, C's HP report
reaches its party and A (not B). A hands command to C's party, and C takes A's party out, which ends the corps. Then a
recall: D's answer for B is ignored, B's yes brings B to A (A's Evocation Scroll is used), and C's Scroll of Teleportation
takes C to A. The scrolls and B's and C's positions are put back. 14 checks.

## Scenario: auction (the auction house)

`--Bot:Scenario=auction` (same arguments as `features`) uses the Craxion auctioneer (NPC 20841). A puts a sword up (2%
of the direct price paid), B finds it, bids and can't bid over itself, and A cancels: A gets the sword back by mail, B its
bid. A puts a second sword up and B buys it at the direct price: A is paid less 3% by mail, B gets the sword by mail. A
third lot with no time and no bidder ends on its own and goes back to A. Needs migration 020 (`TSaveTax` overflowed on
the baseline's tax totals). The swords, letters, lots and both bots' money are put back. 15 checks.

## Scenario: minigame (gamble, magic shop, soul lottery, rock-paper-scissors)

`--Bot:Scenario=minigame` (same arguments; only A plays) has its gamble fee quoted at Naria (22228) and gambles a sealed potion
(6704, gamble level 40: 2842 copper) that always turns into another (8614) — the change chance needs a real NPC id, as in the
C++. A buys a sabre at the magic shop (NPC 26319, 10 000 copper, 3 days), asks for the soul lottery with an empty bar (no
answer), then plays rock-paper-scissors with tickets (9416) until it wins once and cashes out: 2 silver by the operator's mail.
The potion, sabre, tickets, letter and A's money are put back.

A second part (`MinigameKillScenario.cs`) fights on the field by spawn 4200. A is set to level 1 and kills level-2 monsters
(770) until its soul bar is full, then draws the soul lottery. A and B form a lottery party; monster 770's drop of item 9407 is
made sure (its `TMONITEMCHART` odds raised, the map restarted to load it). A takes two drops: B says no the first time (A gets
it at once) and nothing the second (the corpse's AI draws after its 15 seconds). The odds, A's level, exp and skill points,
both positions and the drawn items are put back, and the map restarted again. 30 checks in all.

## Scenario: drops (monster drops with the real chart)

`--Bot:Scenario=drops` (same arguments; only A) puts A by spawn 4200 (map 0) and kills up to 20 level-2 monsters (770). Their
drop rows are almost all ranged (no item: a random one of the row's group, drop levels and id range), so the run checks that
items drop, that each fits one of the monster's rows (checked against `TITEMCHART`), and that the first one, taken, is saved
after logout. Nothing is changed in the charts. The item and A's position are put back. 4 checks.

## Scenario: events (the operator's events)

`--Bot:Scenario=events` (same arguments; only A) pushes events to the world the way the control tool does (`WorldTool`:
`CT_EVENTUPDATE_REQ`, `CT_EVENTMSG_REQ`, `SM_EVENTQUARTER_REQ`). A (set to level 5) stands by spawn 4200 and kills a monster 770
for its plain exp; a 100% exp event doubles the next kill's exp, and it is plain again once the event ends. A monster-regen event
places a 770 next to A, and its end kills it. An event message reaches A as a world chat line, and the lucky-ticket draw is shown.
Every event is ended and A's level, exp and position are put back. 6 checks.

## Scenario: balance (the kingdom balance)

`--Bot:Scenario=balance` (same arguments) logs A in: its character info comes with the operator's world chat line on the kingdom
balance. A's war-balance window gets no answer — the window counts levels 130 and up, and this game's level chart stops at 125
(the C++ does the same). After the world's next minute tick (up to a minute), B logs in and its line counts A and B, both
Craxion ("Derion" 100%, stage 3). Nothing is changed in the database. 3 checks.

## Scenario: heroes (a fort's hero)

`--Bot:Scenario=heroes` (same arguments) gives the test guild "TBotBlue" (A its chief) fort 1, its next defence in three days,
and **restarts the world and the map** to load it. A reads the hero list (the forts, then the castles), is refused for fort 2
(not its guild's), and names B the fort's hero: saved in `TLOCALTABLE` and shown in the list once the world has told the map.
Needs migration 021 (`THeroSelect` read a missing `TCHARTABLE_PW`). The fort table and the guild are put back and the world and
the map restarted again. 5 checks.

## Scenario: arena (two against two)

`--Bot:Scenario=arena` (needs `--Bot:Account3/4`) puts the four bots by the 3-against-3 arena (map 0, NPC 26156). A and B make
a party, C and D another. A signs up (50 000 copper), then C: the arena is ready, and a minute later the battle starts — a hit
before that does nothing. A and B bring C and D down: C's side is sent out, and A gets the fee by mail. The info window shows
A's side, the ranking answers, and A gives up the waiting arena — out, with the fee back by mail. Positions, money, HP and the
letters are put back. Takes about two minutes. 15 checks.

## Scenario: tournament (the windows)

`--Bot:Scenario=tournament` (same arguments; only A) asks for the tournament schedule (the world's real steps, relayed by the
map), then for the sign-up window — answered as the world's step allows (sign-up info, party list or match list) — and is
refused when signing up for an entry that does not exist. Nothing is written. 3 checks. The matches (batch S6e-2) follow the
world's step clock, days apart, so they are covered by the map's unit tests (`TournamentMatchTests`), not live.

## Scenario: battlequeue (the BoW and BR queues)

`--Bot:Scenario=battlequeue` (A and B) asks to join the BoW queue, leaves it, and asks to join the BR queue: each is answered with
the world's verdict (outside the sign-up time, a refusal) — except BoW when it is off (no `TBOWSETTINGSCHART` row): then, as in the
C++, joining it is not answered, while leaving still is (it is also the BR queue's). A invites B into a BR team: B gets the invite with A's name and refuses,
which comes back to A; inviting someone who isn't online is answered "not found". Nothing is written. 6 checks.

## Scenario: itemleftovers (falls, act items, medals, waste refine, rewards)

`--Bot:Scenario=itemleftovers` (A and B) takes a real act item, medal package, refine stone and special box from the charts. A falls
(B sees it) and is refused when reporting B's fall; A sets off the act item (B sees the cast), uses a medal package (its medals go
up), turns the stone into its item, and opens the box's rewards window. The items are put in A's backpack before and removed after,
with A's HP and medals put back. Stop-the-clock spends cash, so it is left to the unit tests. 6 checks.

## Scenario: cashshop (the cash shop)

`--Bot:Scenario=cashshop` (A and B) gives A's account 1000 cash in the test balance (`TGLOBAL_GSP.TCASHTESTTABLE`) and picks the
cheapest shop item that may go to a cabinet. A sees the balance in the shop, buys the item (the cash goes down, the item is in A's
cabinet), takes it out into a backpack slot and puts it back in, buys cabinet time, sends B a present (B's cabinet has it, B gets a
letter) and is refused with no cash left. Needs migration 022. Afterwards the balances, A's cabinet time, the new cabinet rows, the
item and B's letters are put back; it refuses to run if a bot account already has a cash row. 8 checks.

## Scenario: gm (the GM tools)

`--Bot:Scenario=gm` (A and B) makes A's character an operator (`TOPERATORTABLE`) and restarts the map to load it. B is refused a
chat ban (not an operator); A bans B's chat (B's chat is held back with the time left) and lifts it; A gives B the letter-only
gift 3 (B gets the letter, A the result); A moves next to B (through the world) and to a spot; the admin tool's line
(`CT_CHARMSG_ACK`) and event help message (`CT_HELPMESSAGE_REQ`) reach B. Afterwards the operator row, help message 3, B's letters
and the gift log are put back and the map restarted again — so don't run it while someone is playing. 8 checks.

## Scenario: channel (a real channel change, issue #16)

`--Bot:Scenario=channel` (one bot: `--Bot:Account`, `--Bot:Password`, `--Bot:GameConnectionString`; the account needs a character that is
not in the game) changes channel 1 → 2 → 1 → 3 against the live map servers the way the client does (`Bot.ChangeChannel`, TClient
CSHandler.cpp): `CS_CHGCHANNEL_REQ`; the channel is taken from `CS_BEGINTELEPORT_ACK` and must be the requested one before anything is
connected; on `CS_ADDCONNECT_ACK` a connection to each server not yet connected, each with its own `CS_CONNECT_REQ`; on `CS_CONNECT_ACK`
`CS_CONREADY_REQ` on the connection of each server id it lists (the new server must be listed); on `CS_SHUTDOWN_ACK` a `CS_DISCONNECT_REQ`,
after which the old server must close the connection (the bot does not close it). Each server's port comes from `Bot:ChannelPorts`
(`appsettings.json`: 1 → 5816, 2 → 5819, 3 → 5820, what docker compose publishes). A test item is put in the character's backpack (slot 10)
and moved one slot on every server; the new server can only move it if it read the old server's save back from SQL, so each move proves the
save-before-reload. After each change the character's rows in `TCharacterSaveFence` and the `TCharacterSaveQueue` records they fence must
drain, and after logout the item must be in the database once, in its last slot. The test item is removed afterwards. Needs the character's
backpack to have free slots 10-14 and the world and all three map servers running. 12 checks.

Port byte order: the server sends the port in `CS_ADDCONNECT_ACK` in host order, as the C++ relay does, and the real client keeps the raw value
in `sin_port` and applies `htons` when it sends `CS_CONNECT_REQ`. The bot connects with the value as it is; this is not checked against the real
client.

## Scenario: restart (MapWorker hard-kill restart round trip, issue #55)

`--Bot:Scenario=restart` (one bot: `--Bot:Account`, `--Bot:Password`, `--Bot:GameConnectionString`,
`--Bot:ChannelPorts:1`; run from the repository root) proves save recovery through a real mapsvr restart:
phase 1 moves a test backpack item one slot (slot 10 → 11) and waits for the tick's journal flush, then the
scenario SIGKILLs the `araz-mapsvr` container (`docker kill` — no graceful save) while the bot is online,
starts it again (`docker compose up -d mapsvr`), and phase 2 logs the same character back in (first attempt
can race the killed session's cleanup in the World, so Enter is retried) and moves the item again
(11 → 12) — only possible if the restarted server read the journaled move back from SQL. After the
phase-2 logout the item must be in the database once in its last slot with the save fence/queue drained.
The test item is removed afterwards. The character must not already be logged in, and its backpack
slots 10–12 must be free of item 101 (cleanup deletes every item-101 row on that character). Don't run
it while someone is playing on channel 1. 10 checks.

## Scenario: stress (hundreds of bots)

`--Bot:Scenario=stress` runs `StressCount` bots in one process, each on its own thread and account
(`StressPrefix` + number, created up front), ramped in at `StressRampPerSec`. Each bot does the normal flow
(login → create char → enter the map → walk `MoveDurationSec`), on a square of a different radius (20..`StressMaxRadius`)
so the crowd spreads over several cells — set `StressMaxRadius=20` to pack everyone into the same cells.

Every 5 s it prints how many bots are connecting / in world / done / kicked / failed, plus the map server's RSS and CPU
(read from `/proc/1` inside the `StressDockerContainer`, default `araz-mapsvr`; empty = don't sample). The summary gives
login and enter latency (p50/p95/max), kicks with the socket error, and failures grouped by message.

```bash
TBot.exe --Bot:Scenario=stress --Bot:StressPrefix=st --Bot:StressCount=400 --Bot:MoveDurationSec=90 \
  --Bot:Password=... --Bot:CreateAccount=true --Bot:GlobalConnectionString="...TGlobal_gsp..." \
  --Bot:Class=3 --Bot:Country=4 --Bot:Hair=4 --Bot:Face=5 --Bot:Channel=1 --Bot:NoCrypt=false --Bot:MapNoCrypt=false
```

Use a **new prefix every run**: an account that was in the world logs in as "Duplicate" until the servers restart.
Exit code 0 when every bot completed its walk.

## Tests

`TBot.Tests` verifies the new wire format **without a live server** by pairing the bot's `ClientCipher`
with the repo's server `SessionCipher`: a `CS_MOVE_REQ` the bot encodes decrypts cleanly server-side, a
server-encoded `CS_CHARINFO_ACK` parses to the right spawn, and the connect checksum matches.

```bash
dotnet test TBot.Tests/TBot.Tests.csproj
```

## Scope

Minimal single-bot proof-of-concept. The `BotConnection`/`ClientCipher`/`BotRunner` split leaves room to
spawn many bots later for load/smoke testing.
