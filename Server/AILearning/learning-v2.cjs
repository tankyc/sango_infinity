'use strict';
const http = require('node:http');
const {readFileSync} = require('node:fs');
const {join} = require('node:path');
const {timingSafeEqual,createHash} = require('node:crypto');

const DAY = 86400, ROOT = '/ai-learning/v2/', lanes = ['player','selfplay','test'];
const rulesOk = s => typeof s === 'string' && /^[a-f0-9]{16}$/.test(s);
const ranges = {
  kind:[1,5], role:[1,6], enemy:[1,5], task:[1,5], terrain:[1,4],
  f1:[0,1000000], f2:[0,1000000], f3:[0,1000000],
  command:[0,5], strength:[0,5], intelligence:[0,5], aptitude:[0,9],
  moved:[0,1], lead:[0,2], origin:[0,3], destination:[0,3],
  early:[0,1000], score:[0,1000], outcome:[0,2], duration:[1,24]
};
const fields = Object.keys(ranges);
function valid(r) {
  if (!r || typeof r.id !== 'string' || !/^[a-f0-9]{32}$/.test(r.id) ||
      Object.keys(r).length !== fields.length+1) return false;
  for (const k of fields) {
    const v = r[k], [lo,hi] = ranges[k];
    if (!Number.isInteger(v) || v<lo || v>hi) return false;
  }
  if (r.role===1 && r.f2 || r.role<5 && r.f3 || r.duration<=3 && r.early!==r.score) return false;
  return r.moved ? !!(r.origin && r.destination) : !(r.lead || r.origin || r.destination);
}
function fault(code,reason) { throw Object.assign(new Error(reason),{status:code}); }
async function readJson(req,limit) {
  if (req.headers['content-type']?.split(';')[0] !== 'application/json') fault(415,'type');
  let size=0;
  const chunks=[];
  for await (const part of req) {
    size+=part.length;
    if (size>limit) fault(413,'size');
    chunks.push(part);
  }
  try {return JSON.parse(Buffer.concat(chunks).toString('utf8'));}
  catch {fault(400,'json');}
}
function transaction(db,fn) {
  db.exec('BEGIN IMMEDIATE');
  try {const result=fn(); db.exec('COMMIT'); return result;}
  catch(e){db.exec('ROLLBACK'); throw e;}
}

// Fallback by role, context-specific opponents and recurring skill combinations.
// Separate estimates for self-play. Human evidence always takes precedence at equal specificity.
function learn(queries,rules,before) {
  const rows=[];
  for(const query of queries) for(const g of query.iterate(rules,before)){
    g.bot=+(g.lane==='selfplay');
    function estimate(sum,n) {
      if(n<(g.bot?24:12)) return 0;
      const v=Math.trunc((sum-500*n)/(n+5));
      if (Math.abs(v)<80) return 0;
      return Math.max(g.bot?-40:-160,Math.min(g.bot?40:160,v));
    }
    const bias=estimate(g.total,g.n), moveBias=estimate(g.movedSum,g.moves);
    if(!bias && !moveBias) continue;
    const {kind,role,task,enemy,terrain,f1,f2,f3,bot,n,moves}=g;
    const row={kind,role,task,enemy,terrain,f1,f2,f3,bot,n,moves,bias,moveBias,
      lead:moveBias?Math.round(g.lead/moves):0};
    for (const k of ['command','intelligence','strength','aptitude']) row[k]=Math.round(g[k]/n);
    rows.push(row);
  }
  rows.sort((a,b)=>a.bot-b.bot || b.n-a.n || Math.abs(b.bias)-Math.abs(a.bias) ||
    a.kind-b.kind || a.role-b.role || a.task-b.task || a.enemy-b.enemy ||
    a.terrain-b.terrain || a.f1-b.f1 || a.f2-b.f2 || a.f3-b.f3);
  // Keep a budget for each level so broad totals cannot evict all skill prototypes.
  return [0,1,2].flatMap((level)=>rows.filter(r=>(r.task?1:r.f1||r.f2||r.f3?2:0)===level)
    .slice(0,[30,60,60][level]));
}

