'use strict';
const el=id=>document.getElementById(id);
const labels={player:'玩家',selfplay:'AI 自对战',test:'测试'};
const kind=['通用','剑','枪','戟','弩','骑'], role=['通用','单将','双人补智','双人补武','双人其他','三人补智','三人其他'];
const task=['通用','攻城','守城','驱逐','增援','野战'],terrain=['通用','陆地','水域','港关','森林'];
let token='',data,seq=0;
const pct=(a,b)=>b?(100*a/b).toFixed(1)+'%':'—';
const skill=r=>[r.f1,r.f2,r.f3].map(n=>n||'·').join(' / ');
const label=(r)=>[kind[r.kind]+' · '+role[r.role],skill(r),task[r.task],kind[r.enemy],terrain[r.terrain]];
const headings=['搭配','特技','任务','敌军','地形'];
function element(tag,text){const node=document.createElement(tag);node.textContent=text;return node;}
function table(id,headers,rows){
  const box=el(id);box.replaceChildren();
  if(!rows.length){box.append(element('p','暂无符合条件的数据'));return;}
  const wrap=document.createElement('div'),t=document.createElement('table');wrap.className='scroll';
  for(const [i,row] of [headers,...rows].entries()){
    const tr=document.createElement('tr');
    for(const value of row)tr.append(element(i?'td':'th',value));
    t.append(tr);
  }
  wrap.append(t);box.append(wrap);
}
async function request(url,body){
  const res=await fetch(url,{headers:{Authorization:'Bearer '+token,'Content-Type':'application/json'},
    method:body?'POST':'GET',body:body?JSON.stringify(body):undefined,cache:'no-store'});
  const result=await res.json();
  if(!res.ok)throw Error(res.status===401?'管理令牌无效':'请求失败 · '+result.error);
  return result;
}
function showTop(){
  const band=['未知','后方城','边境城','港关'];
  table('routes',['出发','目的地','到位后参战','样本','前三轮','最终战果分','已知任务成功率'],
    data.routes.filter(r=>r.lane===el('filter').value).map(r=>[band[r.origin],band[r.destination],r.lead+' 轮',r.n,r.early,r.score,pct(r.wins,r.resolved)]));
  table('top',[...headings,'样本','战果分','调动','已知任务成功率'],
    data.top.filter(r=>r.lane===el('filter').value).map(r=>[...label(r),r.n,r.score,r.moves,pct(r.wins,r.resolved)]));
}
function render(){
  const {groups,rules,stats,history,model,quality,legacy}=data;
  el('rules').replaceChildren(...groups.map(r=>new Option(r.rules,r.rules,false,r.rules===rules)));
  el('updated').textContent='更新于 '+new Date().toLocaleTimeString()+'　·　今日以 UTC 统计';
  const g=groups.find(r=>r.rules===rules),p=stats.find(r=>r.lane==='player'),rows=model?.rows||[];
  el('cards').replaceChildren();
  for(const [key,num] of [['今日玩家样本',p?.today||0],['30 天玩家样本',p?.n||0],
      ['可用权重',rows.length],['兵种与岗位覆盖',new Set(rows.map(r=>r.kind*6+r.role)).size+' / 30']]){
    const card=element('article',key);card.append(element('b',num));el('cards').append(card);
  }
  table('sources',['来源','今日新增','近 30 天','调动次数','调动成功率','任务结果覆盖','平均战果分'],
    stats.map(r=>[labels[r.lane],r.today,r.n,r.moves,pct(r.moveWins,r.moveResolved),pct(r.resolved,r.n),r.score]));
  el('quality').textContent='本组隔离 '+data.flagged+' 条　|　全部规则组 · V1 留存 '+legacy+' 条　·　V2 无效批次 '+
     quality.reduce((x,y)=>x+y.bad,0)+'　·　重复样本 '+quality.reduce((x,y)=>x+y.duplicates,0);
  el('releaseState').textContent=g?'版本 '+g.active+'　'+(g.pinned?'已固定':g.dirty?'等待更新':'自动更新'):'尚无规则组';
  el('history').replaceChildren(...history.filter(h=>h.version!==g?.active).map(h=>new Option(
    'v'+h.version+' · '+new Date(h.created*1000).toLocaleString(),h.version)));
  el('rollback').disabled=!el('history').value;
  el('resume').disabled=!g?.pinned;el('publish').disabled=!g;
  table('patterns',[...headings,'来源','样本','编队权重','调动权重','到位后参战'],
    rows.map(r=>[...label(r),r.bot?'AI':'玩家',r.n,r.bias,r.moveBias,r.moveBias?r.lead+' 轮':'—']));
  showTop();
}
async function load(rules='',msg=''){
  const ticket=++seq;
  const result=await request('/api/status?rules='+encodeURIComponent(rules));
  if(ticket!==seq)return;
  data=result;
  el('login').hidden=true;el('panel').hidden=el('logout').hidden=false;
  el('notice').textContent=msg;render();
}
function on(id,event,handler){
  el(id).addEventListener(event,async e=>{
    e.preventDefault();
    try{await handler();}catch(err){el('notice').textContent=err.message;}
  });
}
on('login','submit',async()=>{token=el('token').value.trim();el('token').value='';await load();});
on('logout','click',()=>{token='';location.reload();});
on('rules','change',()=>load(el('rules').value));
on('filter','change',showTop);
on('refresh','click',()=>load(el('rules').value));
for(const action of ['publish','rollback','resume'])on(action,'click',async()=>{
  const rules=data.rules,version=Number(el('history').value);
  if(!confirm('确认对规则组 '+rules+' 执行「'+el(action).textContent+'」'+(action==='rollback'?' v'+version:'')+'？'))return;
  const result=await request('/api/release',{action,rules,version});
  await load(rules,'当前使用版本 '+result.version);
});
on('import','submit',async()=>{
  const file=el('file').files[0],lane=el('lane').value;
  if(!file||file.size>262144) throw Error('文件超过 256 KiB 或未选择');
  const batch=JSON.parse(await file.text());
  if(!confirm('导入 '+batch.rows.length+' 条记录至「'+labels[lane]+'」？'))return;
  const ack=await request('/api/'+lane,batch);
  await load(batch.rules,'成功新增 '+ack.accepted+' 条记录');
});
