import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { mkdtempSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { createInterface } from 'node:readline';
import { after, before, describe, it } from 'node:test';
import { plainPath } from './svg-path.mjs';
import { makeFixture } from './make-fixture.mjs';
import * as engine from '@anokye-labs/kbexplorer-engine';
import { indexOf, nearby } from './nearby.mjs';

const dir = mkdtempSync(join(tmpdir(), 'kbx10-host-'));
const file = (name, value) => { const p = join(dir, name); writeFileSync(p, typeof value === 'string' ? value : JSON.stringify(value)); return p; };
const small = {
  configRaw: null, tree: [], readme: null, issues: [], pullRequests: [], commits: [], generatedAt: '2026-01-01T00:00:00Z',
  authoredContent: {
    'content/a.md': '---\nid: a\ntitle: Alpha\ncluster: x\nconnections:\n  - to: b\n---\nAlpha **body**\n',
    'content/b.md': '---\nid: b\ntitle: Beta\ncluster: x\nconnections:\n  - to: c\n---\nBeta\n',
    'content/c.md': '---\nid: c\ntitle: Gamma\ncluster: y\n---\nGamma\n',
    'content/d.md': '---\nid: d\ntitle: Hidden\ncluster: y\naccess:\n  classification: restricted\n---\nsecret\n',
  },
};

const children = [];
after(() => { for (const child of children) child.kill(); });

function start(...args) {
  const child = spawn(process.execPath, ['host.mjs', ...args], { cwd: import.meta.dirname, stdio: 'pipe' });
  children.push(child);
  const waiting = new Map(); const notes = []; const loose = []; const raw = []; let stderr = ''; let next = 1;
  child.stderr.on('data', (d) => { stderr += d; });
  createInterface({ input: child.stdout }).on('line', (line) => {
    raw.push(line);
    const m = JSON.parse(line);
    if (m.method) notes.push(m);
    else if (waiting.has(m.id)) { waiting.get(m.id)(m); waiting.delete(m.id); } else loose.push(m);
  });
  const exited = new Promise((r) => child.on('exit', r));
  const write = (s) => child.stdin.write(s);
  const call = (method, params) => { const id = next++; const p = new Promise((r) => waiting.set(id, r)); write(`${JSON.stringify({ jsonrpc: '2.0', id, method, params })}\n`); return Object.assign(p, { id }); };
  const init = () => call('initialize', { protocolVersions: ['0.1'] });
  return { child, call, init, write, notes, loose, raw, exited, stderr: () => stderr };
}
const until = async (check) => { for (let i = 0; i < 200; i++) { if (check()) return; await new Promise((r) => setTimeout(r, 10)); } assert.fail('timed out'); };

describe('protocol', { concurrency: true }, () => {
  it('negotiates a version and reports the exact Engine', async () => {
    const h = start();
    assert.equal((await h.call('graph.find', { text: 'a' })).error.code, -32002);
    const bad = await h.call('initialize', { protocolVersions: ['9.9'] });
    assert.equal(bad.error.code, -32010);
    assert.deepEqual(bad.error.data.supported, ['0.1']);
    const { result } = await h.init();
    assert.deepEqual(result.engine, { name: '@anokye-labs/kbexplorer-engine', version: '0.2.2' });
    assert.ok(!result.methods.some((m) => m.startsWith('test.')));
    assert.equal((await h.call('test.exit')).error.code, -32601);
    await h.call('shutdown'); assert.equal(await h.exited, 0);
  });

  it('answers malformed input and keeps going', async () => {
    const h = start();
    h.write('not json\n{"jsonrpc":"1.0","id":7,"method":"x"}\n\n');
    await until(() => h.loose.length === 2);
    assert.deepEqual(h.loose.map((m) => m.error.code), [-32700, -32600]);
    assert.ok((await h.init()).result);
    h.child.kill();
  });

  it('maps Engine and input failures to stable errors', async () => {
    const h = start(); await h.init();
    assert.equal((await h.call('graph.node', { id: 'a' })).error.code, -32011);
    const missing = await h.call('kb.open', { manifestPath: join(dir, 'absent.json') });
    assert.deepEqual([missing.error.code, missing.error.data.reason], [-32012, 'ENOENT']);
    assert.ok(!JSON.stringify(missing).includes('kbx10-host-'), 'local paths stay out of errors');
    assert.equal((await h.call('kb.open', { manifestPath: file('bad.json', '{') })).error.code, -32012);
    await h.call('kb.open', { manifestPath: file('small.json', small) });
    assert.equal((await h.call('graph.node', { id: 'zz' })).error.code, -32013);
    assert.equal((await h.call('graph.neighborhood', { id: 'a', maxNodes: 501 })).error.code, -32602);
    h.child.kill();
  });

  it('passes on what a map needs: icon, topic colors and the kind of each relationship', async () => {
    const h = start(); await h.init();
    const doc = (id, more, body) => `---\nid: ${id}\ntitle: ${id}\ncluster: one\n${more}---\n\n${body}\n`;
    const manifestPath = file('map.json', { ...small, authoredContent: { 'content/a.md': doc('a', 'emoji: Home\n', 'See [b](b).'), 'content/b.md': doc('b', '', 'Text') } });
    const { DEFAULT_CONFIG } = await import('@anokye-labs/kbexplorer-engine');
    const configPath = file('map.config.json', { ...DEFAULT_CONFIG, clusters: { one: { name: 'First', color: '#123456' } } });
    const opened = (await h.call('kb.open', { manifestPath, configPath })).result;
    assert.deepEqual(opened.clusters.filter((c) => c.id === 'one'), [{ id: 'one', name: 'First', color: '#123456' }]);
    const { nodes, relationships } = (await h.call('graph.neighborhood', { id: 'a' })).result;
    assert.deepEqual(nodes.map((n) => [n.id, n.icon]).sort(), [['a', 'Home'], ['b', null]]);
    assert.ok(relationships.length > 0 && relationships.every((r) => r.from && r.to && r.kind), JSON.stringify(relationships));
    // A number as the cluster stops the Engine itself (kbexplorer-engine#74), so it is not covered here.
    const odd = file('odd.json', { ...small, authoredContent: { 'content/n.md': '---\nid: n\ntitle: 2024\nemoji: 1\n---\n\nText\n' } });
    await h.call('kb.open', { manifestPath: odd });
    const { title, icon } = (await h.call('graph.node', { id: 'n' })).result;
    assert.deepEqual([title, icon], ['2024', '1'], 'text fields are always text');
    assert.equal((await h.call('graph.find', { text: '202' })).result.total, 1);
    assert.equal((await h.call('kb.open', { manifestPath, configPath: file('broken.json', '{') })).error.code, -32012);
    h.child.kill();
  });

  it('returns cluster names and colors as text even when configuration fields are missing or numeric', async () => {
    const h = start(); await h.init();
    const configPath = file('cluster-shapes.config.json', {
      ...engine.DEFAULT_CONFIG,
      clusters: {
        missing: {},
        numeric: { name: 42, color: 123 },
        empty: { name: null, color: null },
        named: { name: 'Named', color: '#123456' },
      },
    });
    const opened = await h.call('kb.open', { manifestPath: file('cluster-shapes.json', small), configPath });
    assert.deepEqual(opened.result.clusters.filter((c) => ['missing', 'numeric', 'empty', 'named'].includes(c.id)), [
      { id: 'missing', name: 'missing', color: '' },
      { id: 'numeric', name: '42', color: '123' },
      { id: 'empty', name: 'empty', color: '' },
      { id: 'named', name: 'Named', color: '#123456' },
    ]);
    h.child.kill();
  });

  it('returns Engine results, and a cleanly labelled restricted item stays out', async () => {
    const h = start(); await h.init();
    const { result } = await h.call('kb.open', { manifestPath: file('small2.json', small) });
    assert.deepEqual([result.nodes, result.relationships, result.revision], [3, 2, 1]);
    assert.deepEqual(h.notes.map((n) => n.params.stage), ['reading', 'building']);
    const node = (await h.call('graph.node', { id: 'a' })).result;
    assert.equal(node.markdown.trim(), 'Alpha **body**');
    assert.deepEqual((await h.call('graph.path', { from: 'a', to: 'c' })).result.path, ['a', 'b', 'c']);
    assert.equal((await h.call('graph.find', { text: 'hidden' })).result.total, 0);
    h.child.kill();
  });

  it('cancels a queued request, in order', async () => {
    const h = start(); await h.init();
    const manifestPath = file('small3.json', small);
    h.child.stdin.cork(); // one write, so the cancel cannot arrive after its target has run
    const open = h.call('kb.open', { manifestPath });
    const doomed = h.call('graph.find', { text: 'a' });
    const kept = h.call('graph.find', { text: 'beta' });
    h.write(`{"jsonrpc":"2.0","method":"$/cancelRequest","params":{"id":${doomed.id}}}\n`);
    h.child.stdin.uncork();
    assert.ok((await open).result);
    assert.equal((await doomed).error.code, -32800);
    assert.equal((await kept).result.total, 1);
    h.child.kill();
  });

  it('reads a cancel that arrives while the Engine is busy', async () => {
    const h = start(); await h.init();
    const open = h.call('kb.open', { manifestPath: file('busy.json', makeFixture()) });
    const doomed = h.call('graph.find', { text: 'a' });
    await until(() => h.notes.some((n) => n.params.stage === 'building'));
    h.write(`{"jsonrpc":"2.0","method":"$/cancelRequest","params":{"id":${doomed.id}}}\n`);
    assert.ok((await open).result);
    assert.equal((await doomed).error?.code, -32800);
  });

  it('frames on LF only and bounds a message', async () => {
    const h = start(); await h.init();
    await h.call('kb.open', { manifestPath: file('small4.json', small) });
    assert.equal((await h.call('graph.find', { text: 'a\u2028b' })).result.total, 0);
    h.write(`${'x'.repeat(2 * 1024 * 1024)}\n`);
    await until(() => h.loose.length === 1);
    assert.equal((await h.call('graph.find', { text: 'beta' })).result.total, 1);
  });

  // Known Engine defects. They block showing real knowledge on a shared screen; the host must not add its own rules.
  for (const [issue, name, raw] of [
    [66, 'private shorthand', '---\nid: s\ntitle: S\naccess: private\n---\nsecret\n'],
    [70, 'byte order mark', '\uFEFF---\nid: s\ntitle: S\naccess:\n  classification: restricted\n---\nsecret\n'],
  ]) {
    it(`withholds restricted text: ${name} (kbexplorer-engine#${issue})`, { todo: true }, async () => {
      const h = start(); await h.init();
      await h.call('kb.open', { manifestPath: file(`leak${issue}.json`, { ...small, authoredContent: { 'content/s.md': raw, 'content/a.md': small.authoredContent['content/a.md'] } }) });
      const replies = await Promise.all([h.call('graph.node', { id: 's' })]);
      assert.ok(!JSON.stringify(replies).includes('secret'));
    });
  }

  it('keeps Engine logging off the protocol stream', async () => {
    const h = start('--faults'); await h.init();
    assert.deepEqual((await h.call('test.engineLog')).result, {});
    await until(() => h.stderr().includes('must go to stderr'));
    assert.match(h.stderr(), /must go to stderr/);
    h.child.kill();
  });

  it('exits when the app goes away', async () => {
    const h = start(); await h.init();
    h.child.stdin.end();
    assert.equal(await h.exited, 0);
  });
});

describe('approved fixture', () => {
  let h; let opened;
  before(async () => { h = start(); await h.init(); opened = (await h.call('kb.open', { manifestPath: file('full.json', makeFixture()) })).result; });
  after(() => h.child.kill());
  it('is deterministic', () => assert.equal(JSON.stringify(makeFixture()), JSON.stringify(makeFixture())));
  it('has exactly 10,000 nodes and 50,000 relationships', () => assert.deepEqual([opened.nodes, opened.relationships], [10_000, 50_000]));
  it('fills a 500-item view from a large topic', async () => {
    const { result } = await h.call('graph.neighborhood', { id: 'topic-000', maxNodes: 500 });
    const whole = (await h.call('graph.node', { id: 'topic-000' })).result.related;
    assert.equal(whole.length, result.totalNodes - 1, 'an item lists every direct connection, not only the top ranked');
    assert.equal(new Set(whole.map((n) => n.id)).size, whole.length);
    assert.equal(result.nodes.length, 500);
    assert.equal(result.trimmed, true);
    assert.ok(result.nodes.some((n) => n.id === 'topic-000'));
  });
});

describe('one-step index', () => {
  it('gives the same answer as asking the Engine about the whole graph', () => {
    // Includes relationships to missing items, to the same item, more than one between two items, and items that share an id.
    const nodes = Array.from({ length: 300 }, (_, i) => ({ id: `n${i}`, title: `N${i}`, cluster: `c${i % 7}`, content: '', rawContent: '', connections: [] }));
    nodes.push({ ...nodes[5], title: 'Shares an id' }, { ...nodes[40], title: 'Shares another' });
    const edges = Array.from({ length: 1500 }, (_, i) => ({ from: `n${(i * 31) % 300}`, to: `n${(i * i * 17 + i) % 320}`, type: 'related', description: `${i}` }));
    const graph = { nodes, edges, clusters: Array.from({ length: 9 }, (_, i) => ({ id: `c${i}`, name: '', color: '' })), related: Object.fromEntries(nodes.map((n, i) => [n.id, [`n${(i + 1) % 300}`, `n${(i * 7) % 300}`]])) };
    const index = indexOf(graph);
    for (const { id } of nodes) assert.deepEqual(engine.subgraph(nearby(graph, index, id), id, { radius: 1 }), engine.subgraph(graph, id, { radius: 1 }), id);
  });
});

describe('icon outlines', () => {
  it('separates arc flags and makes commands absolute', () => {
    assert.equal(plainPath('M1 1a2 2 0 012 2h3v-.5.5z'), 'M1 1 A2 2 0 0 1 3 3 H6 V2.5 V3 Z');
    assert.equal(plainPath('m1 1 2 0-1-1zm1 1h1'), 'M1 1 L3 1 L2 0 Z M2 2 H3');
  });
  it('refuses what it does not understand', () => assert.throws(() => plainPath('M1 1 X2')));
});