function createLearning(db,clock) {
  db.exec(`CREATE TABLE IF NOT EXISTS games2 (
    lane TEXT, id TEXT, rules TEXT NOT NULL, ts INTEGER NOT NULL,
    ${fields.map(k=>k+' INTEGER NOT NULL').join(',')}, PRIMARY KEY(lane,id)) WITHOUT ROWID;
    CREATE INDEX IF NOT EXISTS game_rules ON games2(rules,lane,ts);
    CREATE INDEX IF NOT EXISTS game_ts ON games2(ts);
    CREATE TABLE IF NOT EXISTS releases2 (
      version INTEGER PRIMARY KEY AUTOINCREMENT,rules TEXT,created INTEGER,body TEXT);
    CREATE INDEX IF NOT EXISTS release_rules ON releases2(rules,version);
    CREATE TABLE IF NOT EXISTS live2 (
      rules TEXT PRIMARY KEY,active INTEGER,pinned INTEGER,revision INTEGER,updated INTEGER,dirty INTEGER);
    CREATE TABLE IF NOT EXISTS counts2(day INTEGER,lane TEXT,bad INTEGER,duplicates INTEGER,PRIMARY KEY(day,lane));`);
  if(!db.prepare('PRAGMA table_info(games2)').all().some(c=>c.name==='fingerprint')){
    db.exec('ALTER TABLE games2 ADD COLUMN fingerprint BLOB; ALTER TABLE games2 ADD COLUMN flagged INTEGER NOT NULL DEFAULT 0;');
  }
  db.exec('CREATE INDEX IF NOT EXISTS repeated2 ON games2(fingerprint,ts) WHERE fingerprint IS NOT NULL;');
  const insert=db.prepare(`INSERT OR IGNORE INTO games2(lane,id,rules,ts,${fields},fingerprint)
     VALUES(${Array(fields.length+5).fill('?').join(',')})`);
  const repeats=db.prepare('SELECT count(*) n FROM games2 WHERE fingerprint=? AND ts>?');
  const flag=db.prepare('UPDATE games2 SET flagged=1 WHERE fingerprint=? AND ts>? AND flagged=0');
  const live=db.prepare('SELECT * FROM live2 WHERE rules=?');
  const history=db.prepare('SELECT version,created,length(body) bytes FROM releases2 WHERE rules=? ORDER BY version DESC');
  const release=db.prepare('SELECT body FROM releases2 WHERE rules=? AND version=?');
  const increment=db.prepare(`INSERT INTO counts2 VALUES(?,?,?,?) ON CONFLICT(day,lane) DO UPDATE SET
    bad=bad+excluded.bad,duplicates=duplicates+excluded.duplicates`);
  // Aggregate in SQLite. Do not materialize the entire history or every rare skill tuple in JS.
  const input=['','task,enemy,terrain','f1,f2,f3'].map(group=>{
    const select=['task','enemy','terrain','f1','f2','f3'].map(k=>group.split(',').includes(k)?k:'0 AS '+k);
    return db.prepare(`SELECT lane,kind,role,${select},count(*) n,sum(moved) moves,
      sum(value) total,sum(moved*value) movedSum,sum(lead*moved) lead,
      sum(command) command,sum(intelligence) intelligence,sum(strength) strength,sum(aptitude) aptitude
      FROM (SELECT *,CASE WHEN outcome=0 THEN score ELSE round(.75*score+CASE WHEN outcome=1 THEN 250 ELSE 0 END) END AS value
        FROM games2 WHERE rules=? AND lane!='test' AND flagged=0 AND ts>?
        ${group==='f1,f2,f3'?'AND (f1>0 OR f2>0 OR f3>0)':''})
      GROUP BY lane,kind,role${group?','+group:''} HAVING count(*)>=CASE WHEN lane='player' THEN 12 ELSE 24 END`);
  });
  const cache=new Map();
  let lastSweep=-1;
  function sweep(now){
    if (now-lastSweep<60) return;
    lastSweep=now;
    const before=now-30*DAY;
    db.prepare("UPDATE live2 SET dirty=1 WHERE rules IN (SELECT DISTINCT rules FROM games2 WHERE ts<=? AND lane!='test')").run(before);
    db.prepare('DELETE FROM games2 WHERE ts<=?').run(before);
    db.prepare('DELETE FROM counts2 WHERE day<?').run(Math.floor(before/DAY));
    db.prepare('DELETE FROM releases2 WHERE created<=?').run(before);
    db.prepare('UPDATE live2 SET active=0,pinned=0,dirty=1 WHERE active!=0 AND active NOT IN (SELECT version FROM releases2)').run();
    db.prepare('DELETE FROM live2 WHERE updated<=? AND rules NOT IN (SELECT DISTINCT rules FROM games2)').run(before);
    cache.clear();
  }
  function ingest(data,lane,now) {
    if(!lanes.includes(lane) || !data || data.schema!==2 || !rulesOk(data.rules) ||
       Object.keys(data).length!==3 || !Array.isArray(data.rows) || !data.rows.length ||
       data.rows.length>(lane==='player'?16:512) || !data.rows.every(valid)) fault(400,'sample');
    const {rules,rows}=data;
    if(!live.get(rules) && db.prepare('SELECT count(*) n FROM live2').get().n>=256) fault(503,'rules-limit');
    if(db.prepare('SELECT count(*) n FROM games2 WHERE lane=?').get(lane).n+rows.length>
       (lane==='test'?10000:250000)) fault(503,'capacity');
    return transaction(db,()=>{
      let accepted=0;
      // Quarantine bursts of identical player results with distinct IDs. Never fingerprint the device or IP.
      const changed=new Set();
      for(const r of rows){
        const values=fields.map(k=>r[k]);
        const signature=lane==='player'?createHash('sha256').update(rules+'|'+values.join(',')).digest('hex'):null;
        const added=insert.run(lane,r.id,rules,now,...values,signature).changes;
        if(added && signature)changed.add(signature);
        accepted+=added;
      }
      for(const signature of changed){
        if(repeats.get(signature,now-60).n>=32)flag.run(signature,now-60);
      }
      if(accepted) db.prepare(`INSERT INTO live2 VALUES(?,0,0,0,?,?) ON CONFLICT(rules) DO UPDATE SET
        dirty=max(dirty,excluded.dirty),updated=excluded.updated`).run(rules,now,+(lane!=='test'));
      increment.run(Math.floor(now/DAY),lane,0,rows.length-accepted);
      return {schema:2,accepted};
    });
  }
  function publish(rules,now,action,version) {
    if(!rulesOk(rules)) fault(400,'rules');
    const l=live.get(rules);
    if(!l) fault(404,'unknown-rules');
    let active=l.active;
    if(action==='rollback') {
      if(!Number.isSafeInteger(version) || !release.get(rules,version)) fault(404,'version');
      active=version;
    } else if(!['auto','publish','resume'].includes(action)) fault(400,'action');
    return transaction(db,()=>{
      if(action!=='rollback'){
        const body=JSON.stringify(learn(input,rules,now-30*DAY));
        if(release.get(rules,active)?.body!==body)
          active=db.prepare('INSERT INTO releases2(rules,created,body) VALUES(?,?,?)').run(rules,now,body).lastInsertRowid;
      }
      const revision=l.revision+Number(l.active!==active);
      db.prepare('UPDATE live2 SET active=?,pinned=?,revision=?,updated=?,dirty=? WHERE rules=?')
        .run(active,+['publish','rollback'].includes(action),revision,now,action==='rollback'?1:0,rules);
      db.prepare(`DELETE FROM releases2 WHERE rules=? AND version!=? AND version NOT IN
        (SELECT version FROM releases2 WHERE rules=? ORDER BY version DESC LIMIT 12)`).run(rules,active,rules);
      cache.delete(rules);
      return {version:active,revision};
    });
  }
  function refresh(now){
    sweep(now);
    // Only existing rulesets can trigger work, never an arbitrary public GET.
    const jobs=db.prepare('SELECT rules FROM live2 WHERE dirty=1 AND pinned=0 ORDER BY updated LIMIT 8').all();
    for(const j of jobs) publish(j.rules,now,'auto');
  }
  function model(rules,now) {
    if(!rulesOk(rules)) fault(400,'rules');
    if(cache.has(rules) && now-cache.get(rules).generated<60) return cache.get(rules);
    const l=live.get(rules);
    const result={schema:2,rules,generated:now,version:l?.active||0,revision:l?.revision||0,
      rows:JSON.parse(release.get(rules,l?.active||0)?.body||'[]')};
    if(l) cache.set(rules,result);
    return result;
  }
  function status(rules,now) {
    const groups=db.prepare('SELECT rules,active,pinned,revision,dirty FROM live2 ORDER BY updated DESC').all();
    rules=rules||groups[0]?.rules;
    if(rules && !rulesOk(rules)) fault(400,'rules');
    const today=Math.floor(now/DAY);
    const stats=db.prepare(`SELECT lane,count(*) n,sum(ts>=?) today,sum(moved) moves,
      sum(outcome=1 AND moved=1) moveWins,sum(moved=1 AND outcome!=0) moveResolved,
      sum(outcome!=0) resolved,round(avg(score)) score FROM games2 WHERE rules=? AND flagged=0 GROUP BY lane`).all(today*DAY,rules||'');
    const flagged=db.prepare('SELECT count(*) n FROM games2 WHERE rules=? AND flagged=1').get(rules||'').n;
    const quality=db.prepare('SELECT lane,sum(bad) bad,sum(duplicates) duplicates FROM counts2 GROUP BY lane').all();
    const routes=db.prepare(`SELECT lane,origin,destination,lead,count(*) n,round(avg(early)) early,round(avg(score)) score,
      sum(outcome=1) wins,sum(outcome!=0) resolved FROM games2 WHERE rules=? AND moved=1 AND flagged=0
      GROUP BY lane,origin,destination,lead ORDER BY n DESC`).all(rules||'');
    const list=db.prepare(`SELECT kind,role,task,enemy,terrain,f1,f2,f3,lane,count(*) n,round(avg(score)) score,
      sum(moved) moves,sum(outcome=1) wins,sum(outcome!=0) resolved FROM games2 WHERE rules=? AND lane=? AND flagged=0
      GROUP BY lane,kind,role,task,enemy,terrain,f1,f2,f3 ORDER BY n DESC,score DESC LIMIT 50`);
    const top=lanes.flatMap(lane=>list.all(rules||'',lane));
    const legacy=db.prepare('SELECT count(*) n FROM samples').get().n;
    return {groups,rules,stats,quality,top,legacy,routes,flagged,history:rules?history.all(rules):[],
      model:rules?model(rules,now):null};
  }
  const peers=new Map();
  let minute=-1, requests=0;
  async function handle(req,send) {
    const now=clock();
    try {
      if(req.method==='GET' && req.url.startsWith(ROOT+'model?rules='))
        return send(200,model(req.url.slice((ROOT+'model?rules=').length),now));
      if(req.method!=='POST'||req.url!==ROOT+'samples')return send(404,{error:'route'});
      if(minute!==Math.floor(now/60)){minute=Math.floor(now/60);peers.clear();requests=0;}
      const address=req.socket.remoteAddress;
      const ip=address==='127.0.0.1'?req.headers['x-real-ip']||address:address;
      const n=peers.get(ip)||0;
      if(++requests>600||n>=6)return send(429,{error:'rate'});
      peers.set(ip,n+1);
      return send(200,ingest(await readJson(req,8192),'player',now));
    }catch(e){
      if(!e.status) throw e;
      if(req.method==='POST'&&e.status<500) increment.run(Math.floor(now/DAY),'player',1,0);
      send(e.status,{error:e.message});
    }
  }
  function admin(token){
    if(typeof token!=='string'||token.length<32) throw new Error('AI_ADMIN_TOKEN needs at least 32 characters');
    const secret=Buffer.from('Bearer '+token);
    const files=new Map([['/','admin.html'],['/app.js','admin.js'],['/app.css','admin.css']]);
    return http.createServer({requestTimeout:10000,headersTimeout:5000},async(req,res)=>{
      const send=(status,body,type='application/json')=>{
        res.writeHead(status,{'Content-Type':type+'; charset=utf-8','Cache-Control':'no-store',
          'Content-Security-Policy':"default-src 'self'; frame-ancestors 'none'; base-uri 'none'; object-src 'none'",
          'X-Content-Type-Options':'nosniff','Referrer-Policy':'no-referrer'});
        res.end(typeof body==='string'?body:JSON.stringify(body));
      };
      try{
        if(!/^(localhost|127\.0\.0\.1)(:\d+)?$/.test(req.headers.host||''))return send(403,{error:'host'});
        if(req.method==='GET'&&files.has(req.url))return send(200,readFileSync(join(__dirname,files.get(req.url)),'utf8'),
          req.url==='/'?'text/html':req.url.endsWith('.js')?'text/javascript':'text/css');
        const auth=Buffer.from(req.headers.authorization||'');
        if(auth.length!==secret.length || !timingSafeEqual(auth,secret))return send(401,{error:'unauthorized'});
        const url=new URL(req.url,'http://localhost');
        const now=clock();
        if(req.method==='GET'&&url.pathname==='/api/status')return send(200,status(url.searchParams.get('rules'),now));
        if(req.method==='POST'&&url.pathname==='/api/release'){
          const {rules,action,version}=await readJson(req,1024);
          if(!['publish','rollback','resume'].includes(action))fault(400,'action');
          return send(200,publish(rules,now,action,version));
        }
        if(req.method==='POST'&&['/api/selfplay','/api/test'].includes(req.url)){
          return send(200,ingest(await readJson(req,262144),req.url.slice(5),now));
        }
        send(404,{error:'route'});
      }catch(e){send(e.status||500,{error:e.status?e.message:'internal'});}
    });
  }
  return {handle,refresh,admin};
}
module.exports={createLearning};
