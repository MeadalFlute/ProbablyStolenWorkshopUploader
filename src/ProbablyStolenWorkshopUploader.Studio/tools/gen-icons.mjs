// Generates Theme/Icons.xaml from Lucide (ISC licensed) source SVGs.
// Usage: node tools/gen-icons.mjs
import { mkdir, readFile, writeFile, stat } from 'node:fs/promises';
import { dirname, join } from 'node:path';

const ROOT = new URL('..', import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1');
const CACHE = join(ROOT, 'tools', '.icon-cache');
const OUT = join(ROOT, 'Theme', 'Icons.xaml');

// key -> lucide name
const ICONS = {
  search: 'search',
  refresh: 'refresh-cw',
  folder: 'folder',
  folderOpen: 'folder-open',
  settings: 'settings-2',
  sun: 'sun',
  moon: 'moon',
  monitor: 'monitor',
  minimize: 'minus',
  maximize: 'square',
  restore: 'copy',
  close: 'x',
  upload: 'cloud-upload',
  download: 'cloud-download',
  external: 'external-link',
  file: 'file-text',
  list: 'list',
  tags: 'tags',
  image: 'image',
  check: 'check',
  alert: 'triangle-alert',
  error: 'circle-alert',
  info: 'info',
  chevronDown: 'chevron-down',
  chevronRight: 'chevron-right',
  chevronLeft: 'chevron-left',
  plus: 'plus',
  trash: 'trash-2',
  history: 'history',
  undo: 'undo-2',
  bold: 'bold',
  italic: 'italic',
  underline: 'underline',
  strike: 'strikethrough',
  h1: 'heading-1',
  h2: 'heading-2',
  h3: 'heading-3',
  listOrdered: 'list-ordered',
  quote: 'quote',
  code: 'code-xml',
  link: 'link-2',
  imagePlus: 'image-plus',
  video: 'video',
  separator: 'separator-horizontal',
  eyeOff: 'eye-off',
  eraser: 'eraser',
  save: 'save',
  spinner: 'loader-circle',
  checkCircle: 'circle-check',
  dot: 'circle',
  compare: 'git-compare',
  arrowRight: 'arrow-right',
  terminal: 'terminal',
  package: 'package',
  clock: 'clock',
  user: 'user',
  star: 'star',
  sparkles: 'sparkles',
  shield: 'shield-alert',
  cloudOff: 'cloud-off',
  wifi: 'wifi',
  keyboard: 'keyboard',
  copy: 'copy',
  more: 'ellipsis',
  restoreVersion: 'rotate-ccw',
  eye: 'eye',
  panelRight: 'panel-right',
  palette: 'palette',
  wand: 'wand-sparkles',
  book: 'book-open',
  globe: 'languages',
  lock: 'lock',
  unlock: 'lock-open',
  dotCircle: 'circle-dot',
  edit: 'pencil',
  layout: 'layout-dashboard',
  archive: 'archive',
  filter: 'filter',
  arrowUp: 'arrow-up',
  arrowDown: 'arrow-down',
  layers: 'layers',
};

const BASE = 'https://unpkg.com/lucide-static@0.468.0/icons/';

async function ensureCache(name) {
  await mkdir(CACHE, { recursive: true });
  const path = join(CACHE, name + '.svg');
  try {
    return await readFile(path, 'utf8');
  } catch {
    const res = await fetch(BASE + name + '.svg');
    if (!res.ok) throw new Error('fetch ' + name + ': ' + res.status);
    const text = await res.text();
    await writeFile(path, text, 'utf8');
    return text;
  }
}

const num = (v, d = 0) => {
  const n = Number(v);
  return Number.isFinite(n) ? n : d;
};
const f = (n) => (Math.round(n * 1000) / 1000).toString();

function attrs(tag) {
  const out = {};
  for (const m of tag.matchAll(/([\w:-]+)\s*=\s*"([^"]*)"/g)) out[m[1]] = m[2];
  return out;
}

function shapeToPath(tag) {
  const name = tag.match(/^<(\w+)/)?.[1];
  const a = attrs(tag);
  if (name === 'path') return a.d || '';
  if (name === 'line') {
    return `M${f(num(a.x1))},${f(num(a.y1))}L${f(num(a.x2))},${f(num(a.y2))}`;
  }
  if (name === 'polyline' || name === 'polygon') {
    const pts = (a.points || '').trim().split(/[\s,]+/).map(Number);
    if (pts.length < 4) return '';
    let d = `M${f(pts[0])},${f(pts[1])}`;
    for (let i = 2; i + 1 < pts.length; i += 2) d += `L${f(pts[i])},${f(pts[i + 1])}`;
    if (name === 'polygon') d += 'Z';
    return d;
  }
  if (name === 'circle') {
    const cx = num(a.cx), cy = num(a.cy), r = num(a.r);
    return `M${f(cx - r)},${f(cy)}a${f(r)},${f(r)} 0 1,0 ${f(2 * r)},0a${f(r)},${f(r)} 0 1,0 ${f(-2 * r)},0`;
  }
  if (name === 'ellipse') {
    const cx = num(a.cx), cy = num(a.cy), rx = num(a.rx), ry = num(a.ry);
    return `M${f(cx - rx)},${f(cy)}a${f(rx)},${f(ry)} 0 1,0 ${f(2 * rx)},0a${f(rx)},${f(ry)} 0 1,0 ${f(-2 * rx)},0`;
  }
  if (name === 'rect') {
    const x = num(a.x), y = num(a.y), w = num(a.width), h = num(a.height);
    let rx = num(a.rx, num(a.ry, 0)), ry = num(a.ry, num(a.rx, 0));
    rx = Math.min(rx, w / 2); ry = Math.min(ry, h / 2);
    if (rx <= 0 || ry <= 0) return `M${f(x)},${f(y)}H${f(x + w)}V${f(y + h)}H${f(x)}Z`;
    return `M${f(x + rx)},${f(y)}H${f(x + w - rx)}A${f(rx)},${f(ry)} 0 0 1 ${f(x + w)},${f(y + ry)}` +
      `V${f(y + h - ry)}A${f(rx)},${f(ry)} 0 0 1 ${f(x + w - rx)},${f(y + h)}` +
      `H${f(x + rx)}A${f(rx)},${f(ry)} 0 0 1 ${f(x)},${f(y + h - ry)}` +
      `V${f(y + ry)}A${f(rx)},${f(ry)} 0 0 1 ${f(x + rx)},${f(y)}Z`;
  }
  return '';
}

function svgToPath(svg) {
  const body = svg.replace(/<!--[\s\S]*?-->/g, '').replace(/<svg[\s\S]*?>/, '').replace(/<\/svg>/, '');
  const parts = [];
  for (const m of body.matchAll(/<(path|line|polyline|polygon|circle|ellipse|rect)\b[^>]*\/?>/g)) {
    const d = shapeToPath(m[0]);
    if (d) parts.push(normalize(d.trim()));
  }
  return parts.join(' ');
}

// ---------------------------------------------------------------- path algebra
// Several <path> elements get concatenated into one geometry. A leading relative
// "m" inside its own element is relative to (0,0); after concatenation it would be
// relative to the previous element's endpoint, which throws the shape off-canvas.
// Converting everything to absolute coordinates removes that whole class of bug.
const ARITY = { m: 2, l: 2, h: 1, v: 1, c: 6, s: 4, q: 4, t: 2, a: 7, z: 0 };

function tokenize(d) {
  const out = [];
  const re = /([MmLlHhVvCcSsQqTtAaZz])|(-?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?)/g;
  let m;
  while ((m = re.exec(d)) !== null) {
    if (m[1] !== undefined) out.push({ cmd: m[1] });
    else out.push({ num: parseFloat(m[2]) });
  }
  return out;
}

function normalize(d) {
  const tokens = tokenize(d);
  const out = [];
  let i = 0;
  let cmd = null;
  let x = 0, y = 0, sx = 0, sy = 0;

  const take = (n) => {
    const vals = [];
    for (let k = 0; k < n; k++) {
      const t = tokens[i++];
      if (!t || t.num === undefined) throw new Error('bad path "' + d + '"');
      vals.push(t.num);
    }
    return vals;
  };

  while (i < tokens.length) {
    if (tokens[i].cmd !== undefined) {
      cmd = tokens[i++].cmd;
    } else if (cmd === null) {
      throw new Error('path does not start with a command: ' + d);
    }

    const lower = cmd.toLowerCase();
    if (lower === 'z') {
      out.push('Z');
      x = sx; y = sy;
      continue;
    }

    // A moveto may be followed by extra coordinate pairs, which are linetos.
    let first = true;
    do {
      const v = take(ARITY[lower]);
      const rel = cmd === cmd.toLowerCase();
      let ox = 0, oy = 0;
      if (rel) { ox = x; oy = y; }

      switch (lower) {
        case 'm':
          x = ox + v[0]; y = oy + v[1];
          if (first) { sx = x; sy = y; out.push('M' + f(x) + ' ' + f(y)); }
          else out.push('L' + f(x) + ' ' + f(y));
          break;
        case 'l':
          x = ox + v[0]; y = oy + v[1];
          out.push('L' + f(x) + ' ' + f(y));
          break;
        case 'h':
          x = ox + v[0];
          out.push('L' + f(x) + ' ' + f(y));
          break;
        case 'v':
          y = oy + v[0];
          out.push('L' + f(x) + ' ' + f(y));
          break;
        case 'c':
          out.push('C' + f(ox + v[0]) + ' ' + f(oy + v[1]) + ' ' + f(ox + v[2]) + ' ' +
            f(oy + v[3]) + ' ' + f(ox + v[4]) + ' ' + f(oy + v[5]));
          x = ox + v[4]; y = oy + v[5];
          break;
        case 's':
          out.push('S' + f(ox + v[0]) + ' ' + f(oy + v[1]) + ' ' + f(ox + v[2]) + ' ' + f(oy + v[3]));
          x = ox + v[2]; y = oy + v[3];
          break;
        case 'q':
          out.push('Q' + f(ox + v[0]) + ' ' + f(oy + v[1]) + ' ' + f(ox + v[2]) + ' ' + f(oy + v[3]));
          x = ox + v[2]; y = oy + v[3];
          break;
        case 't':
          out.push('T' + f(ox + v[0]) + ' ' + f(oy + v[1]));
          x = ox + v[0]; y = oy + v[1];
          break;
        case 'a':
          x = ox + v[5]; y = oy + v[6];
          out.push('A' + f(v[0]) + ' ' + f(v[1]) + ' ' + f(v[2]) + ' ' + f(v[3]) + ' ' + f(v[4]) +
            ' ' + f(x) + ' ' + f(y));
          break;
        default:
          throw new Error('unsupported command ' + cmd);
      }
      first = false;
    } while (i < tokens.length && tokens[i].cmd === undefined && lower === 'm');
  }
  return out.join(' ');
}

// Every Lucide icon lives in a 24x24 box; a coordinate outside it means a broken path.
function checkBounds(key, d) {
  const tokens = tokenize(d);
  let i = 0, cmd = null;
  let bad = [];
  while (i < tokens.length) {
    if (tokens[i].cmd !== undefined) { cmd = tokens[i++].cmd; continue; }
    const lower = cmd.toLowerCase();
    if (lower === 'z') continue;
    const n = ARITY[lower];
    const v = [];
    for (let k = 0; k < n; k++) v.push(tokens[i++].num);
    let pts;
    if (lower === 'm' || lower === 'l' || lower === 't') pts = [[v[0], v[1]]];
    else if (lower === 'h') pts = [[v[0], null]];
    else if (lower === 'v') pts = [[null, v[0]]];
    else if (lower === 'c') pts = [[v[0], v[1]], [v[2], v[3]], [v[4], v[5]]];
    else if (lower === 's' || lower === 'q') pts = [[v[0], v[1]], [v[2], v[3]]];
    else if (lower === 'a') pts = [[v[5], v[6]]];
    else pts = [];
    for (const [px, py] of pts) {
      if (px !== null && (px < -0.5 || px > 24.5)) bad.push(px);
      if (py !== null && (py < -0.5 || py > 24.5)) bad.push(py);
    }
  }
  if (bad.length) console.warn('  ! ' + key + ' has out-of-range coordinates: ' + bad.join(', '));
  return bad.length === 0;
}

const entries = [];
let broken = 0;
for (const [key, name] of Object.entries(ICONS)) {
  const svg = await ensureCache(name);
  const d = svgToPath(svg);
  if (!d) throw new Error('empty geometry for ' + name);
  if (!checkBounds(key, d)) broken++;
  entries.push([key, d]);
}

const esc = (s) => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
let xml = `<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
  <!-- Generated by tools/gen-icons.mjs from Lucide 0.468.0 (ISC). Do not edit by hand. -->
`;
for (const [key, d] of entries) {
  xml += `  <Geometry x:Key="I.${key}">${esc(d)}</Geometry>\n`;
}
xml += '</ResourceDictionary>\n';
await writeFile(OUT, xml, 'utf8');
console.log('wrote', OUT, entries.length, 'icons', broken ? '(' + broken + ' with warnings)' : '(all in bounds)');
