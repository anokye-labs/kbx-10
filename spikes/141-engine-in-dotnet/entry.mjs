// What the .NET program calls. esbuild bundles this file and the published Engine into one script.
import * as engine from '@anokye-labs/kbexplorer-engine';
import { GitHubApiSource, ManifestSource } from '@anokye-labs/kbexplorer-engine/sources';

let graph;
const load = async (config, source) => {
  graph = await engine.loadKnowledgeBase(config, { source });
  return JSON.stringify(graph);
};

globalThis.KB = {
  manifest: (manifest, config, providers) => {
    const parsed = { ...JSON.parse(config), ...(providers ? { providers: JSON.parse(providers) } : {}) };
    return load(parsed, new ManifestSource(JSON.parse(manifest), parsed));
  },
  github: (owner, repo) => {
    const config = { ...engine.DEFAULT_CONFIG, source: { owner, repo, branch: 'main', path: 'content' } };
    return load(config, new GitHubApiSource(config.source, 'standard', {}));
  },
  // The app needs the answer as data, so this includes handing it over as JSON.
  near: (id) => {
    const view = engine.subgraph(graph, id, { radius: 1 });
    return JSON.stringify([view.nodes.map((n) => n.id), view.edges.map((e) => [e.from, e.to, e.type, e.relation ?? ''].join('|'))]);
  },
  nearOnly: (id) => engine.subgraph(graph, id, { radius: 1 }).nodes.length,
};
