// Node 22.2+   node Tools/San11Effects/Export.mjs [san11pkres.bin] [output] [--verify]
// San11EffectIndex.json is the static IDA snapshot of 77692C, 777498 and 7774E0
// (PE SHA256 e42248176c687fbaf127250df3bd73d3dceb84394194674b5e1663f9dfdec391).
import fs from 'node:fs';
import path from 'node:path';
import { createHash } from 'node:crypto';
import { deflateSync, crc32 } from 'node:zlib';
import assert from 'node:assert/strict';

const base = path.resolve(import.meta.dirname, '../..');
const assets = path.join(base, 'Temp/San11Export/Assets');
const source = process.env.SAN11_SOURCE_ARCHIVE || 'J:/311/San11pk tc/Media/san11pkres.bin';
const verify = process.argv.includes('--verify');
const [archive = source, dest = path.join(assets, 'Effect', 'San11Effects')] =
    process.argv.slice(2).filter(x => x !== '--verify');
const index = fs.readFileSync(path.join(base, 'Project/Assets/Sango/Resources/San11EffectIndex.json'));
const { effects, flats } = JSON.parse(index);
const fd = fs.openSync(archive, 'r');
const length = fs.fstatSync(fd).size;

function read(offset, n) {
    assert(offset >= 0 && offset + n <= length);
    const b = Buffer.alloc(n);
    assert.equal(fs.readSync(fd, b, 0, n, offset), n);
    return b;
}
const header = read(0, 16);
assert.equal(header.toString('ascii', 0, 4), 'LINK');
assert.equal(header.readUInt32LE(4), 4876);
assert.equal(header.readUInt32LE(8), 1);
const hash = createHash('sha256');
for (let p = 0; p < length; p += 4194304) hash.update(read(p, Math.min(4194304, length - p)));
const sha256 = hash.digest('hex');
assert.equal(sha256, '36164c43e427fbf1888806e3bd5f26a6911c1b7f8105a644e07052d353873e79', 'Unexpected source pack');
const table = read(16, 4876 * 8);
const entries = Array.from({ length: 4876 }, (_, link) => {
    const offset = table.readUInt32LE(link*8), bytes = table.readUInt32LE(link*8 + 4);
    assert(!bytes || (offset >= 16 + table.length && offset + bytes <= length));
    return { link, offset, bytes, magic: read(offset, Math.min(8, bytes)).toString('latin1') };
});
assert.deepEqual(entries.filter(e => e.magic.startsWith('KSEF')).map(e => e.link),
    effects.map(e => e.link).sort((a,b) => a-b));
assert.deepEqual(entries.filter(e => e.magic.startsWith('SEFF')).map(e => e.link), [4792]);
assert.equal(effects.length, 246);
assert.equal(flats.length, 347);
const rows = [], output = new Set();
let pngCount = 0;
function put(name, bytes) {
    assert(!output.has(name) && /^[a-z0-9_./]+$/i.test(name) && !name.includes('..') && !name.startsWith('/'));
    output.add(name);
    const target = path.join(dest, name);
    // Never overwrite an edited export. A partial identical export can be resumed.
    if (!verify && !fs.existsSync(target)) {
        fs.mkdirSync(path.dirname(target), { recursive:true });
        fs.writeFileSync(target, bytes, { flag:'wx' });
    }
    assert(fs.readFileSync(target).equals(bytes), 'Changed or corrupt file: ' + name);
}
function raw(link, name, magic) {
    const e = entries[link];
    assert.equal(e.magic, magic);
    const bytes = read(e.offset, e.bytes);
    if (magic !== 'SEFF0001') assert.equal(bytes.readUInt32LE(8), bytes.length);
    put(name, bytes);
    rows.push({ ...e, name, sha256: createHash('sha256').update(bytes).digest('hex') });
    return bytes;
}
function be(n) {
    const b = Buffer.alloc(4);
    b.writeUInt32BE(n);
    return b;
}
function chunk(type, bytes) {
    const data = Buffer.concat([Buffer.from(type), bytes]);
    return Buffer.concat([be(bytes.length), data, be(crc32(data))]);
}
// Lossless top-down BGRA -> RGBA. Include transparent pixels and the scratch layer.
function textures(bytes, prefix, count) {
    assert.equal(bytes.readUInt32LE(12), count);
    let p = 16;
    for (let i = 0; i < count; i++) {
        const w = bytes.readUInt16LE(p), h = bytes.readUInt16LE(p + 2);
        assert.equal(bytes.readUInt32LE(p + 4), 32);
        p += 8;
        assert(p + w*h*4 <= bytes.length);
        const scan = Buffer.alloc((4*w + 1)*h);
        for (let y=0, q=0; y<h; y++) {
            q++;
            for (let x=0; x<w; x++, p+=4, q+=4) {
                scan[q]=bytes[p+2]; scan[q+1]=bytes[p+1]; scan[q+2]=bytes[p]; scan[q+3]=bytes[p+3];
            }
        }
        const id = count === 1 ? prefix : prefix + String(i).padStart(2,'0');
        put('png/' + id + '.png', Buffer.concat([Buffer.from('89504e470d0a1a0a','hex'),
            chunk('IHDR', Buffer.concat([be(w), be(h), Buffer.from([8,6,0,0,0])])),
            chunk('IDAT', deflateSync(scan)), chunk('IEND', Buffer.alloc(0))]));
        pngCount++;
    }
    assert.equal(p, bytes.length);
}
put('index.json', index);
const atlas = raw(124, 'effect.wft', 'WFTX0010');
textures(atlas, 'atlas_', 33);
assert(raw(4860, 'extra_4860.wft', 'WFTX0010').equals(atlas));
for (const e of effects) raw(e.link, e.file, 'KSEF0131');
for (let i = 0; i < flats.length; ++i) {
    const key = 'effect_tex' + String(i).padStart(3, '0');
    textures(raw(369 + i, key + '.wft', 'WFTX0010'), key, 1);
}
const scene = raw(4792, 'scene_4792.seff', 'SEFF0001');
const sceneCount = scene.readUInt32LE(8);
assert.equal(scene.length, 12 + 18*sceneCount);
fs.closeSync(fd);
put('manifest.json', Buffer.from(JSON.stringify({ sha256, sceneCount, entries:rows }, null, 2) + '\n'));
console.log(JSON.stringify({ dest, verify, raw:rows.length, definitions:effects.length, flats:flats.length,
    sceneCount, pngCount, bytes:rows.reduce((sum,r)=>sum+r.bytes,0), files:output.size }));
