// node Tools/San11Effects/MapEffects.mjs [--verify] [--out new-file] [--effects directory]
import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';
import {createHash} from 'node:crypto';
const root=path.resolve(import.meta.dirname,'../../Build/Content');
const exported=path.resolve(import.meta.dirname,'../../Temp/San11Export');
const input=process.argv.indexOf('--effects');
const effects=input<0 ? path.join(exported,'Assets/Effect/San11Effects') : path.resolve(process.argv[input+1]);
const read=file=>fs.readFileSync(path.join(root,file));
const map=read('Map/DefaultMap.bin');
const source=fs.readFileSync(path.join(effects,'scene_4792.seff'));
const hash=createHash('sha256').update(source).digest('hex');
assert.equal(hash,'0703ce051a133a6abd01188c90a713e27ffc95e750da7b5fe2904fa498637b2c');
assert.equal(source.toString('ascii',0,8),'SEFF0001');
const count=source.readUInt32LE(8);
assert.equal(source.length,12+count*18);
assert.equal(map.readUInt32LE(0),10);
const header=5+map[4], grid=map.readInt32LE(header+8);
const w=map.readUInt32LE(header), h=map.readUInt32LE(header+4);
assert.deepEqual([w,h,grid],[1024,1024,20]);
const cells=header+12;
const texture=cells+w/4*h/4*7;
const vertices=texture+1+map[texture]+4;
assert.equal(map.readUInt32LE(vertices-4),5);
const types=JSON.parse(read('Data/Common/BuildingTypes.json').toString().replace(/^\uFEFF/,'').replace(/,\s*([}\]])/g,'$1')).BuildingTypes;
const tables=JSON.parse(fs.readFileSync(path.join(import.meta.dirname,'MapTables.json')));
const definitions=JSON.parse(fs.readFileSync(path.join(effects,'index.json'))).effects;
const facilities=tables.mappings.map(([original,object,normal,construction])=>{
    const type=original+1;
    assert.equal(types[type].Id,type);
    assert(definitions[normal] && definitions[construction]);
    return {type,name:types[type].Name,object,normal,construction,enabled:true};
});
assert.equal(new Set(facilities.map(r=>r.type)).size,34);
const stats={}, sites=[];
for(let i=0;i<count;i++){
    const p=12+i*18, id=source.readUInt16LE(p);
    const [x,y,z,yaw]=[2,6,10,14].map(n=>source.readFloatLE(p+n));
    assert([x,y,z,yaw].every(Number.isFinite) && definitions[id]);
    // 417770: original world X/Z include the border and the odd-column offset.
    // HexWorld swaps X and Z. Preserve both the float coordinates and heading.
    const col=Math.floor(x/grid),row=Math.floor(z/grid-.5*(col&1));
    const terrain=map[cells+(col*h/4+row)*7];
    const v=vertices+3*(Math.round(x/5)*(h+1)+Math.round(z/5));
    if(id===8 || id===9 || id===18) assert(map[v+2]>map[v], 'Not water at '+i);
    if(id===23) assert.equal(terrain,5);
    stats[id]=(stats[id]??0)+1;
    sites.push({id,x,y,z,yaw,enabled:true,scale:1});
}
assert.deepEqual(stats,{8:78,9:32,16:1,17:1,18:1,19:1,20:1,23:11});
const setup={
    version:1,enabled:true,source:'LINK 4792 / SEFF0001',sourceSha256:hash,
    width:w,height:h,gridSize:grid,seed:311, density:1, speed:1,
    desktopLimit:96,mobileLimit:40,farLimit:18,drawDistance:820,
    waves:true,falls:true,springs:true,weather:true,cityStates:true,
    workshops:true,skipAnimatedFacilities:true,roofSmoke:true,harborBirds:true,
    birdId:4,cloudId:21,intervalMinMs:2500,intervalSpanMs:4000,cloudMinY:80,cloudRange:55,
    plagueId:5,locustId:6,harvestId:7,finishedThreshold:0.5,finishedCap:500,constructionThreshold:0.3
};
const lines=rows=>rows.map(row=>'    '+JSON.stringify(row)).join(',\n');
const output=JSON.stringify(setup,null,2).slice(0,-2)+',\n  "facilities": [\n'+lines(facilities)+
    '\n  ],\n  "sites": [\n'+lines(sites)+'\n  ]\n}\n';
const at=process.argv.indexOf('--out');
const verify=process.argv.includes('--verify');
const dest=at<0 ? path.join(verify ? root : exported,'Map/DefaultMap.effects.json') : path.resolve(process.argv[at+1]);
if(!verify && !fs.existsSync(dest)) {
    fs.mkdirSync(path.dirname(dest),{recursive:true});
    fs.writeFileSync(dest,output,{flag:'wx'});
}
assert(fs.readFileSync(dest,'utf8').replace(/\r\n/g,'\n')===output,'Local configuration differs. Use --out for a new file.');
console.log({dest,count,stats,facilities:facilities.length});
