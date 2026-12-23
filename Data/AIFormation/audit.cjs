// 只读。用原版开局名册检查样例身份槽及人数组成，不模拟游戏运行时的出征许可。
'use strict';
const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');
const root = path.resolve(__dirname, '../..');
const at = file => path.resolve(root, file);
function read(file) {
  const text = fs.readFileSync(at(file), 'utf8').replace(/^\uFEFF/, '');
  return JSON.parse(text.replace(/^\s*\/\/.*$/gm, ''));
}
const values = Object.values;
const base = read('Build/Content/Scenario/Scenario.json');
const troopTypes = read('Build/Content/Data/Common/TroopTypes.json').TroopTypes;
const features = read('Build/Content/Data/Common/Features.json').Features;
const examples = read('Data/AIFormation/TeamExamples.json').teams;
const mod = 'Build/Mods/c29wsv6b/';
const save = 'Build/Save/save_ai_cooperation.json';

function describeLibrary(file) {
  if (!fs.existsSync(at(file))) return;
  const teams = read(file).teams;
  const counts = { fixed: 0, feature: 0, fillOnly: 0, multipleSlots: 0 };
  for (const t of teams) {
    const a = t.memberPersonIds?.length || 0, b = t.featureIds?.length || 0;
    if (a) counts.fixed++;
    if (b) counts.feature++;
    if (!a && !b && t.fill) counts.fillOnly++;
    if (a + b + (t.fill ? t.fill.count || 3 : 0) > 1) counts.multipleSlots++;
  }
  console.log(file, teams.length, counts);
}

for (const dir of ['Build/Content/', mod]) describeLibrary(dir + 'Data/Common/RecommendedTroopTeams.json');
for (const file of ['Build/Content/Scenario/Scenario.json', save, mod + 'Scenario/Scenario1.json']) {
  if (!fs.existsSync(at(file))) continue;
  const s = read(file);
  console.log(file, '势力/据点/人物记录', [s.forceSet, s.citySet, s.personSet].map(x => values(x).length),
    '玩家势力数', s.Info.playerForceList?.length ?? '未设');
}
if (fs.existsSync(at('Build/Logs/scenario_test_report.json'))) {
  const report = read('Build/Logs/scenario_test_report.json');
  console.log('历史报告', report.seed, report.startTurn, report.endTurn, '通过', report.passed);
  console.table(report.perf?.filter(p => ['FrontPlan', 'PersonnelPlan', 'TroopAI', 'ScenarioRun'].includes(p.phase)) || []);
}

// 同城在籍是宽松条件。忽略行动状态、任务、装备、权限及其他出征成本。
const cities = new Map();
for (const p of values(base.personSet)) {
  if (!(p.BelongCity > 0 && p.BelongForce > 0 && p.state >= 1 && p.state <= 4)) continue;
  if ([2, 6].includes(p.type) || p.IsAlive === false) continue;
  const key = p.BelongForce + '/' + p.BelongCity;
  if (!cities.has(key)) cities.set(key, []);
  cities.get(key).push(p);
}
const has = (p, id) => p.FeatureList?.includes(id);
const stat = (p, key) => (Array.isArray(p[key]) ? p[key][0] : p[key]) ?? 0;
function matchesFill(p, fill) {
  return ['command', 'strength', 'intelligence'].every(k => stat(p, k) >= (fill[k] || 0))
    && (!fill.featureIds?.length || fill.featureIds.some(id => has(p, id)));
}
// 只判断有没有互不重复的人选组合。此处不复用游戏当前按槽贪心的结果。
function canFill(pool, slots, selected = []) {
  if (selected.length === slots.length) return true;
  const accepts = slots[selected.length];
  return pool.some(p => !selected.includes(p.Id) && accepts(p) && canFill(pool, slots, [...selected, p.Id]));
}
const one = { Id: 1, FeatureList: [35, 36] }, two = { Id: 2, FeatureList: [35] };
const probes = [35, 36].map(id => p => has(p, id));
assert(!canFill([one], probes));
assert(canFill([one, two], probes));
assert(!canFill([one, two], [p => p.Id === 1, p => has(p, 36)]));
assert(!matchesFill({ command: [90], strength: [50] }, { command: 75, strength: 80 }));

assert(examples.length > 0, '样例为空');
const names = new Set(), fullCities = new Set(), multiCities = new Set();
const rows = examples.map(t => {
  assert(t.name && !names.has(t.name), '队名缺失或重复');
  names.add(t.name);
  assert(troopTypes[t.troopTypeId]?.isLand && troopTypes[t.troopTypeId].isFight, t.name);
  const ids = t.memberPersonIds || [], feats = t.featureIds || [];
  assert.equal(new Set(ids).size, ids.length, t.name);
  ids.forEach(id => assert(base.personSet[id], t.name + ' 未找到武将 ' + id));
  [...feats, ...(t.fill?.featureIds || [])].forEach(id => assert(features[id], t.name + ' 未找到特技 ' + id));
  const required = [...ids.map(id => p => p.Id === id), ...feats.map(id => p => has(p, id))];
  const full = required.slice();
  if (t.fill) {
    const n = t.fill.count || 3 - required.length;
    for (let i = 0; i < n; i++) full.push(p => matchesFill(p, t.fill));
    if (!required.length) required.push(full[0]);
  }
  assert(required.length > 0 && full.length <= 3, t.name);
  let eligible = 0, complete = 0, capped = 0;
  for (const [key, pool] of cities) {
    if (!canFill(pool, required)) continue;
    eligible++;
    if (!canFill(pool, full)) continue;
    complete++;
    const limit = pool.length < 6 ? 1 : pool.length > 13 ? 3 : 2;
    if (full.length <= limit) {
      capped++;
      fullCities.add(key);
      if (full.length > 1) multiCities.add(key);
    }
  }
  return { 队伍: t.name, 兵种: troopTypes[t.troopTypeId].Name, 必需槽可齐: eligible,
    含补位可齐: complete, 再加人数上限: capped };
});
console.log(base.Info.name, '有候选的势力与据点组合数', cities.size, '各行独立计数');
console.table(rows);
console.log('含补位且计人数上限，按势力与据点去重', '多人样例', multiCities.size, '全部样例', fullCities.size);
console.log('仅核对名单与原始字段。人数上限用在籍人数近似，不能推定实战可用性、胜率或帧耗时。');
