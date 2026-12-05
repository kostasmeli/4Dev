// Verifies the English TClientCmd.tif against the previous one: identical structure and non-text fields, and no caption or
// tooltip that still shows Czech-only letters, German/Italian words or Korean mojibake. Exit code 1 on any finding.
import fs from 'node:fs';
import { parseTif, writeTif, type TifNode } from '../UiEditor/src/tif/tif.ts';

const [headFile, finalFile, reportFile] = process.argv.slice(2);
if (!reportFile) throw new Error('Usage: verify-ui-english.ts head.tif final.tif report.json');
const load = (file: string) => {
  const bytes = new Uint8Array(fs.readFileSync(file));
  const doc = parseTif(bytes);
  if (!Buffer.from(writeTif(doc)).equals(bytes)) throw new Error(`UI codec failed a byte-identical round trip: ${file}`);
  return doc;
};
const head = load(headFile), final = load(finalFile);
function shape(doc: typeof head) {
  const walk = (list: TifNode[]): unknown[] => list.map(({ text, tooltip, raw, children, ...rest }) => ({ ...rest, children: rest.shared === undefined ? walk(children) : undefined }));
  return JSON.stringify({ shared: doc.shared.map(walk), frames: walk(doc.frames), fonts: doc.fonts });
}
const problems: string[] = [];
if (shape(head) !== shape(final)) problems.push('structure or non-text fields differ from the previous TClientCmd.tif');

const cp1252 = new TextDecoder('windows-1252'), cp1250 = new TextDecoder('windows-1250');
const czech = /[ěščřžťďňůĚŠČŘŽŤĎŇŮ]/;
const german = /[äöüÄÖÜß]/;
const words = /\b(und|der|die|das|nicht|ist|mit|für|von|bitte|zum|zur|auf|oder|wird|werden|sind|abbrechen|schließen|freund|hinzufügen|bestätigen|sicherheitscode|löschen|speichern|einstellungen|beenden|zurück|weiter|suchen|senden|annehmen|ablehnen|auswahl|fertigkeiten|gilde|nachricht|krieger|charaktername|aufladen|objekt|insgesamt|nehmen|gebiet|anmelden|belohnung|preis|gebot|gegenstand|zeitraum|klasse|waffe|geld|medaille|posseduti|reclutamento|totale|argenti|bronzi|persona|nome|zavřít|zrušit|smazat|jméno|předmět|obchod|cena|spieler|sieg|bester|kategorie|gewonnene|ehrenpunkte|punkte|kampf|runde|rang|stufe|gruppe|handel|auktion|duelle|ergebnis|begriff|liste|zusammenfassung|erschaffen|itemherstellung|entfernen|erstellen|sichern|zustand|aufenthaltsort|seelenverwandter|kriegszone|beteiligte|abbrechen|erfolge|schlachtfeld|tages|belohnungspunkte|hauptquartier|kreuzzug|mentorenpunkte|dauer|gesamt|sofortkauf|sofortkaufpreis|startgebot|jetzt|kaufen|bieten|frist|verbesserung|rangpunkt|gewinnerbelohnung|grundbelohnung|leistungspunkte|teilnehmen|teilnahme|kriegsstatus|helden|categoria|squadra|giocatore|vittoria|premio)\b/i;
const korean = (s: string) => (s.replace(/[%\s]/g, '').match(/[\u0080-ÿ]{2,}/g) ?? []).length >= 2;
const leftovers: { path: string; field: string; text: string }[] = [];
let captions = 0, nonAscii = 0;
function walk(list: TifNode[], prefix: string) {
  const seen = new Map<number, number>();
  for (const node of list) {
    const n = seen.get(node.id) ?? 0; seen.set(node.id, n + 1);
    const path = `${prefix}/${node.id}.${n}`;
    for (const field of ['text', 'tooltip'] as const) {
      const text = cp1252.decode(node.raw[field]);
      if (!/\p{L}{2}/u.test(text)) continue;
      captions++;
      if (/[^\x00-\x7f]/.test(text)) nonAscii++;
      if (czech.test(cp1250.decode(node.raw[field])) || german.test(text) || words.test(text) || korean(text)) leftovers.push({ path, field, text });
    }
    if (node.shared === undefined) walk(node.children, path);
  }
}
final.shared.forEach((list, i) => walk(list, `S${i}`)); walk(final.frames, 'F');
fs.writeFileSync(reportFile, JSON.stringify({ captions, nonAsciiCaptions: nonAscii, problems, czechGermanOrKoreanText: leftovers }, null, 2));
console.log(`Verified TClientCmd.tif: ${captions} captions, ${problems.length} problems, ${leftovers.length} captions with Czech/German/Korean text (${nonAscii} captions have other non-ASCII characters).`);
for (const p of problems) console.log('  PROBLEM ' + p);
if (problems.length || leftovers.length) process.exitCode = 1;
