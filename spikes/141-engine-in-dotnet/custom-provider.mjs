export default () => ({
  id: 'custom', name: 'Custom', dependencies: [],
  async resolve() {
    return { nodes: [{ id: 'custom-1', title: 'Custom one', cluster: 'x', content: '<p>hi</p>', rawContent: 'hi', connections: [], source: { type: 'external', provider: 'custom' } }], edges: [] };
  },
});
