// Builds the knowledge sets and their graphs in Node, as the expected answers for the .NET program.
// Usage: node make-graphs.mjs <kbexplorer-template checkout> <fixture manifest> <out folder>
import { readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import * as engine from '@anokye-labs/kbexplorer-engine';
import * as current from '@anokye-labs/kbexplorer-engine/sources';
import * as old from 'engine-0-1-1/sources';
import { parse } from 'yaml';

const [checkout, fixture, out] = process.argv.slice(2);
const configRaw = readFileSync(join(checkout, 'content/config.yaml'), 'utf8');
// No Engine function turns a manifest's configuration into a config yet. A product must not do this itself.
const withWikipedia = { ...engine.DEFAULT_CONFIG, ...parse(configRaw), source: engine.DEFAULT_CONFIG.source };
const { providers, ...offline } = withWikipedia;

const manifest = (sources) => sources.buildManifest(
  new sources.FileSystemSource(checkout, { repo: 'anokye-labs/kbexplorer-template', contentPath: 'content' }), { configRaw });
const content = await manifest(current);
const sets = {
  content: [content, offline],
  'content-by-engine-0.1.1': [await manifest(old), offline],
  'content-with-wikipedia': [content, withWikipedia],
  fixture: [JSON.parse(readFileSync(fixture, 'utf8')), engine.DEFAULT_CONFIG],
};

let first;
for (const [name, [source, config]] of Object.entries(sets)) {
  writeFileSync(join(out, `${name}.manifest.json`), JSON.stringify(source));
  writeFileSync(join(out, `${name}.config.json`), JSON.stringify(config));
  const graph = await engine.loadKnowledgeBase(config, { source: new current.ManifestSource(source, config) });
  const json = JSON.stringify(graph);
  writeFileSync(join(out, `${name}.graph.json`), json);

  const step = name === 'fixture' ? 200 : 1;
  const near = {};
  for (const { id } of graph.nodes.filter((_, i) => i % step === 0)) {
    const view = engine.subgraph(graph, id, { radius: 1 });
    near[id] = [view.nodes.map((n) => n.id), view.edges.map((e) => [e.from, e.to, e.type, e.relation ?? ''].join('|'))];
  }
  writeFileSync(join(out, `${name}.near.json`), JSON.stringify(near));

  const ids = new Set(graph.nodes.map((n) => n.id));
  const nowhere = graph.nodes.flatMap((n) => n.connections ?? []).filter((c) => !ids.has(c.to) && !/^https?:/.test(c.to)).length;
  const labels = graph.nodes.filter((n) => n.access && Object.keys(n.access).length).length;
  const wikipedia = graph.nodes.filter((n) => n.source?.type === 'external').length;
  console.log(`${name}: ${graph.nodes.length} items, ${graph.edges.length} links, ${json.length} characters, shared ids ${graph.nodes.length - ids.size}, `
    + `access labels ${labels}, Wikipedia articles ${wikipedia}, connections to no item ${nowhere}`);
  if (name === 'content') first = json;
  if (name === 'content-by-engine-0.1.1') console.log(`  same graph as from the 0.2.5 manifest: ${json === first}`);
}
