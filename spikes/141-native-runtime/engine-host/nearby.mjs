// The Engine's subgraph() indexes the whole graph on every call: about 15 ms for 10,000 items, even when the answer has 11.
// This index is built once. It gives subgraph() only the items and relationships that can be in a one-step answer,
// so use it only with radius 1.

export function indexOf(graph) {
  const place = new Map(); // a list for each id, because two items can share one
  const touching = new Map();
  const add = (map, id, i) => { if (!map.has(id)) map.set(id, []); map.get(id).push(i); };
  graph.nodes.forEach((node, i) => add(place, node.id, i));
  graph.edges.forEach((edge, i) => {
    for (const id of new Set([edge.from, edge.to])) add(touching, id, i);
  });
  return { place, touching };
}

export function nearby(graph, { place, touching }, id) {
  const ids = new Set([id]);
  for (const i of touching.get(id) ?? []) { ids.add(graph.edges[i].from); ids.add(graph.edges[i].to); }
  const pick = (from, numbers) => [...new Set(numbers)].sort((a, b) => a - b).map((i) => from[i]); // in the order of the whole graph
  return {
    ...graph,
    nodes: pick(graph.nodes, [...ids].flatMap((n) => place.get(n) ?? [])),
    edges: pick(graph.edges, [...ids].flatMap((n) => touching.get(n) ?? [])),
  };
}
