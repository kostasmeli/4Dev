# Real-client verification checklist

Work top to bottom; tick items off in the linked issue. Log failures with repro
steps + server log excerpts — a failing item is a bug report, not a skip.
(§7's x64 build and §2's GM/Happy/WEB items are explicitly *not* yet verified
even at build/manual level; everything else is unit/SQL-verified.)

Prep: stack up (`docker compose up -d`), client built/deployed
([Game client](client.md)), fresh test characters per country (creation starts
level 1, neutral). GM/Happy access per [GM and operators](../admin/gm-and-operators.md).

## 1. Basic journey with restart persistence (issue #1)

- [ ] Create character (each country), starter area, first quests complete.
- [ ] Movement, portals between maps; leave/re-enter map.
- [ ] Combat: melee/ranged/caster basics, skills, death and revival.
- [ ] Regen, rest, level-up (EXP bar, soul bar).
- [ ] Inventory: equip, use consumable, stack split, drop to ground.
- [ ] Logout → login: character, inventory, quest progress, position, mail
      all survive. Repeat after Map restart mid-session.
- [ ] Pet/companion persistence (#55): summon companion, logout → login and
      Map restart mid-session; companion state and saved data survive exactly
      once (no duplication, no loss).
- [ ] Child-chain checkpoint (#55): complete a quest whose completion fires
      child quests (Mission/Complete/GiveItem chain), then immediately
      logout → login; children activated exactly once, parent completion not
      duplicated.

## 2. Feature sweep (issue #2 — full enumerated list)

- [ ] Channel changes work from the client (see also §6).
- [ ] Skill weapon/ammo/consumable rules enforced.
- [ ] Active-effect skill prerequisites (e.g. skill 201 → 200).
- [ ] Equipment wear and item-triggered skills.
- [ ] Lifedrain / reflected damage via World.
- [ ] Monster HP recovery and damage credit.
- [ ] Chat routing (near/whisper/party/guild/tactics/corps/announce).
- [ ] TMS private chat reopen/invite.
- [ ] Secondary party monster rewards / hunt objectives.
- [ ] Doppelganger appearance and copied skills.
- [ ] Client-visible inventory capacity (migration 047).
- [ ] Loot announcement per pickup mode (relog + each mode).
- [ ] Dianna quest 8007 turn-in at Karl (20012).
- [ ] Welcome mail on first entry (custom, migration 048).
- [ ] Gor training / portals / Moray / Marka (migrations 057–061).
- [ ] Shops: buy/sell, repair, refine, gamble entry points.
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

Two clients in one party; kill a monster and loot with the member who is NOT
the chief, single item and take-all, in each mode (`Free, Hunter, Lottery,
Chief, Order`):

- [ ] **Free:** taker gets the item; other member sees the party loot message.
- [ ] **Hunter:** non-top-damage member gets "no permission"; the hunter loots.
- [ ] **Lottery:** roll prompt appears for the other member; winner gets the
      item. (A winner present but not `InGame` — loading/mid-handoff — or
      without a main session forfeits and the item stays on the corpse; an
      `InGame` winner on another Map relays via World instead.)
- [ ] **Chief:** item lands in the chief's bags; with chief's bags full, chief
      gets "inventory full" and the item stays on the corpse.
- [ ] **Order:** consecutive items alternate between the members.
- [ ] Every mode: taker's loot window and inventory refresh, nothing stuck.
- [ ] Logout/login persistence of every received item.

## 5. Restored regional content playthrough

- [ ] Type-8 spawn-objective missions (087 set): the objective stores the
      monster chart/kind id and counts **anchor-proximate** same-kind kills
      (stay near the objective anchor; remote party relays get no credit) —
      counts advance on local kills.
- [ ] Routing drop helpers (prob-20 precedent) actually drop quest items.
- [ ] Boss spawns 27757/27747 present and killable; slice chains completable.
- [ ] Regional portals (064) land correctly (heights are substitute data —
      expect possible fall/adjustment; report offsets).

## 6. Channel/topology (issue #16; restart scenario also covers #55 mechanics)

- [ ] Channel change between Map servers keeps character state.
- [ ] Hard-kill a Map server mid-session (`docker kill araz-mapsvr`), then
      **restart the container**, then reconnect: no lost character/quest
      state (scenario already automated with TBot; confirm with the real
      client). Note this is safe only while nobody is playing on channel 1.

## 7. x64 client build

- [ ] `msvc-x64` build past the login screen: character select, in-game
      movement/combat for a short session (x64 gameplay is unverified;
      x86 remains the `-Deploy` default until this passes).
