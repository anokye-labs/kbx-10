// Rewrites an SVG path with absolute commands and separated numbers.
// Icons use short forms such as "a1 1 0 011 1", where "0", "1" and "1" are two flags and a number. XAML misreads them.
const SIZE = { M: 2, L: 2, H: 1, V: 1, C: 6, S: 4, Q: 4, T: 2, A: 7, Z: 0 };

export function plainPath(d) {
  let at = 0; let x = 0; let y = 0; let startX = 0; let startY = 0; let command = '';
  const out = [];
  const skip = () => { while (/[\s,]/.test(d[at] ?? '')) at += 1; };
  const flag = () => { skip(); const c = d[at]; if (c !== '0' && c !== '1') throw new Error(`Bad arc flag at ${at} in ${d}`); at += 1; return Number(c); };
  const number = () => {
    skip();
    const found = /^[-+]?(?:\d+\.?\d*|\.\d+)(?:e[-+]?\d+)?/i.exec(d.slice(at));
    if (!found) throw new Error(`Bad number at ${at} in ${d}`);
    at += found[0].length; return Number(found[0]);
  };
  const tidy = (value) => String(Math.round(value * 1000) / 1000);
  for (skip(); at < d.length; skip()) {
    if (/[a-z]/i.test(d[at])) { command = d[at]; at += 1; } else if (command === 'M') command = 'L'; else if (command === 'm') command = 'l';
    const kind = command.toUpperCase(); const moved = command !== kind;
    if (!(kind in SIZE)) throw new Error(`Unknown command "${command}" in ${d}`);
    if (kind === 'Z') { out.push('Z'); x = startX; y = startY; command = ''; continue; }
    const v = [];
    for (let i = 0; i < SIZE[kind]; i += 1) v.push(kind === 'A' && (i === 3 || i === 4) ? flag() : number());
    if (moved) {
      if (kind === 'H') v[0] += x; else if (kind === 'V') v[0] += y;
      else if (kind === 'A') { v[5] += x; v[6] += y; } else for (let i = 0; i < v.length; i += 2) { v[i] += x; v[i + 1] += y; }
    }
    if (kind === 'H') [x] = v; else if (kind === 'V') [y] = v; else { x = v.at(-2); y = v.at(-1); }
    if (kind === 'M') { startX = x; startY = y; }
    out.push(`${kind}${v.map(tidy).join(' ')}`);
  }
  return out.join(' ');
}
