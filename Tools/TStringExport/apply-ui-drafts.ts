// Writes the English drafts for TClientCmd.tif captions/tooltips that have no English source (plan entries with
// file "TClientCmd.tif", field "<control path>:<text|tooltip>"). Strict CP1252; structure and every non-text field verified.
import fs from 'node:fs';
import { parseTif, writeTif, type TifNode } from '../UiEditor/src/tif/tif.ts';

const [source, planFile, destination, reportFile] = process.argv.slice(2);
if (!reportFile) throw new Error('Usage: apply-ui-drafts.ts restored.tif drafts-plan.json new-output.tif report.json');
if (fs.existsSync(destination) || fs.existsSync(reportFile)) throw new Error('Output files already exist.');
const bytes = new Uint8Array(fs.readFileSync(source));
const doc = parseTif(bytes);
if (!Buffer.from(writeTif(doc)).equals(bytes)) throw new Error('UI codec failed a byte-identical round trip.');
const originalShape = shape(doc);
const plan: { file: string; field: string; original: string; english: string }[] = JSON.parse(fs.readFileSync(planFile, 'utf8')).filter((d: { file: string }) => d.file === 'TClientCmd.tif');

const cp1252 = new TextDecoder('windows-1252'), cp1250 = new TextDecoder('windows-1250');
const encoding = new Map<string, number>();
for (let byte = 0; byte < 256; byte++) { const c = cp1252.decode(Uint8Array.of(byte)); if (!encoding.has(c)) encoding.set(c, byte); }
function encode(text: string) {
  return Uint8Array.from([...text].map(c => {
    const b = encoding.get(c);
    if (b === undefined) throw new Error(`Not representable in CP1252: ${c}`);
    return b;
  }));
}
function index(list: TifNode[], prefix: string, into: Map<string, TifNode>) {
  const seen = new Map<number, number>();
  for (const node of list) {
    const n = seen.get(node.id) ?? 0; seen.set(node.id, n + 1);
    const key = `${prefix}/${node.id}.${n}`;
    into.set(key, node);
    if (node.shared === undefined) index(node.children, key, into);
  }
}
const nodes = new Map<string, TifNode>();
doc.shared.forEach((list, i) => index(list, `S${i}`, nodes)); index(doc.frames, 'F', nodes);

let applied = 0;
for (const d of plan) {
  const colon = d.field.lastIndexOf(':');
  const path = d.field.slice(0, colon), field = d.field.slice(colon + 1) as 'text' | 'tooltip';
  const node = nodes.get(path);
  if (!node || (field !== 'text' && field !== 'tooltip')) throw new Error(`Control not found: ${d.field}`);
  if (cp1250.decode(node.raw[field]) !== d.original) throw new Error(`Original caption changed: ${d.field}`);
  for (const c of '?*%') if ([...d.original].filter(x => x === c).length !== [...d.english].filter(x => x === c).length) throw new Error(`Count of '${c}' changed: ${d.field}`);
  node[field] = d.english; node.raw[field] = encode(d.english);
  node.raw[field === 'text' ? 'textStr' : 'tooltipStr'] = d.english;
  applied++;
}
const result = writeTif(doc);
const reread = parseTif(result);
function shape(d: typeof doc) {
  const walk = (list: TifNode[]): unknown[] => list.map(({ text, tooltip, raw, children, ...rest }) => ({ ...rest, children: rest.shared === undefined ? walk(children) : undefined }));
  return JSON.stringify({ shared: d.shared.map(walk), frames: walk(d.frames), fonts: d.fonts });
}
if (originalShape !== shape(reread)) throw new Error('UI structure changed.');
if (!Buffer.from(writeTif(reread)).equals(Buffer.from(result))) throw new Error('Result did not round-trip.');
const check = new Map<string, TifNode>();
reread.shared.forEach((list, i) => index(list, `S${i}`, check)); index(reread.frames, 'F', check);
for (const d of plan) {
  const colon = d.field.lastIndexOf(':');
  if (cp1252.decode(check.get(d.field.slice(0, colon))!.raw[d.field.slice(colon + 1) as 'text' | 'tooltip']) !== d.english) throw new Error(`Read-back mismatch: ${d.field}`);
}
fs.writeFileSync(destination, result, { flag: 'wx' });
fs.writeFileSync(reportFile, JSON.stringify({ applied, structurePreserved: true }, null, 2), { flag: 'wx' });
console.log(`Applied ${applied} UI drafts; structure verified.`);
