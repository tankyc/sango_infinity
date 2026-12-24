'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const {once} = require('node:events');
const {createService} = require('./server.cjs');

async function fixture(t) {
  let now = 1800000000;
  const server = createService(':memory:',()=>now);
  server.listen(0,'127.0.0.1');
  await once(server,'listening');
  t.after(()=>new Promise(resolve=>server.close(resolve)));
  const base = 'http://127.0.0.1:'+server.address().port+'/ai-learning/v1/';
  return {
    tick:s=>now+=s,
    read:async()=> (await fetch(base+'model')).json(),
    post:rows=>fetch(base+'samples',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({schema:1,rows})})
  };
}
function row(i,score=900) {
  return {id:i.toString(16).padStart(32,'0'),kind:2,role:2,score,moved:1};
}
test('threshold, retry, bounded refresh, loss evidence and expiry',async t=>{
  const {read,post,tick} = await fixture(t);
  const batch = Array.from({length:11},(_,i)=>row(i));
  assert.equal((await (await post(batch)).json()).accepted,11);
  assert.equal((await (await post(batch)).json()).accepted,0);
  tick(61);
  assert.deepEqual((await read()).rows,[]);
  await post([row(11)]);
  tick(61);
  assert.deepEqual((await read()).rows,[{kind:2,role:2,bias:282,moveBias:282}]);
  await post(Array.from({length:12},(_,i)=>({...row(12+i,100),moved:0})));
  tick(61);
  assert.deepEqual((await read()).rows,[{kind:2,role:2,bias:0,moveBias:282}]);
  tick(31*86400);
  assert.deepEqual((await read()).rows,[]);
});
test('reject entire malformed batch, limit sizes, reject identifiers and rate-limit', async t=>{
  const {post} = await fixture(t);
  assert.equal((await post([row(1),{...row(2),playerName:'sensitive'}])).status,400);
  assert.equal((await (await post([row(1)])).json()).accepted,1);
  assert.equal((await post([row(2,1001)])).status,400);
  assert.equal((await post([{...row(2),kind:-1}])).status,400);
  assert.equal((await post(Array(17).fill(row(1)))).status,400);
  assert.equal((await post(['z'.repeat(5000)])).status,413);
  assert.equal((await post([row(4)])).status,429);
});
