// Builds a knowledge set from a local checkout of a kbexplorer repository. No network.
// Usage: node make-showcase.mjs <checkout> <out folder>
import { mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { DEFAULT_CONFIG } from '@anokye-labs/kbexplorer-engine';
import { buildManifest, FileSystemSource } from '@anokye-labs/kbexplorer-engine/sources';
import { parse } from 'yaml';

const [root, out] = process.argv.slice(2);
if (!root || !out) throw new Error('Usage: node make-showcase.mjs <checkout> <out folder>');
const configRaw = readFileSync(join(root, 'content/config.yaml'), 'utf8');
const source = new FileSystemSource(root, { repo: 'anokye-labs/kbexplorer-template', contentPath: 'content' });
const manifest = await buildManifest(source, { configRaw });
// GAP: the Engine exports nothing that turns a manifest's configRaw into a KBConfig, so this harness reads
// the title and clusters itself. A product must not do this.
const { title, clusters } = parse(configRaw);
mkdirSync(out, { recursive: true });
writeFileSync(join(out, 'showcase.json'), JSON.stringify(manifest));
writeFileSync(join(out, 'showcase.config.json'), JSON.stringify({ ...DEFAULT_CONFIG, title, clusters }));
