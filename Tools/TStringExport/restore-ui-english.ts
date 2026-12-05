// Reverse of localize-ui.ts: copies English captions/tooltips from an older TClientCmd.tif into the
// CURRENT one, matched by control path (frame/shared list, control ID, nth sibling with that ID).
// Every non-text field and the structure are verified identical afterwards.
import fs from 'node:fs';
import { parseTif, writeTif, type TifNode } from '../UiEditor/src/tif/tif.ts';

const [englishFile, currentFile, destination, reportFile] = process.argv.slice(2);
if (!reportFile) throw new Error('Usage: restore-ui-english.ts english.tif current.tif new-output.tif report.json');
if (fs.existsSync(destination) || fs.existsSync(reportFile)) throw new Error('Output files already exist.');
const load = (file: string) => {
  const bytes = new Uint8Array(fs.readFileSync(file));
  const doc = parseTif(bytes);
  if (!Buffer.from(writeTif(doc)).equals(bytes)) throw new Error(`UI codec failed a byte-identical round trip: ${file}`);
  return doc;
};
const english = load(englishFile), current = load(currentFile);
const originalShape = shape(current);
const cp1252 = new TextDecoder('windows-1252'), cp1250 = new TextDecoder('windows-1250');
// Untranslated Korean read as CP1252 shows up as runs of high characters.
const looksKorean = (s: string) => (s.match(/[\u0080-ÿ]{2,}/g) ?? []).length >= 2;
const hasText = (s: string) => /\p{L}{2}/u.test(s);
// Old captions can be German or Czech (earlier imports): those are not an English source.
const german = (s: string) => /[äöüÄÖÜß]/.test(s) || /\b(und|der|die|das|nicht|ist|mit|für|von|bitte|zum|zur|auf|oder|wird|werden|sind|abbrechen|schließen|freund|hinzufügen|bestätigen|sicherheitscode|löschen|speichern|einstellungen|beenden|zurück|weiter|suchen|senden|annehmen|ablehnen|auswahl|fertigkeiten|gilde|nachricht|krieger|charaktername|ziels|aufladen|ablage|objekt|insgesamt|kriegsbelohnung|nehmen|gebiet|anmelden|belohnung|preis|gebot|gegenstand|gegenstandsname|zeitraum|klasse|waffe|geld|medaille|posseduti|reclutamento|totale|partecipante|argenti|bronzi|persona|nome|spieler|sieg|bester|kategorie|gewonnene|ehrenpunkte|punkte|kampf|runde|rang|stufe|gruppe|handel|auktion|duelle|ergebnis|begriff|liste|zusammenfassung|erschaffen|itemherstellung|entfernen|erstellen|sichern|zustand|aufenthaltsort|seelenverwandter|kriegszone|beteiligte|abbrechen|erfolge|schlachtfeld|tages|belohnungspunkte|hauptquartier|kreuzzug|mentorenpunkte|dauer|gesamt|sofortkauf|sofortkaufpreis|startgebot|jetzt|kaufen|bieten|frist|verbesserung|rangpunkt|gewinnerbelohnung|grundbelohnung|leistungspunkte|teilnehmen|teilnahme|kriegsstatus|helden|categoria|squadra|giocatore|vittoria|premio)\b/i.test(s);
const czech = (s: string) => /[ěščřžťďňůĚŠČŘŽŤĎŇŮ]/.test(s);
const same = (a: Uint8Array, b: Uint8Array) => Buffer.from(a).equals(Buffer.from(b));

function index(list: TifNode[], prefix: string, into: Map<string, TifNode>) {
  const seen = new Map<number, number>();
  for (const node of list) {
    const n = seen.get(node.id) ?? 0; seen.set(node.id, n + 1);
    const key = `${prefix}/${node.id}.${n}`;
    into.set(key, node);
    if (node.shared === undefined) index(node.children, key, into);
  }
}
const englishNodes = new Map<string, TifNode>();
english.shared.forEach((list, i) => index(list, `S${i}`, englishNodes)); index(english.frames, 'F', englishNodes);
const currentNodes = new Map<string, TifNode>();
current.shared.forEach((list, i) => index(list, `S${i}`, currentNodes)); index(current.frames, 'F', currentNodes);

