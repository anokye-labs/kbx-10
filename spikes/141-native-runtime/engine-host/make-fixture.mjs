// Deterministic fixture for the approved brief: 10,000 nodes, 50,000 relationships.
// Output is a RepoManifest, so the published Engine does all parsing and graph building.
import { createHash } from 'node:crypto';
import { writeFileSync } from 'node:fs';
import { pathToFileURL } from 'node:url';

const NODES = 10_000;
const TOPICS = 100;
const LINKS = 5;
const BIG_TOPICS = 5; // each gets 500 items, so a focused view can reach the 500-item limit
const CLUSTERS = [
  ['strategy', 'Strategy', '#4A9CC8'], ['customers', 'Customers', '#8CB050'],
  ['platform', 'Platform', '#E8A838'], ['operations', 'Operations', '#A86FDF'],
  ['research', 'Research', '#D4A050'], ['people', 'People', '#5A98A8'],
  ['security', 'Security', '#C04040'], ['delivery', 'Delivery', '#F78166'],
];
const SUBJECTS = ['Onboarding', 'Pricing', 'Reliability', 'Search', 'Identity', 'Billing', 'Mobile', 'Partners', 'Data quality', 'Support'];
const KINDS = ['decision', 'finding', 'plan', 'risk', 'interview', 'metric', 'proposal', 'review', 'lesson', 'question'];

function prng(seed) { // mulberry32
  let a = seed >>> 0;
  return () => {
    a = (a + 0x6d2b79f5) >>> 0;
    let t = Math.imul(a ^ (a >>> 15), 1 | a);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

const topicId = (i) => `topic-${String(i).padStart(3, '0')}`;
const itemId = (i) => `item-${String(i).padStart(5, '0')}`;

export function makeFixture(seed = 141) {
  const rand = prng(seed);
  const pick = (n) => Math.floor(rand() * n);
  const items = NODES - TOPICS;
  const topicOf = (i) => (i < BIG_TOPICS * 500 ? Math.floor(i / 500) : BIG_TOPICS + (i % (TOPICS - BIG_TOPICS)));
  const authoredContent = {};

  const doc = (id, title, cluster, links, body) => {
    const fm = ['---', `id: ${id}`, `title: "${title}"`, `cluster: ${cluster}`, 'connections:',
      ...links.map(([to, description]) => `  - to: ${to}\n    description: "${description}"`), '---', ''];
    authoredContent[`content/${id}.md`] = fm.join('\n') + body;
  };

  for (let t = 0; t < TOPICS; t++) {
    const links = [];
    for (let k = 1; k <= LINKS; k++) links.push([topicId((t + k * 7) % TOPICS), 'Related topic']);
    const subject = SUBJECTS[t % SUBJECTS.length];
    const cluster = CLUSTERS[t % CLUSTERS.length];
    doc(topicId(t), `${subject} in ${cluster[1].toLowerCase()} ${t + 1}`, cluster[0], links,
      `## What this covers\n\nHow ${subject.toLowerCase()} affects ${cluster[1].toLowerCase()}, and what the group has learned so far.\n`);
  }
  for (let i = 0; i < items; i++) {
    const t = topicOf(i);
    const targets = new Map([[topicId(t), 'Belongs to']]);
    while (targets.size < LINKS) {
      const other = pick(items);
      if (other !== i) targets.set(itemId(other), 'See also');
    }
    const kind = KINDS[i % KINDS.length];
    doc(itemId(i), `${SUBJECTS[t % SUBJECTS.length]} ${kind} ${i + 1}`, CLUSTERS[t % CLUSTERS.length][0], [...targets],
      `## Summary\n\nThis ${kind} records one point the team agreed to keep.\n\n- First supporting detail for number ${i + 1}\n- Second supporting detail\n\nIt should be read together with its related items.\n`);
  }

  const configRaw = ['title: KBX-10 spike fixture', 'clusters:',
    ...CLUSTERS.map(([id, name, color]) => `  ${id}:\n    name: ${name}\n    color: "${color}"`), ''].join('\n');
  return {
    configRaw, authoredContent, tree: [], readme: null, issues: [], pullRequests: [], commits: [],
    generatedAt: '2026-12-29T00:00:00.000Z',
  };
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  const json = JSON.stringify(makeFixture());
  const out = process.argv[2] ?? 'fixture.json';
  writeFileSync(out, json);
  console.log(`${out} ${json.length} bytes sha256=${createHash('sha256').update(json).digest('hex')}`);
}
