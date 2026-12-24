'use strict';
// Node 24 LTS, zero npm dependencies. Public routes live behind a reverse proxy.
const http = require('node:http');
const { DatabaseSync } = require('node:sqlite');
const { join } = require('node:path');
const { mkdirSync } = require('node:fs');
const prefix = '/ai-learning/v1/';
const day = 86400;

function valid(row) {
  const int = (n, min, max) => Number.isInteger(n) && n >= min && n <= max;
  return row && typeof row === 'object' && Object.keys(row).length === 5 &&
    typeof row.id === 'string' && /^[0-9a-f]{32}$/.test(row.id) &&
    int(row.kind, 1, 5) && int(row.role, 1, 6) &&
    int(row.score, 0, 1000) && int(row.moved, 0, 1);
}

function createService(file, clock = () => Math.floor(Date.now() / 1000)) {
  const db = new DatabaseSync(file);
  db.exec(`PRAGMA journal_mode=WAL;
    CREATE TABLE IF NOT EXISTS samples (
      id TEXT PRIMARY KEY, ts INTEGER NOT NULL, kind INTEGER NOT NULL,
      role INTEGER NOT NULL, score INTEGER NOT NULL, moved INTEGER NOT NULL
    ) WITHOUT ROWID;
    CREATE INDEX IF NOT EXISTS ts_idx ON samples(ts);`);
  const insert = db.prepare('INSERT OR IGNORE INTO samples VALUES(?,?,?,?,?,?)');
  const expire = db.prepare('DELETE FROM samples WHERE ts <= ?');
  const total = db.prepare('SELECT count(*) AS n FROM samples');
  const aggregate = db.prepare(`SELECT kind, role, COUNT(*) n, SUM(score) points,
    SUM(moved) moves, SUM(moved*score) movePoints
    FROM samples GROUP BY kind,role ORDER BY kind,role`);
  const quotas = new Map();
  let model, deadline = 0, window = -1, requests = 0;
  function refresh(now) {
    if (model && now < deadline) return;
    expire.run(now - 30 * day);
    const rows = [];
    for (const r of aggregate.all()) {
      // Minimum support and shrinkage toward an even exchange. No caller-provided weights.
      const gain = (sum, n) => n < 12 ? 0 : Math.trunc((sum - 500 * n) / (n + 5));
      const bias = gain(r.points, r.n), moveBias = gain(r.movePoints, r.moves);
      if (Math.abs(bias) >= 80 || Math.abs(moveBias) >= 80) {
        rows.push({kind:r.kind, role:r.role, bias:Math.abs(bias) >= 80 ? bias : 0,
          moveBias:Math.abs(moveBias) >= 80 ? moveBias : 0});
      }
    }
    model = JSON.stringify({schema:1, generated:now, rows});
    deadline = now + 60;
  }
  refresh(clock());
  const v2=require('./learning-v2.cjs').createLearning(db,clock);
  v2.refresh(clock());
  const server = http.createServer({requestTimeout:10000, headersTimeout:5000, maxHeaderSize:4096}, async (req,res) => {
    function send(status, data) {
      res.writeHead(status, {'Content-Type':'application/json; charset=utf-8',
        'Cache-Control':'no-store', 'X-Content-Type-Options':'nosniff'});
      res.end(typeof data === 'string' ? data : JSON.stringify(data));
    }
    const now = clock();
    try {
      if (req.url.startsWith('/ai-learning/v2/')) return await v2.handle(req,send);
      if (req.url === prefix+'model' && req.method === 'GET') {
        refresh(now);
        return send(200,model);
      }
      if (req.method !== 'POST' || req.url !== prefix+'samples') return send(404,{error:'route'});
      const minute = Math.floor(now / 60);
      if (minute !== window) { quotas.clear(); window = minute; requests = 0; }
      // Only a loopback proxy may assert the peer address. It must overwrite X-Real-IP.
      const address = req.socket.remoteAddress;
      const peer = address === '127.0.0.1' ? req.headers['x-real-ip'] || address : address;
      const hits = quotas.get(peer) || 0;
      if (++requests > 600 || hits >= 6) return send(429,{error:'rate'});
      quotas.set(peer,hits+1);
      if (req.headers['content-type']?.split(';')[0] !== 'application/json') return send(415,{error:'type'});
      const chunks = [];
      let size = 0;
      for await (const part of req) {
        if ((size += part.length) > 4096) return send(413,{error:'size'});
        chunks.push(part);
      }
      let data;
      try { data = JSON.parse(Buffer.concat(chunks).toString('utf8')); }
      catch { return send(400,{error:'json'}); }
      if (!data || data.schema !== 1 || Object.keys(data).length !== 2 ||
          !Array.isArray(data.rows) || data.rows.length < 1 || data.rows.length > 16 ||
          !data.rows.every(valid)) return send(400,{error:'sample'});
      refresh(now);
      if (total.get().n + data.rows.length > 500000) return send(503,{error:'capacity'});
      let accepted = 0;
      db.exec('BEGIN IMMEDIATE');
      try {
        for (const r of data.rows) accepted += insert.run(r.id,now,r.kind,r.role,r.score,r.moved).changes;
        db.exec('COMMIT');
      } catch (error) { db.exec('ROLLBACK'); throw error; }
      send(200,{schema:1,accepted});
    } catch (error) {
      console.error('AI learning request failed',error.code || 'internal');
      if (!res.headersSent) send(500,{error:'internal'});
    }
  });
  const cleanup = setInterval(() => {
    try { refresh(clock()); v2.refresh(clock()); } catch (error) { console.error('Model refresh failed',error.code); }
  },60000);
  cleanup.unref();
  server.on('close',()=>{clearInterval(cleanup); db.close();});
  server.learning=v2;
  return server;
}
module.exports = {createService};
if (require.main === module) {
  const dir = process.env.AI_DATA || join(require('node:os').homedir(),'.sango-ai-learning');
  mkdirSync(dir,{recursive:true,mode:0o700});
  const server = createService(join(dir,'learning.sqlite'));
  const port = Number(process.env.PORT || 3018);
  server.listen(port,'127.0.0.1',()=>console.log('AI learning listening on 127.0.0.1:'+port+prefix));
  const admin=process.env.AI_ADMIN_TOKEN ? server.learning.admin(process.env.AI_ADMIN_TOKEN) : null;
  if(admin)admin.listen(Number(process.env.AI_ADMIN_PORT||3019),'127.0.0.1');
  for (const signal of ['SIGTERM','SIGINT']) process.on(signal,()=>{admin?.close();server.close();});
}