// A top-level frame whose old captions are largely German (or Italian) was imported wholesale: none of its old text is English.
const frameOf = (path: string) => path.split('/')[1];
const frameStats = new Map<string, { total: number; foreign: number }>();
for (const [path, node] of currentNodes) {
  const old = englishNodes.get(path); if (!old) continue;
  for (const field of ['text', 'tooltip'] as const) {
    const before = cp1252.decode(old.raw[field]); if (!hasText(before)) continue;
    const st = frameStats.get(frameOf(path)) ?? { total: 0, foreign: 0 }; st.total++; if (german(before)) st.foreign++; frameStats.set(frameOf(path), st);
  }
}
const foreignFrames = new Set([...frameStats].filter(([, st]) => st.foreign >= 1).map(([f]) => f));
const restored: unknown[] = [], noEnglish: unknown[] = []; let unchanged = 0;
for (const [path, node] of currentNodes) {
  const old = englishNodes.get(path);
  for (const field of ['text', 'tooltip'] as const) {
    const now = cp1250.decode(node.raw[field]);
    if (!hasText(now)) { unchanged++; continue; }
    const reason = !old ? 'no English control' : old.type !== node.type ? 'control type differs' : null;
    const before = old ? cp1252.decode(old.raw[field]) : '';
    if (!reason && same(old!.raw[field], node.raw[field]) && !german(before) && !czech(before) && !foreignFrames.has(frameOf(path))) { unchanged++; continue; }
    const bad = reason ?? (looksKorean(before) ? 'English source is untranslated Korean' : !hasText(before) ? 'English source is empty' : german(before) || foreignFrames.has(frameOf(path)) ? 'English source is German/Italian' : czech(before) ? 'English source is Czech' : null);
    if (bad) {
      noEnglish.push({ path, id: node.id, field, text: now, reason: bad });
      continue;
    }
    node[field] = old!.text; node.raw[field] = old!.raw[field];
    node.raw[field === 'text' ? 'textStr' : 'tooltipStr'] = old!.raw[field === 'text' ? 'textStr' : 'tooltipStr'];
    restored.push({ path, id: node.id, field, czech: now, english: before });
  }
}
const result = writeTif(current);
const reread = parseTif(result);
function shape(doc: typeof current) {
  const nodes = (list: TifNode[]): unknown[] => list.map(({ text, tooltip, raw, children, ...rest }) => ({ ...rest, children: rest.shared === undefined ? nodes(children) : undefined }));
  return JSON.stringify({ shared: doc.shared.map(nodes), frames: nodes(doc.frames), fonts: doc.fonts });
}
if (originalShape !== shape(reread)) throw new Error('UI structure changed.');
if (!Buffer.from(writeTif(reread)).equals(Buffer.from(result))) throw new Error('Restored UI did not round-trip.');
const readNodes = new Map<string, TifNode>();
reread.shared.forEach((list, i) => index(list, `S${i}`, readNodes)); index(reread.frames, 'F', readNodes);
for (const item of restored as { path: string; field: 'text' | 'tooltip'; english: string }[])
  if (cp1252.decode(readNodes.get(item.path)!.raw[item.field]) !== item.english) throw new Error(`Read-back mismatch: ${item.path}`);
fs.writeFileSync(destination, result, { flag: 'wx' });
fs.writeFileSync(reportFile, JSON.stringify({ controls: currentNodes.size, restored: restored.length, unchanged, noEnglish: noEnglish.length, noEnglishRecords: noEnglish, restoredRecords: restored }, null, 2), { flag: 'wx' });
console.log(`Restored ${restored.length} UI captions/tooltips; ${noEnglish.length} have no English source; structure verified.`);
