# Architecture overview

The game client connects only to Login and then Map; World, Control and SQL Server sit behind them
inside Docker.

```mermaid
flowchart TB
    client["TClient.exe<br/>game client on your PC"]
    happy["Happy console<br/>operator desktop tool"]
    subgraph docker["Docker Compose (project araz, ports bound to 127.0.0.1)"]
        login["loginsvr :4816<br/>accounts, characters, 2FA"]
        map["mapsvr :5816<br/>the game world"]
        control["controlsvr :3615<br/>monitoring, GM relay"]
        mail["mailpit :8025<br/>catches 2FA email"]
        world["worldsvr :3816<br/>parties, guilds, chat, mail"]
        patch["patchsvr :3716<br/>launcher version check"]
        sql[("mssql :11433<br/>TGlobal_gsp + TGame_gsp")]
    end
    client -- "1. log in" --> login
    client -- "2. play" --> map
    happy -- "operator login" --> control
    login -- "SMTP over TLS" --> mail
    map <-- "TLS" --> world
    control -- "mTLS" --> map
    control -- "mTLS" --> world
    login & map & world & control & patch --> sql
```

- **Login** checks the account (and the email code when 2FA is on), lists characters and hands the
  client the Map address from the topology tables.
- **Map** runs the world for one server group. It talks to **World** over TLS for anything spanning
  players: parties, guilds, chat routing, wars and mail notifications.
- **Control** connects out to World and Map with mutual TLS to monitor them and relay GM commands.
  Operators reach it only through the Happy console.
- **Patch** answers the launcher's version check; local patch downloads are not configured.
- Every server reads and writes **SQL Server** through the original stored procedures. Mail between
  Map and World also runs through SQL queues (WolverineFx), not a message broker.
- **mssql-importer** runs once per `docker compose up`: restores the backups if needed, applies
  migrations, then exits.
- Client-to-server traffic uses the original 4Story binary protocol; the Control manager link is
  plaintext.

See [Services](services.md) and [Database](database.md) for details.
