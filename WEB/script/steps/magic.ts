// Magic-option catalog for the Happy item editor: TITEMMAGICCHART (the server's rules) + TItemMagic.tcd (the client's names).
import fs from "node:fs";
import path from "node:path";
import { prisma } from "../db/client";
import { parseMagicNames } from "../lib/tcd";
import { GAME_FILES, PUBLIC } from "../paths";

export interface MagicOption {
  id: number;
  /** Client name from TItemMagic.tcd, or "Option #N" when the client has none. */
  name: string;
  /** wMaxValue and bRvType: with the item's revision they turn a stored value into the in-game number (Item.MagicValue). */
  maxValue: number;
  rvType: number;
  /** Largest value the server accepts: max(wRareBound, wMaxBound), the bounds MakeItemMagicValue rolls up to. */
  max: number;
  /** Item kinds (TITEMCHART.bKind, 1..25) the option may appear on: dwKind bit kind-1, as MagicsByKind in the Map server. */
  kinds: number[];
  excl: number; // bExclIndex: two options with the same non-zero value cannot share an item
  rare: number; // bIsRare
  magic: number; // bIsMagic
  optionKind: number; // bOptionKind: blocks upgrade level / gem on the item
}

interface ChartRow {
  bMagic: number;
  dwKind: number;
  bIsMagic: number;
  bIsRare: number;
  bExclIndex: number;
  wMaxValue: number;
  bRvType: number;
  bOptionKind: number;
  wRareBound: number;
  wMaxBound: number;
}

const MAX_KIND = 25; // MapService/GameDatabase: for k in 1..25

export async function buildMagic(): Promise<{ options: MagicOption[]; named: number }> {
  const rows = await prisma.$queryRaw<ChartRow[]>`
    SELECT bMagic, dwKind, bIsMagic, bIsRare, bExclIndex, wMaxValue, bRvType, bOptionKind, wRareBound, wMaxBound
    FROM TITEMMAGICCHART WHERE bMagic <> 0 ORDER BY bMagic`;
  const names = parseMagicNames(GAME_FILES.magic);
  if (names.remaining !== 0) throw new Error(`TItemMagic.tcd: ${names.remaining} unread bytes`);
  let named = 0;
  const options = rows.map((r): MagicOption => {
    const id = Number(r.bMagic);
    const dwKind = Number(r.dwKind);
    const n = names.map.get(id);
    if (n) named++;
    const kinds: number[] = [];
    for (let k = 1; k <= MAX_KIND; k++) if ((dwKind >>> 0) & (1 << (k - 1))) kinds.push(k);
    return {
      id,
      name: n || `Option #${id}`,
      maxValue: Number(r.wMaxValue),
      rvType: Number(r.bRvType),
      max: Math.max(Number(r.wRareBound), Number(r.wMaxBound)),
      kinds,
      excl: Number(r.bExclIndex),
      rare: Number(r.bIsRare),
      magic: Number(r.bIsMagic),
      optionKind: Number(r.bOptionKind),
    };
  });
  return { options, named };
}

export function writeMagic(options: MagicOption[]): void {
  fs.mkdirSync(PUBLIC, { recursive: true });
  fs.writeFileSync(path.join(PUBLIC, "magic.json"), JSON.stringify(options));
}
