// Compares the graph of the published Engine with the graph of another Engine build, item by item.
// Usage: node compare-engines.mjs <built kbexplorer-engine checkout> <out folder of make-graphs.mjs>
import { readFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { pathToFileURL } from 'node:url';

const [checkout, out] = process.argv.slice(2);
const load = (file) => import(pathToFileURL(resolve(checkout, 'dist', file)).href);
const [engine, { ManifestSource }] = [await load('index.js'), await load('sources.js')];
const read = (name) => JSON.parse(readFileSync(join(out, `content.${name}.json`), 'utf8'));
const config = read('config');
const before = read('graph');
const after = JSON.parse(JSON.stringify(await engine.loadKnowledgeBase(config, { source: new ManifestSource(read('manifest'), config) })));

const links = (graph) => graph.edges.map((e) => [e.from, e.to, e.type, e.relation ?? ''].join('|')).sort().join('\n');
const byId = new Map(after.nodes.map((n) => [n.id, n]));
const same = (a, b) => JSON.stringify(a) === JSON.stringify(b);
const text = (html) => typeof html === 'string' ? html.replace(/\n+/g, '\n').trim() : html;
let changed = 0; let onlyBlankLines = 0;
for (const node of before.nodes) {
  const other = byId.get(node.id);
  if (same(node, other)) continue;
  changed++;
  if (other && same({ ...node, content: text(node.content) }, { ...other, content: text(other.content) })) onlyBlankLines++;
}
console.log(`items ${before.nodes.length} and ${after.nodes.length}, same links ${links(before) === links(after)}, items that differ ${changed}, only in blank lines ${onlyBlankLines}`);
