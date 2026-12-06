// Item list + names + stats, read from SQL Server (TITEMCHART) via Prisma.
import { prisma } from "./client";

export interface DbItem {
  id: number;
  type: number;
  kind: number | null;
  name: string;
  level: number | null;
  price: number | null;
  dura: number | null;
  refine: number | null;
  stack: number | null;
  attrId: number | null;
  slotId: number | null;
  classId: number | null;
  useValue: number | null;
  useTime: number | null;
  // The server's own rules for the Happy item editor (MapService.ItemGrant.cs reads these columns).
  canGrade: number;
  canMagic: number;
  canRare: number;
  /** TITEMCHART fRevision, fMRevision, fAtRate, fMAtRate: the server's ItemTemplate.Revision[0..3] (scales magic option values). */
  revision: number[];
}

export async function getItems(): Promise<Map<number, DbItem>> {
  const rows = await prisma.titemChart.findMany({
    select: {
      wItemID: true,
      bType: true,
      bKind: true,
      szNAME: true,
      bLevel: true,
      fPrice: true,
      dwDuraMax: true,
      bRefineMax: true,
      bStack: true,
      wAttrID: true,
      dwSlotID: true,
      dwClassID: true,
      wUseValue: true,
      wUseTime: true,
    },
    orderBy: { wItemID: "asc" },
  });

  // bCanGrade/bCanMagic/bCanRare are not in the minimal Prisma model; read them raw instead of regenerating the client.
  const flags = await prisma.$queryRaw<{ wItemID: number; bCanGrade: number; bCanMagic: number; bCanRare: number; fRevision: number; fMRevision: number; fAtRate: number; fMAtRate: number }[]>`
    SELECT wItemID, bCanGrade, bCanMagic, bCanRare, fRevision, fMRevision, fAtRate, fMAtRate FROM TITEMCHART`;
  const flagById = new Map(flags.map((f) => [Number(f.wItemID), f]));

  const map = new Map<number, DbItem>();
  for (const r of rows) {
    map.set(r.wItemID, {
      id: r.wItemID,
      type: r.bType,
      kind: r.bKind,
      name: (r.szNAME ?? "").trim(),
      level: r.bLevel,
      price: r.fPrice != null ? Math.round(r.fPrice) : null,
      dura: r.dwDuraMax,
      refine: r.bRefineMax,
      stack: r.bStack,
      attrId: r.wAttrID,
      slotId: r.dwSlotID,
      classId: r.dwClassID,
      useValue: r.wUseValue,
      useTime: r.wUseTime,
      canGrade: Number(flagById.get(r.wItemID)?.bCanGrade ?? 0),
      canMagic: Number(flagById.get(r.wItemID)?.bCanMagic ?? 0),
      canRare: Number(flagById.get(r.wItemID)?.bCanRare ?? 0),
      revision: (() => {
        const f = flagById.get(r.wItemID);
        return [f?.fRevision, f?.fMRevision, f?.fAtRate, f?.fMAtRate].map((v) => Number(v ?? 0));
      })(),
    });
  }
  return map;
}
