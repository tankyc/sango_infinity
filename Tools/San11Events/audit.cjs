// node Tools/San11Events/audit.cjs "<game>/Media/script/event" [--cues] [--index]
// Reads only the public header and trailing instruction records. The preceding
// expression/selection payload is skipped, never evaluated as script code.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const root = path.resolve(__dirname, '../../Build/Content');
const dir = process.argv[2];
if (!dir) throw Error('Expected a Media/script/event directory');
const readJson = file => JSON.parse(fs.readFileSync(file, 'utf8').replace(/^\uFEFF/, ''));
const person = readJson(path.join(root, 'Data/PersonLibrary.json')).PersonLibrary;
const db = new Map();
const index = [];
const inc = (obj, k) => { obj[k] = (obj[k] || 0) + 1; };

for (const file of fs.readdirSync(dir).filter(f => /^\w+\.eve$/i.test(f)).sort()) {
  const b = fs.readFileSync(path.join(dir, file));
  const u = offset => b.readUInt32LE(offset);
  assert.equal(u(0), 0x57bf3);
  assert.equal(u(4), 72);
  assert.equal(u(28), b.length);
  const id = u(8), blocks = u(16), counts = {};
  // 679380: file payload at 256, length = header[5] + 8 * header[4] + 50.
  let offset = 256 + u(20) + 8 * blocks + 50, records = 0;
  const scripts = [];
  for (let i = 0; i < blocks; ++i) {
    assert.equal(u(offset), u(0));
    assert.equal(u(offset + 4), 72);
    const start = u(offset + 12), size = u(offset + 16), end = u(offset + 28) + 4;
    assert.equal(start, 40);
    assert.equal(start + 12 * size, u(offset + 24));
    assert.equal(end, start + 12 * size + 8);
    assert.ok(offset + end <= b.length);
    records += size;
    const row = (j, col) => b.readInt32LE(offset + start + 12*j + 4*col);
    const cues = [];
    for (let j = 1; j < size; ++j) {
      if (row(j,0) !== 14 || row(j-1,0) !== 4) continue;
      const group = row(j-1,2), method = row(j,1), n = row(j,2);
      if (group !== 138 && group !== 127) continue;
      assert.ok(n >= 0 && n < j);
      // Stack top is the receiver (671F43). Argument one is just below.
      const args = Array.from({ length: n }, (_, a) =>
        row(j-2-a,0) === 4 ? row(j-2-a,1) : null);
      inc(counts, group + '.' + method);
      cues.push([group, method, ...args]);
    }
    if (process.argv.includes('--cues')) console.log(id, i, JSON.stringify(cues));
    index.push({ file, id, block: i, size, cues });
    scripts.push(cues);
    offset += end;
  }
  assert.equal(offset, b.length);
  db.set(id, scripts);
  console.log(file, { blocks, records, counts });
}

const stories = new Map([[1301,[40,41,42]], [1302,[22]], [1306,[6]], [1310,[10]],
  [1324,[24]], [1325,[25]], [1326,[26]], [1344,[44]], [1348,[48]], [1349,[49]], [2100,[89]]]);
