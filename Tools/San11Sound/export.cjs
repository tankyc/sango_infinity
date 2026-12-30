// node Tools/San11Sound/export.cjs [san11pkres.bin] [output directory] [--check]
// Source precedence: explicit path, SAN11_SOURCE_ARCHIVE, local development LINK.
// Export and --check share Temp/San11Export/Assets/Sound/San11 by default.
// To verify shipped WAVs, pass the source and Build/Content/Assets/Sound/San11 --check.
// San11PK TC 1.1.0.0. Read only the LINK index and the ten WHD/WBD pairs.
const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');
const root = path.resolve(__dirname, '../../Temp/San11Export/Assets');
const archive = process.env.SAN11_SOURCE_ARCHIVE || 'J:/311/San11pk tc/Media/san11pkres.bin';
const args = process.argv.slice(2);
const check = args.includes('--check');
const [source = archive, destination = path.join(root, 'Sound/San11')] =
  args.filter(x => x !== '--check');

// 7F130C, 7F1334. 4CFF90 -> 8B1DC8, then 4D061B reads the slot byte.
const whd = [2282,2268,2270,2286,2284,2274,2272,2276,2278,2280];
const wbd = [2281,2267,2269,2285,2283,2273,2271,2275,2277,2279];
// 8B1468, 12 bytes per event: bank, slot, suppression interval (ms).
const events = [
  [0,0,0], [0,1,0], [0,2,300], [0,3,300], [0,5,0], [0,6,0], [0,7,300], [0,8,300], [0,9,0], [0,10,300], // 0–9
  [0,11,300], [0,12,300], [0,13,300], [0,14,300], [0,17,0], [0,18,0], [0,19,0], [0,24,0], [0,25,0], [0,27,0], // 10–19
  [1,0,0], [1,3,0], [1,4,0], [1,8,0], [1,10,300], [1,11,300], [2,12,0], [1,13,300], [2,14,300], [2,15,300], // 20–29
  [2,16,300], [2,17,300], [2,18,300], [1,19,300], [2,20,300], [1,21,300], [4,0,300], [4,1,300], [4,2,300], [4,3,300], // 30–39
  [4,4,300], [4,5,300], [4,6,300], [4,7,300], [4,8,300], [4,9,300], [4,10,300], [4,13,300], [4,14,300], [4,15,300], // 40–49
  [4,16,300], [4,17,300], [4,18,300], [4,19,300], [4,20,300], [4,21,300], [4,22,300], [4,23,300], [4,24,300], [4,26,300], // 50–59
  [4,27,300], [4,31,300], [4,32,300], [4,33,300], [4,34,300], [4,35,300], [4,36,300], [4,37,300], [4,39,300], [4,40,300], // 60–69
  [4,41,300], [4,42,300], [4,43,300], [4,47,300], [4,48,300], [4,49,300], [4,51,300], [4,52,300], [4,53,300], [3,54,300], // 70–79
  [4,55,300], [4,56,300], [4,58,300], [4,59,300], [4,60,300], [4,61,300], [4,62,300], [4,64,300], [4,65,300], [4,66,300], // 80–89
  [4,67,300], [4,68,300], [4,69,300], [4,71,300], [4,72,300], [4,73,300], [4,74,300], [4,75,300], [4,76,300], [4,77,300], // 90–99
  [4,78,300], [3,79,300], [3,80,300], [4,81,300], [4,82,300], [4,83,300], [4,84,300], [4,85,300], [4,86,300], [4,87,300], // 100–109
  [4,88,300], [4,89,300], [4,90,300], [4,91,300], [3,92,300], [4,93,300], [3,94,300], [3,95,300], [3,96,300], [3,97,300], // 110–119
  [3,98,300], [3,99,300], [3,100,300], [4,101,300], [4,102,300], [5,0,300], [5,1,300], [5,2,300], [5,3,300], [5,4,300], // 120–129
  [5,5,300], [5,6,300], [5,7,300], [5,8,300], [5,9,300], [5,10,300], [5,11,300], [5,12,300], [5,13,300], [5,14,300], // 130–139
  [5,15,300], [5,16,300], [5,17,300], [5,18,300], [5,19,300], [5,20,300], [5,21,0], [5,22,300], [5,23,300], [5,25,300], // 140–149
  [5,26,300], [5,28,300], [5,29,300], [5,30,300], [5,31,300], [6,0,300], [6,1,300], [6,2,300], [6,3,300], [6,4,300], // 150–159
  [6,6,300], [6,7,300], [6,10,300], [6,11,300], [6,12,300], [6,13,300], [6,14,300], [6,15,300], [6,16,300], [6,17,300], // 160–169
  [6,18,300], [6,19,300], [7,0,300], [7,1,300], [7,2,300], [7,3,300], [7,4,300], [7,5,300], [7,6,300], [7,7,300], // 170–179
  [7,8,300], [7,9,300], [7,10,300], [7,11,300], [7,12,300], [7,13,300], [7,14,300], [7,15,300], [7,16,300], [7,18,300], // 180–189
  [7,19,300], [7,20,300], [7,21,300], [8,4,300], [8,5,300], [8,6,300], [8,8,300], [8,9,300], [8,10,300], [8,11,300], // 190–199
];

