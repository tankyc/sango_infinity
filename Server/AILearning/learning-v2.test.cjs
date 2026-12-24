'use strict';
const test=require('node:test');
const assert=require('node:assert/strict');
const {once}=require('node:events');
const {mkdtempSync,rmSync}=require('node:fs');
const {tmpdir}=require('node:os');
const {join}=require('node:path');
const {createService}=require('./server.cjs');
const rules='0123456789abcdef', other='ffffffffffffffff',token='test'.repeat(12);
const clock={value:1800000000};
function row(i,extra={}){
  return {id:i.toString(16).padStart(32,'0'),kind:2,role:2,enemy:5,task:2,terrain:1,f1:45,f2:63,f3:0,
    command:4,strength:4,intelligence:4,aptitude:3,moved:1,lead:1,origin:1,destination:2,
    early:700,score:900,outcome:1,duration:5,...extra};
}
function batch(n,start=1,extra={},key=rules){
  return {schema:2,rules:key,rows:Array.from({length:n},(_,i)=>row(i+start,extra))};
}
async function fixture(t,file=':memory:'){
  let now=clock.value;
  const app=createService(file,()=>now),admin=app.learning.admin(token);
  for (const server of [app,admin]){server.listen(0,'127.0.0.1'); await once(server,'listening');}
  const url=server=>'http://127.0.0.1:'+server.address().port;
  const post=(url,body)=>fetch(url,{method:'POST',headers:{Authorization:'Bearer '+token,
    'Content-Type':'application/json'},body:JSON.stringify(body)});
  const base=url(app)+'/ai-learning/v2/',panel=url(admin);
  async function close(){
    for (const server of [admin,app]) if(server.listening) await new Promise(resolve=>server.close(resolve));
  }
  t.after(close);
  return {panel,base,close,tick:(delta=61)=>{now+=delta;app.learning.refresh(now);},
    model:async(k=rules)=>(await fetch(base+'model?rules='+k)).json(),
    send:body=>post(base+'samples',body),
    ingest:(lane,body)=>post(panel+'/api/'+lane,body),
    release:(action,version,key=rules)=>post(panel+'/api/release',{rules:key,action,version}),
    status:async(key=rules)=>(await fetch(panel+'/api/status?rules='+key,{headers:{Authorization:'Bearer '+token}})).json()
  };
}
test('v2 - one transaction, no training before support, expiry and rule isolation',async t=>{
  const w=await fixture(t);
  assert.equal((await w.send({...batch(1),source:'selfplay'})).status,400);
  assert.equal((await w.send({schema:2,rules,rows:[row(1),row(2,{player:'x'})]})).status,400);
  assert.equal((await (await w.send(batch(11))).json()).accepted,11);
  assert.equal((await (await w.send(batch(11))).json()).accepted,0);
  w.tick();
  assert.equal((await w.model()).rows.length,0);
  assert.equal((await (await w.send(batch(1,12))).json()).accepted,1);
  assert.equal((await w.model()).rows.length,0);
  w.tick();
  const m=await w.model();
  assert.equal(m.rows.length,3);
  assert.equal(m.rows.find(r=>r.f1).f2,63);
  assert.ok(m.rows.every(r=>r.n===12&&r.bias===160&&r.moveBias===160&&r.bot===0));
  assert.equal((await w.model(other)).rows.length,0);
  const s=await w.status();
  assert.equal(s.stats[0].n,12);
  assert.equal(s.routes[0].early,700);
  assert.equal(s.routes[0].score,900);
  assert.equal(s.quality[0].bad,2);
  assert.equal(s.quality[0].duplicates,11);
  w.tick(31*86400);
  assert.equal((await w.model()).rows.length,0);
  assert.equal((await w.status()).stats.length,0);
});
test('v2 - no public admin or simulated lanes, protected local console and static resources',async t=>{
  const w=await fixture(t);
  for(const path of ['','app.js','app.css'])assert.equal((await fetch(w.panel+'/'+path)).status,200);
  assert.equal((await fetch(w.panel+'/api/status')).status,401);
  assert.equal((await fetch(w.panel+'/api/release',{method:'POST'})).status,401);
  assert.equal((await fetch(w.base+'api/status')).status,404);
  assert.equal((await fetch(w.base+'model?rules=abc')).status,400);
  assert.equal((await w.ingest('test',batch(32))).status,200);
  w.tick();assert.equal((await w.model()).rows.length,0);
  assert.equal((await w.ingest('selfplay',batch(24))).status,200);
  w.tick();
  assert.ok((await w.model()).rows.some(r=>r.bot===1&&r.bias===40));
  await w.send(batch(12,1,{early:200,score:100,outcome:2}));
  w.tick();
  assert.equal((await w.status()).stats.length,3);
  const m=await w.model();assert.equal(m.rows[0].bot,0);assert.equal(m.rows[0].bias,-160);
});
test('v2 - release, pin, rollback survives process restart and resume advances revision',async t=>{
  const dir=mkdtempSync(join(tmpdir(),'formation-v2-'));
  try{
    const path=join(dir,'test.db');
    const w=await fixture(t,path);
    await w.send(batch(12));
    const first=await (await w.release('publish')).json();
    await w.send(batch(12,13,{score:100,outcome:2}));
    w.tick();assert.equal((await w.model()).version,first.version);
    const second=await (await w.release('publish')).json();
    assert.ok(second.version>first.version);
    assert.equal((await w.model()).rows.length,0);
    assert.equal((await w.release('rollback',first.version,other)).status,404);
    assert.equal((await w.release('rollback',9999)).status,404);
    await w.release('rollback',first.version);
    w.tick();
    const old=await w.model();
    assert.equal(old.version,first.version);assert.ok(old.revision>second.revision);
    await w.close();
    const x=await fixture(t,path);
    assert.equal((await x.model()).version,first.version);
    await x.release('resume');
    assert.equal((await x.model()).rows.length,0);
    await x.close();
  }finally{rmSync(dir,{recursive:true,force:true});}
});
test('v2 - large requests, invalid move, invalid IDs and quotas rejected',async t=>{
  const w=await fixture(t);
  for(const bad of [batch(17),batch(1,1,{moved:0}),batch(1,1,{score:1001}),batch(1,1,{f3:9})])
    assert.equal((await w.send(bad)).status,400);
  assert.equal((await w.send(batch(40))).status,413);
  assert.equal((await w.send(batch(1,1,{id:'bad'}))).status,400);
  assert.equal((await w.send(batch(1))).status,429);
});
test('v2 - suspicious burst is quarantined and cannot bias rankings',async t=>{
  const w=await fixture(t);
  assert.equal((await w.send(batch(1,99,{duration:2}))).status,400);
  await w.send(batch(16));
  await w.send(batch(16,17));
  w.tick();
  const s=await w.status();
  assert.equal(s.flagged,32);
  assert.equal(s.model.rows.length,0);
  assert.equal(s.top.length,0);
  assert.equal(s.stats.length,0);
});
test('v2 - migrating a V1 database preserves its samples, deduplication and weights',async t=>{
  const dir=mkdtempSync(join(tmpdir(),'formation-legacy-'));
  try{
    const path=join(dir,'learning.sqlite');
    const db=new (require('node:sqlite').DatabaseSync)(path);
    db.exec('CREATE TABLE samples(id TEXT PRIMARY KEY,ts INTEGER,kind INTEGER,role INTEGER,score INTEGER,moved INTEGER) WITHOUT ROWID');
    const insert=db.prepare('INSERT INTO samples VALUES(?,?,2,2,900,1)');
    for(let i=0;i<12;i++)insert.run(i.toString(16).padStart(32,'0'),clock.value);
    db.close();
    const w=await fixture(t,path);
    assert.equal((await w.status()).legacy,12);
    const v1=w.base.replace('/v2/','/v1/');
    const model=await (await fetch(v1+'model')).json();
    assert.equal(model.rows[0].bias,282);
    const data={schema:1,rows:[{id:'0'.repeat(32),kind:2,role:2,score:900,moved:1}]};
    const result=await fetch(v1+'samples',{method:'POST',headers:{'content-type':'application/json'},body:JSON.stringify(data)});
    assert.equal((await result.json()).accepted,0);
    assert.equal((await w.model()).rows.length,0);
    await w.close();
  }finally{rmSync(dir,{recursive:true,force:true});}
});
test('v2 - actual JSON remains under the client wire budgets',async t=>{
  const w=await fixture(t);
  let id=1;
  for(let i=0;i<5;i++){
    const pack=batch(0);
    for(let k=0;k<30;k++){
      const role=k%6+1;
      for(let j=0;j<12;j++)pack.rows.push(row(id++,{kind:1+Math.floor(k/6),role,
        task:i+1,terrain:4,enemy:4,f1:1000+k+i*100,f2:role===1?0:12345,f3:role<5?0:12346}));
    }
    assert.equal((await w.ingest('selfplay',pack)).status,200);
    assert.equal((await w.ingest('selfplay',{...pack,rows:pack.rows.map(r=>({...r,id:(id++).toString(16).padStart(32,'0')}))})).status,200);
  }
  w.tick();const m=await w.model();
  assert.equal(m.rows.length,150);
  assert.ok(Buffer.byteLength(JSON.stringify(m))<=65536);
  assert.ok(Buffer.byteLength(JSON.stringify(batch(16)))<=8192);
  t.diagnostic('full test model bytes '+Buffer.byteLength(JSON.stringify(m)));
});