const folder = path.join(root, 'Data/ScenarioEvent');
const events = fs.readdirSync(folder).filter(f => f.endsWith('.json')).flatMap(f => readJson(path.join(folder,f)));
const ids = new Set(events.map(e => e.Id));
assert.equal(ids.size, events.length, 'Duplicate event ID');
const seen = new Set(), usage = {};
let ordered = 0, matched = 0;
for (const def of events) {
  const slots = new Set(def.Slots.map(s => s.Key));
  assert.equal(slots.size, def.Slots.length);
  for (const s of def.Slots) if (s.Type === 'Person' && s.Source === 'Fixed')
    assert.equal(person[s.SourceArg]?.Name, s.Label, def.Name + ' / ' + s.Key);
  const labels = new Set(def.Stages.filter(s => s.Op === 'Label').map(s => s.Params.Name));
  const blocks = stories.get(def.Id);
  let cues = blocks?.flatMap(i => db.get(100)[i]); // 00000064.eve
  let cursor = 0;
  function match(group, method, value) {
    if (!cues) return;
    // 2100 keeps the game's own intro and ending flow. Only check membership for it.
    const sequential = def.Id !== 2100;
    const index = cues.findIndex(([g,m,v], i) => (!sequential || i >= cursor) &&
      g === group && m === method && (value === undefined || v === value));
    assert.ok(index >= 0, def.Name + ' missing or reordered cue ' + [group,method,value].join('.'));
    cursor = index + 1;
    matched++;
    if (sequential) ordered++;
  }
  function walk(node) {
    if (!node || typeof node !== 'object') return;
    if (def.Id === 1301 && node.Op === 'Label' && /^visit[1-3]$/.test(node.Params.Name)) {
      cues = db.get(100)[blocks[Number(node.Params.Name.slice(-1)) - 1]];
      cursor = 0;
    }
    if (node.Op === 'Se' && node.Params?.Action === 'Stop') match(138, 6);
    for (const [key, val] of Object.entries(node)) {
      if (key.endsWith('Slot') && val) assert.ok(slots.has(val), def.Name + ' ' + val);
      if (key === 'Next' || key === 'Target') assert.ok(labels.has(val), def.Name + ' ' + val);
      if (key === 'EventId') assert.ok(ids.has(val), def.Name + ' ' + val);
      if (typeof val === 'string') for (const [,name] of val.matchAll(/\{:([\w]+)[.}]/g))
        assert.ok(slots.has(name), def.Name + ' ' + name);
      if (key === 'EveSeId' || key === 'EveBgmId' || key === 'EveScene' || key === 'EvePicture') {
        inc(usage, key);
        if (key === 'EvePicture') {
          assert.ok(Number.isInteger(val) && val >= 0 && val < 49);
          if (def.Id !== 1301 && def.Id !== 1302) match(127, 2, val);
          continue;
        }
        if (key === 'EveScene') assert.ok(Number.isInteger(val) && val >= -1 && val < 14);
        if (key === 'EveBgmId') assert.ok(fs.existsSync(path.join(root, 'Assets/Sound', (2237 + val) + '.ogg')));
        if (key === 'EveScene' && val === -1 && def.Id === 1302) continue;
        const method = key === 'EveScene' ? 4 : key === 'EveBgmId' ? 8 : node.Loop ? 1 : 0;
        const group = key === 'EveScene' ? 127 : 138;
        match(group, method, val);
      }
      walk(val);
    }
  }
  walk(def);
  if (cues) seen.add(def.Id);
}
assert.equal(seen.size, stories.size);
console.log('Checked', events.length, 'definitions,', seen.size, 'with source cues', usage, { matched, ordered });

// Per-block inventory, not a count of playable stories. Only expose literal IDs.
if (process.argv.includes('--index')) {
  const rows = [['脚本文件', '块号（从零起）', '指令数', '本作关联事件ID', '配乐编号', '一次音效编号',
    '循环音效编号', '背景编号', '插画编号', '特写编号', '停止循环次数', '停止配乐次数', '透明度指令数']];
  for (const {file, id, block, size, cues} of index) {
    const calls = (group, method) => cues.filter(([g,m]) => g === group && m === method);
    const list = (g, m) => Array.from(new Set(calls(g, m)
      .map(c => c[2]).filter(v => Number.isInteger(v) && v >= 0))).join(' ');
    const story = id === 100 && [...stories].find(([,blocks]) => blocks.includes(block));
    rows.push([file, block, size, story ? story[0] : '', list(138,8), list(138,0), list(138,1),
      list(127,4), list(127,2), list(127,26), calls(138,6).length, calls(138,10).length, calls(127,16).length]);
  }
  const dest = path.resolve(__dirname, '../../Data/原版事件演出索引.csv');
  fs.writeFileSync(dest, '\uFEFF' + rows.map(row => row.join(',')).join('\r\n') + '\r\n');
  console.log('Indexed', index.length, 'blocks in', dest);
}
