// Shows which documents with a restricted label still have their text in the graph of the published Engine.
import * as engine from '@anokye-labs/kbexplorer-engine';
import { ManifestSource } from '@anokye-labs/kbexplorer-engine/sources';

const doc = (id, extra = '') => `---\nid: ${id}\ntitle: ${id}\naccess:\n  classification: restricted\n${extra}---\nBODY-${id}\n`;
const manifest = {
  tree: [], nodemapDirs: {}, issues: [], pullRequests: [], commits: [], releases: [], branches: [], readme: null, generatedAt: '2026-12-30T00:00:00Z',
  authoredContent: { 'content/plain.md': doc('plain'), 'content/rich.md': doc('rich', 'display: rich-markdown\n') },
  structuralFiles: { '.github/ISSUE_TEMPLATE/s.md': doc('structural') },
  nodemapRaw: 'nodes:\n  - id: nodemap\n    title: nodemap\n    file: docs/n.md\n', nodemapFiles: { 'docs/n.md': doc('nodemap') },
};
const graph = JSON.stringify(await engine.loadKnowledgeBase(engine.DEFAULT_CONFIG, { source: new ManifestSource(manifest, engine.DEFAULT_CONFIG) }));
for (const id of ['plain', 'rich', 'structural', 'nodemap']) console.log(`restricted ${id} document, text in the graph: ${graph.includes(`BODY-${id}`)}`);