function loadBanks(fd) {
  const size = fs.fstatSync(fd).size;
  function read(offset, length) {
    assert(offset + length <= size, 'LINK range');
    const bytes = Buffer.alloc(length);
    assert.equal(fs.readSync(fd, bytes, 0, length, offset), length, 'LINK truncated');
    return bytes;
  }
  const header = read(0, 16);
  assert.equal(header.toString('ascii', 0, 4), 'LINK');
  assert.equal(header.readUInt32LE(8), 1, 'LINK version');
  const count = header.readUInt32LE(4);
  assert(count > Math.max(...whd) && count <= 65536, 'LINK count');
  const index = read(16, count * 8);
  function entry(id) {
    const offset = index.readUInt32LE(id * 8), length = index.readUInt32LE(id * 8 + 4);
    assert(offset >= 16 + index.length && length > 0 && length <= 32 * 1024 * 1024, 'entry ' + id);
    return read(offset, length);
  }
  return whd.map((id, bank) => [entry(id), entry(wbd[bank])]);
}

// 6EF4E0 -> 6F2A30 -> 6F27F0 -> 6F2C30. Preserve PCM frames byte-for-byte.
function wave(header, data, record) {
  const word = offset => header.readUInt32LE(record + offset);
  assert(record + 40 <= header.length && header[record + 3] === 1 && !word(28), 'unsupported layer');
  const format = word(4), rate = format & 0x07ffffff, channels = (format >>> 27) & 7;
  const bits = (format & 0xc0000000) ? 16 : 8, align = channels * bits / 8;
  const frames = word(16), offset = word(20), length = frames * align;
  assert(rate && align && length >= 4 && offset + length <= data.length, 'WBD range');
  const out = Buffer.alloc(44 + length + (length & 1));
  out.write('RIFF', 0);
  out.writeUInt32LE(out.length - 8, 4);
  out.write('WAVEfmt ', 8);
  out.writeUInt32LE(16, 16);
  out.writeUInt16LE(1, 20);
  out.writeUInt16LE(channels, 22);
  out.writeUInt32LE(rate, 24);
  out.writeUInt32LE(rate * align, 28);
  out.writeUInt16LE(align, 32);
  out.writeUInt16LE(bits, 34);
  out.write('data', 36);
  out.writeUInt32LE(length, 40);
  data.copy(out, 44, offset, offset + length);
  return { out, rate, channels, bits, frames, offset };
}

const fd = fs.openSync(source, 'r');
let banks;
try { banks = loadBanks(fd); } finally { fs.closeSync(fd); }
const files = new Map();
const rows = ['cue,bank,slot,intervalMs,whd,wbd,offset,frames,rate,channels,bits,file'];
const missing = [];
for (const [bank, [header, data]] of banks.entries()) {
  const count = header.readUInt16LE(2);
  assert(8 + count * 4 <= header.length, 'WHD directory');
  for (let slot = 0; slot < count; slot++) {
    const record = header.readUInt32LE(8 + slot * 4);
    const cue = events.findIndex(([b,s]) => b === bank && s === slot);
    const row = [cue < 0 ? '' : cue, bank, slot, events[cue]?.[2] ?? '', whd[bank], wbd[bank]];
    if (!record) {
      if (cue >= 0) {
        missing.push(cue);
        rows.push([...row, '', '', '', '', '', ''].join(','));
      }
      continue;
    }
    assert(record >= 8 + count * 4, 'WHD record');
    const {out, rate, channels, bits, frames, offset} = wave(header, data, record);
    const name = cue < 0 ? `Bank_${bank}_${slot}.wav` : `SE_${cue.toString().padStart(3, '0')}.wav`;
    rows.push([...row, offset, frames, rate, channels, bits, name].join(','));
    files.set(name, out);
  }
}
assert.deepEqual(missing, [87,96,104,149], 'unexpected empty event slots');
assert.equal(files.size, 203, 'unexpected sample count');
assert.equal(events.filter((_, i) => files.has(`SE_${String(i).padStart(3,'0')}.wav`)).length, 196);
files.set('index.csv', Buffer.from(rows.join('\n') + '\n'));
if (!check) fs.mkdirSync(destination, {recursive:true});
for (const [name, bytes] of files) {
  const file = path.join(destination, name);
  if (!check && !fs.existsSync(file)) fs.writeFileSync(file, bytes, {flag:'wx'});
  assert(fs.readFileSync(file).equals(bytes), file);
}
console.log(`${check ? 'Verified' : 'Exported'} ${files.size-1} WAVs in ${destination}. Empty cues: ${missing}.`);
