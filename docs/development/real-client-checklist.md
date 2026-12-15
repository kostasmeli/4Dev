# Real-client verification checklist

Everything below is implemented and unit/SQL-verified but **not yet verified in the
real client**. Work top to bottom; tick items off in the linked issue. Log failures
with repro steps + server log excerpts — a failing item is a bug report, not a skip.

Prep: stack up (`docker compose up -d`), client built/deployed
([Game client](client.md)), fresh test characters per country (creation starts
level 1, neutral). GM/Happy access per [GM and operators](../admin/gm-and-operators.md).

## 1. Basic journey with restart persistence (issue #1)

- [ ] Create character (each country), starter area, first quests complete.
- [ ] Movement, portals between maps; leave/re-enter map.
- [ ] Combat: melee/ranged/caster basics, skills, death and revival.
- [ ] Regen, rest, level-up (EXP bar, soul bar).
- [ ] Inventory: equip, use consumable, stack split, drop to ground.
- [ ] Logout → login: character, inventory, quest progress (#55 acceptance),
      position, mail all survive. Repeat after Map restart mid-session.

## 2. Feature sweep (issue #2)

- [ ] Shops: buy/sell, repair, refine, gamble entry points.
- [ ] Crafting/recipe flow; companion summon/dismiss/revive.
- [ ] Mail: operator mail, quest SendPost mail arrival + collect.
- [ ] Guild create/join basics, friend list, ignore list.
- [ ] GM commands (`/tppos`, `/tp`, `/cmgift`, `/chatban`) — not yet tried in game.
- [ ] Happy console end-to-end (login, audit log, grant item).
- [ ] WEB item browser loads against the local stack.

## 3. Multi-client (issue #3)

- [ ] Two clients same party: shared EXP, party chat.
- [ ] Trade window both directions (item + gold).
- [ ] Guild panel with two members; guild notice.
- [ ] PvP duel / war-region flagging basics with two clients.

## 4. Party loot modes (issue #51)

- [ ] Free-for-all, round-robin, master looter, highest-level-need
      participation orders take effect on kill (incl. the
      lottery-winner-leaves-forfeits rule).
- [ ] Kill observed on channel 1 and channel 2 Map servers.

## 5. Restored regional content playthrough

- [ ] Term-21 spawn-instance missions (087 set): kill counts advance.
- [ ] Routing drop helpers (prob-20 precedent) actually drop quest items.
- [ ] Boss spawns 27757/27747 present and killable; slice chains completable.
- [ ] Regional portals (064) land correctly (heights are substitute data —
      expect possible fall/adjustment; report offsets).

## 6. Channel/topology (issues #16/#55)

- [ ] Channel change between Map servers keeps character state.
- [ ] Hard-kill a Map server mid-session (`docker kill araz-mapsvr`):
      reconnect, no lost character/quest state (scenario already automated
      with TBot; confirm with the real client).

## 7. x64 client build

- [ ] `msvc-x64` build past the login screen: character select, in-game
      movement/combat for a short session (x64 gameplay is unverified;
      x86 remains the `-Deploy` default until this passes).
