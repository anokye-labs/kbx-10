// Extracts the outlines of the Fluent icons that a knowledge set names, so the app can draw them natively.
// Usage: node make-icons.mjs <manifest> <config> <out file>
import { existsSync, readFileSync, writeFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { dirname, join } from 'node:path';
import { loadKnowledgeBase } from '@anokye-labs/kbexplorer-engine';
import { ManifestSource } from '@anokye-labs/kbexplorer-engine/sources';
import { plainPath } from './svg-path.mjs';

const [manifestPath, configPath, out] = process.argv.slice(2);
const read = (path) => JSON.parse(readFileSync(path, 'utf8'));
const config = read(configPath);
const graph = await loadKnowledgeBase(config, { source: new ManifestSource(read(manifestPath), config) });
const folder = join(dirname(createRequire(import.meta.url).resolve('@fluentui/svg-icons/package.json')), 'icons');
const icons = {}; const missing = [];
for (const name of new Set(graph.nodes.map((node) => node.emoji).filter(Boolean))) {
  const snake = name.replace(/([a-z])([A-Z0-9])/g, '$1_$2').replace(/([0-9])([A-Z])/g, '$1_$2').toLowerCase();
  const file = join(folder, `${snake}_24_regular.svg`);
  if (!existsSync(file)) { missing.push(name); continue; }
  icons[name] = `F1 ${[...readFileSync(file, 'utf8').matchAll(/ d="([^"]+)"/g)].map((match) => plainPath(match[1])).join(' ')}`; // F1: fill as SVG does
}
writeFileSync(out, JSON.stringify(icons));
console.log(`${Object.keys(icons).length} icons, not found: ${missing.join(', ') || 'none'}`);
