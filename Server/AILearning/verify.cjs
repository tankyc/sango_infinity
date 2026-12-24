'use strict';
// Read-only public readiness probe. No sample is ever written.
const assert=require('node:assert/strict');
async function verify(origin,rules){
  const base=new URL(origin);
  if(!['http:','https:'].includes(base.protocol)||base.username||base.password||base.pathname!=='/'||base.search||base.hash)
    throw Error('Use an HTTP or HTTPS origin');
  assert.match(rules,/^[a-f0-9]{16}$/);
  for(const version of [1,2]){
    const path='/ai-learning/v'+version+'/model'+(version===2?'?rules='+rules:'');
    const res=await fetch(new URL(path,base),{redirect:'error',signal:AbortSignal.timeout(5000)});
    assert.equal(res.status,200);
    assert.match(res.headers.get('Content-Type')||'',/^application\/json\b/i);
    let bytes=0,body=[];
    for await (const chunk of res.body){
      bytes+=chunk.length;
      assert.ok(bytes<=(version===1?8192:65536));body.push(chunk);
    }
    const m=JSON.parse(Buffer.concat(body).toString());
    assert.equal(m.schema,version);
    assert.ok(Array.isArray(m.rows)&&m.rows.length<=(version===1?30:150));
    assert.ok(Math.abs(Date.now()/1000-m.generated)<300,'check clock / stale cache');
    if(version===2){
      assert.equal(m.rules,rules);
      assert.ok(Number.isSafeInteger(m.revision)&&Number.isSafeInteger(m.version));
    }
    console.log('v%d OK · %d bytes · %d weights',version,bytes,m.rows.length);
  }
}
async function run(){
  const origin=process.argv[2]||'http://127.0.0.1:3018';
  for(let n=0;n<4;n++){
    try{return await verify(origin,process.argv[3]||'0123456789abcdef');}
    catch(e){if(n===3)throw e;await new Promise(r=>setTimeout(r,750));}
  }
}
run().catch(e=>{console.error(e.message);process.exitCode=1;});
