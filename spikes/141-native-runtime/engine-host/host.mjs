// Throwaway Engine host for the KBX-10 #141 spike.
// JSON-RPC 2.0, one UTF-8 JSON message per line, over stdin/stdout. stderr is diagnostics only.
// It adapts published Engine exports and holds no graph rules of its own.
import { readFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { dirname, join } from 'node:path';
import * as engine from '@anokye-labs/kbexplorer-engine';
import { ManifestSource } from '@anokye-labs/kbexplorer-engine/sources';
import { indexOf, nearby } from './nearby.mjs';

export const PROTOCOL = '0.1';
const MAX_LINE = 1024 * 1024;
const FAULTS = process.argv.includes('--faults'); // test-only operations, off by default

// Anything the Engine prints must not reach the protocol stream.
for (const level of ['log', 'info', 'debug']) console[level] = (...args) => console.error(...args);

const enginePackage = (() => {
  // The Engine does not export its package.json, so walk up from its entry point.
  let dir = dirname(createRequire(import.meta.url).resolve('@anokye-labs/kbexplorer-engine'));
  for (;;) {
    try {
      const pkg = JSON.parse(readFileSync(join(dir, 'package.json'), 'utf8'));
      if (pkg.name === '@anokye-labs/kbexplorer-engine') return pkg;
    } catch { /* keep walking */ }
    const up = dirname(dir);
    if (up === dir) return { name: '@anokye-labs/kbexplorer-engine', version: 'unknown' };
    dir = up;
  }
})();

const ERR = {
  parse: -32700, invalidRequest: -32600, methodNotFound: -32601, invalidParams: -32602, internal: -32603,
  notInitialized: -32002, cancelled: -32800,
  unsupportedProtocol: -32010, noKnowledgeBase: -32011, sourceUnavailable: -32012, nodeNotFound: -32013,
};
class RpcError extends Error {
  constructor(code, message, data) { super(message); this.code = code; this.data = data; }
}

const send = (message) => process.stdout.write(`${JSON.stringify({ jsonrpc: '2.0', ...message })}\n`);
const notify = (method, params) => send({ method, params });
const text = (params, key) => {
  const value = params?.[key];
  if (typeof value !== 'string' || value === '') throw new RpcError(ERR.invalidParams, `"${key}" must be a non-empty string`);
  return value;
};
const whole = (params, key, fallback, max) => {
  const value = params?.[key] ?? fallback;
  if (!Number.isInteger(value) || value < 1 || value > max) throw new RpcError(ERR.invalidParams, `"${key}" must be 1 to ${max}`);
  return value;
};

let initialized = false;
let kb = null;
let revision = 0;

const need = () => { if (!kb) throw new RpcError(ERR.noKnowledgeBase, 'No knowledge set is open'); return kb; };
// The Engine passes on raw YAML values, so a title such as 2024 arrives as a number.
const summary = (node) => ({ id: node.id, title: String(node.title ?? node.id), cluster: String(node.cluster ?? ''), icon: node.emoji == null ? null : String(node.emoji), links: kb.degrees.get(node.id) ?? 0 });
const mustFind = (id) => {
  const node = engine.getNode(need().graph, id);
  if (!node) throw new RpcError(ERR.nodeNotFound, 'That item is not in this knowledge set', { id });
  return node;
};

const methods = {
  initialize(params) {
    const offered = Array.isArray(params?.protocolVersions) ? params.protocolVersions : [];
    if (!offered.includes(PROTOCOL)) {
      throw new RpcError(ERR.unsupportedProtocol, 'No shared protocol version', { supported: [PROTOCOL], offered });
    }
    initialized = true;
    return {
      protocolVersion: PROTOCOL,
      engine: { name: enginePackage.name, version: enginePackage.version },
      node: process.versions.node, pid: process.pid,
      methods: Object.keys(methods).filter((name) => FAULTS || !name.startsWith('test.')),
    };
  },

  async 'kb.open'(params) {
    const path = text(params, 'manifestPath');
    const started = performance.now();
    notify('kb.progress', { stage: 'reading' });
    let manifest;
    try { manifest = JSON.parse(readFileSync(path, 'utf8')); } catch (error) {
      throw new RpcError(ERR.sourceUnavailable, 'The knowledge set could not be read', { reason: error.code ?? error.name });
    }
    if (!manifest?.authoredContent || typeof manifest.authoredContent !== 'object') {
      throw new RpcError(ERR.sourceUnavailable, 'The file is not a KBX manifest', { reason: 'shape' });
    }
    notify('kb.progress', { stage: 'building' });
    let config = engine.DEFAULT_CONFIG;
    if (params.configPath !== undefined) {
      try { config = JSON.parse(readFileSync(text(params, 'configPath'), 'utf8')); } catch (error) {
        throw new RpcError(ERR.sourceUnavailable, 'The configuration could not be read', { reason: error.code ?? error.name });
      }
    }
    const graph = await engine.loadKnowledgeBase(config, { source: new ManifestSource(manifest, config) });
    kb = { graph, index: indexOf(graph), degrees: engine.getNodeDegrees(graph), generatedAt: manifest.generatedAt ?? null };
    revision += 1;
    return {
      revision, generatedAt: kb.generatedAt, start: engine.getHubNodeId(graph),
      nodes: graph.nodes.length, relationships: graph.edges.length,
      clusters: graph.clusters.map(({ id, name, color }) => ({ id, name: String(name ?? id), color: String(color ?? '') })),
      loadMs: Math.round(performance.now() - started),
    };
  },

  'graph.neighborhood'(params) {
    const id = text(params, 'id');
    const maxNodes = whole(params, 'maxNodes', 60, 500);
    mustFind(id);
    const around = engine.subgraph(nearby(kb.graph, kb.index, id), id, { radius: 1 });
    const { graph, trimmed, totalNodes } = engine.trimGraphToLimits(around, id, maxNodes, maxNodes * 4);
    return {
      revision, center: id, trimmed, totalNodes,
      nodes: graph.nodes.map(summary),
      relationships: graph.edges.map(({ from, to, type, relation, description }) => ({ from, to, kind: relation ?? type ?? 'related', description })),
    };
  },

  'graph.node'(params) {
    const node = mustFind(text(params, 'id'));
    // related() is only the Engine's ranked top 12. Keep that order, then add every other direct connection.
    const all = new Map([...engine.related(kb.graph, node.id), ...engine.neighbors(kb.graph, node.id)].map((item) => [item.id, item]));
    all.delete(node.id);
    return { revision, ...summary(node), markdown: node.rawContent, related: [...all.values()].map(summary) };
  },

  'graph.find'(params) {
    const query = text(params, 'text').toLowerCase();
    const limit = whole(params, 'limit', 20, 200);
    const found = engine.findNodes(need().graph, (node) => String(node.title).toLowerCase().includes(query));
    return { revision, total: found.length, nodes: found.slice(0, limit).map(summary) };
  },

  'graph.path'(params) {
    const from = text(params, 'from');
    const to = text(params, 'to');
    mustFind(from); mustFind(to);
    return { revision, path: engine.shortestPath(kb.graph, from, to) };
  },

  shutdown() { setImmediate(() => process.exit(0)); return {}; },

  ...(FAULTS ? {
    'test.exit': () => process.exit(70),
    'test.hang': () => { for (;;) { /* a stuck Engine call: only killing the process ends it */ } },
    'test.engineLog': () => { console.log('this must go to stderr'); return {}; },
  } : {}),
};

const queue = [];
const cancelled = new Set();
let running = false;

async function pump() {
  if (running) return;
  running = true;
  while (queue.length > 0) {
    const { id, method, params } = queue.shift();
    try {
      if (cancelled.delete(id)) throw new RpcError(ERR.cancelled, 'Cancelled before it started');
      if (!Object.hasOwn(methods, method)) throw new RpcError(ERR.methodNotFound, `Unknown method "${method}"`);
      if (!initialized && method !== 'initialize') throw new RpcError(ERR.notInitialized, 'Call initialize first');
      const result = await methods[method](params);
      send({ id, result });
    } catch (error) {
      const known = error instanceof RpcError;
      if (!known) console.error(error);
      send({ id, error: { code: known ? error.code : ERR.internal, message: known ? error.message : 'The Engine failed', ...(error.data ? { data: error.data } : {}) } });
    }
    // Two turns, so stdin is polled between requests. One is not enough after a long synchronous Engine call.
    await new Promise(setImmediate); await new Promise(setImmediate);
  }
  running = false;
}

function receive(line) {
  if (line.trim() === '') return;
  let message;
  try { message = JSON.parse(line); } catch { return send({ id: null, error: { code: ERR.parse, message: 'Not valid JSON' } }); }
  if (message?.jsonrpc !== '2.0' || typeof message.method !== 'string') {
    return send({ id: message?.id ?? null, error: { code: ERR.invalidRequest, message: 'Not a JSON-RPC 2.0 request' } });
  }
  if (message.method === '$/cancelRequest') {
    if (queue.some((entry) => entry.id === message.params?.id)) cancelled.add(message.params.id);
    return;
  }
  if (message.id === undefined) return; // no other notifications are defined
  queue.push(message);
  void pump();
}

// Not createReadStream on fd 0: on Windows its blocking read stops process.exit until stdin closes.
// Split on LF only: readline would also split on U+2028, which is legal inside JSON strings.
let buffered = ''; let skipping = false;
process.stdin.setEncoding('utf8');
process.stdin.on('data', (chunk) => {
  const parts = chunk.split('\n');
  for (let i = 0; i < parts.length; i++) {
    if (!skipping) buffered += parts[i];
    if (buffered.length > MAX_LINE) { skipping = true; buffered = ''; send({ id: null, error: { code: ERR.invalidRequest, message: 'Message too large' } }); }
    if (i < parts.length - 1) { if (!skipping) receive(buffered); buffered = ''; skipping = false; }
  }
});
process.stdin.on('end', () => process.exit(0)); // the app is gone, so do not outlive it
