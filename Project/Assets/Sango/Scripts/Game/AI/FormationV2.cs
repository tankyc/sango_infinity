using System;
using System.Collections.Generic;
using Sango.Mod;

namespace Sango.Core
{
    [Serializable]
    public sealed class BattleSample
    {
        public string id;
        public int kind, role, enemy, task, terrain, f1, f2, f3;
        public int command, strength, intelligence, aptitude;
        public int moved, lead, origin, destination, early, score, outcome, duration;
        public void ForgetMove() { moved=lead=origin=destination=0; }
    }

    [Serializable]
    public sealed class BattleBatch
    {
        public int schema=2;
        public string rules;
        public List<BattleSample> rows=new List<BattleSample>();
    }

    [Serializable]
    public sealed class FormationPattern
    {
        public int kind, role, task, enemy, terrain, f1, f2, f3, bot, n, moves, bias, moveBias;
        public int lead, command, strength, intelligence, aptitude;
        internal bool Skills => f1!=0 || f2!=0 || f3!=0;
        internal int Size => role==1 ? 1 : role<=4 ? 2 : 3;
        internal bool Complete => f1>0 && (Size<2 || f2>0) && (Size<3 || f3>0);
        [NonSerialized] internal TroopTeam slots;
        internal bool Valid()
        {
            int min=bot==0 ? 12 : 24, cap=bot==0 ? 160 : 40;
            return kind>=1 && kind<=5 && role>=1 && role<=6 && bot>=0 && bot<=1 &&
                n>=min && n<=250000 && moves>=0 && moves<=n && (moveBias==0 || moves>=min) &&
                bias>=-cap && bias<=cap && moveBias>=-cap && moveBias<=cap &&
                (bias!=0 || moveBias!=0) && (bias==0 || Math.Abs(bias)>=(bot==0?80:40)) &&
                (moveBias==0 || Math.Abs(moveBias)>=(bot==0?80:40)) &&
                command>=0 && command<=5 && strength>=0 && strength<=5 && intelligence>=0 && intelligence<=5 &&
                aptitude>=0 && aptitude<=9 && lead>=0 && lead<=2 &&
                f1>=0 && f1<=1000000 && f2>=0 && f2<=1000000 && f3>=0 && f3<=1000000 &&
                (Size>1 || f2==0) && (Size>2 || f3==0) &&
                (task==0 ? enemy==0 && terrain==0 : !Skills && task>=1 && task<=5 &&
                    enemy>=1 && enemy<=5 && terrain>=1 && terrain<=4);
        }
    }

    [Serializable]
    public sealed class FormationBook
    {
        public int schema, version, revision;
        public string rules;
        public long generated;
        public FormationPattern[] rows;
        [NonSerialized] List<FormationPattern>[] index;
        [NonSerialized] internal List<FormationPattern> prototypes;
        public bool ValidTimestamp(long now) => generated>0 && generated<=now+300;
        public bool Validate(string expected,long now)
        {
            if(schema!=2 || rules!=expected || string.IsNullOrEmpty(rules) || rules.Length!=16 ||
                revision<0 || version<0 || !ValidTimestamp(now) || rows==null || rows.Length>150 ||
                (rows.Length>0 && (version==0 || revision==0))) return false;
            var keys=new HashSet<(int,int,int,int,int,int,int,int)>();
            var next=new List<FormationPattern>[37];
            var candidates=new List<FormationPattern>(12);
            foreach(var p in rows)
            {
                if(p==null || !p.Valid() || !keys.Add((p.kind*6+p.role,p.bot,p.task,p.enemy,p.terrain,p.f1,p.f2,p.f3)))
                    return false;
                int key=p.kind*6+p.role;
                (next[key]??=new List<FormationPattern>()).Add(p);
                if(p.Complete && (p.bias>0 || p.moveBias>0))
                {
                    p.slots=new TroopTeam { minTroops=3000, featureIds=p.Size==1?new[]{p.f1}:
                        p.Size==2?new[]{p.f1,p.f2}:new[]{p.f1,p.f2,p.f3} };
                    candidates.Add(p);
                }
            }
            index=next;
            prototypes=candidates;
            return true;
        }

        // Select a single estimate. Correlated role, context and skill rows never stack.
        internal int Bonus(int kind,int role,bool move,int task,int enemy,int terrain,
            Person a,Person b,Person c,int aptitude,int availableLead)
        {
            if(index==null || kind<1 || kind>5 || role<1 || role>6) return 0;
            var list=index[kind*6+role];
            if(list==null) return 0;
            int best=0,result=0;
            foreach(var p in list)
            {
                int value=move?p.moveBias:p.bias;
                if(value==0) continue;
                int priority=(p.bot==0?8:0)+(p.Skills?3:p.task>0?2:1);
                if(priority<=best) continue;
                if(p.task!=0 && (task!=p.task || enemy!=p.enemy || terrain!=p.terrain)) continue;
                if(p.Skills && (a==null || !BattleLearning.Has(a,p.f1) ||
                    !BattleLearning.Has(b,p.f2) || !BattleLearning.Has(c,p.f3))) continue;
                int adjusted=value/40;
                if(a!=null && adjusted>0)
                {
                    int iq=Math.Max(a.Intelligence,Math.Max(b?.Intelligence??0,c?.Intelligence??0));
                    int power=Math.Max(a.Strength,Math.Max(b?.Strength??0,c?.Strength??0));
                    if(a.Command/20+1<p.command || iq/20+1<p.intelligence || power/20+1<p.strength ||
                       aptitude+1<p.aptitude) adjusted/=2;
                    // Compare time after arrival, not the travel time itself.
                    if(move && availableLead>=0 && availableLead<p.lead) adjusted/=2;
                }
                best=priority;
                result=adjusted;
            }
            return result;
        }
    }

    // Per-scenario compatibility key. It never contains a player or scenario identifier.
    internal static class FormationRuleset
    {
        internal static string Key(Scenario s)
        {
            ulong hash=14695981039346656037UL;
            void Mix(int v) { unchecked { hash=(hash^(uint)v)*1099511628211UL; } }
            void Word(string value) { if(value!=null) foreach(char c in value) Mix(c); Mix(-1); }
            Word("formation-2.0");
            var mods=ModManager.Instance.mEnabledModList;
            if(mods!=null) foreach(var mod in mods) { Word(mod?.Id); Word(mod?.Version); }
            if(s.CommonData!=null)
            {
                var types=s.CommonData.TroopTypes.objects;
                var ids=new List<int>(types.Keys);
                ids.Sort();
                foreach(int id in ids)
                {
                    var t=types[id];
                    if(t==null) continue;
                    Mix(t.Id); Mix(t.kind); Mix(t.atk); Mix(t.def); Mix(t.influenceAbility);
                    Mix(t.isLand?1:0); Mix(t.isFight?1:0);
                    if(t.matchFeatures!=null) foreach(int f in t.matchFeatures)Mix(f);
                    Mix(-2);
                }
                var skills=s.CommonData.Features.objects;
                ids.Clear(); ids.AddRange(skills.Keys); ids.Sort();
                foreach(int id in ids)
                {
                    var f=skills[id];
                    if(f==null)continue;
                    Mix(id); Mix(f.kind);
                    if(f.matchTroopKinds!=null)foreach(int k in f.matchTroopKinds)Mix(k);
                    Mix(-3);
                }
            }
            var matrix=s.Variables?.troops_type_restraint;
            if(matrix!=null) foreach(var r in matrix) if(r!=null) foreach(float f in r) Mix((int)(f*10000));
            return hash.ToString("x16");
        }
    }

    // Runtime-only tracking: traces and consent are never serialized into a save.
    internal sealed class BattleLearning
    {
        static readonly List<Feature> scratch=new List<Feature>(16);
        static readonly int mask=Feature.KindMask(FeatureKindType.TroopAttack) |
            Feature.KindMask(FeatureKindType.TroopDefence) | Feature.KindMask(FeatureKindType.TroopMove) |
            Feature.KindMask(FeatureKindType.TroopStrategy) | Feature.KindMask(FeatureKindType.TroopSupport);
        internal static bool Has(Person p,int id)
        {
            if(id==0) return true;
            if(p==null) return false;
            scratch.Clear();
            p.CollectEffectiveFeatures(mask,scratch);
            foreach(var f in scratch) if(f.Id==id) return true;
            return false;
        }
        static int Skill(Person p,int kind)
        {
            if(p==null) return 0;
            scratch.Clear();
            p.CollectEffectiveFeatures(mask,scratch);
            int best=0,priority=0;
            foreach(var f in scratch)
            {
                if(f.Id<1 || f.Id>1000000) continue;
                int score=f.matchTroopKinds!=null && Array.IndexOf(f.matchTroopKinds,kind)>=0 ? 2 : 1;
                if(score>priority || score==priority && f.Id<best){best=f.Id;priority=score;}
            }
            return best;
        }
        internal static int CityBand(City city) => city==null?0:!city.IsCity()?3:city.IsBorderCity?2:1;
        internal static int Ground(Cell cell)
        {
            if(cell?.TerrainType?.isWater==true) return 2;
            if(cell?.BelongCity!=null && !cell.BelongCity.IsCity()) return 3;
            return cell?.TerrainType?.posKind==4 ? 4 : 1;
        }
        internal static int Task(FormationTask t) => t==FormationTask.Siege?1:t==FormationTask.Defend?2:
            t==FormationTask.DriveOut?3:t==FormationTask.Aid?4:5;
        internal sealed class Trace
        {
            internal BattleSample row;
            internal int start,owner,target,hit,lost,earlyHit,earlyLost;
            internal Troop troop,marked;
            internal bool removed,dead,won,bot;
        }
        readonly Dictionary<Troop,Trace> active=new Dictionary<Troop,Trace>();
        readonly List<Troop> finished=new List<Troop>();
        internal static bool Simulating => ScenarioTestDriver.IsRunning && simulation!=null;
        static BattleBatch simulation;
        internal static void StartSimulation(bool enabled) { simulation=enabled?new BattleBatch():null; }
        internal static BattleBatch FinishSimulation(){var b=simulation;simulation=null;return b;}

        static int Band(int value) => Math.Max(0,Math.Min(5,value/20));
        Trace Start(Troop t,Troop foe,Scenario s,AIPlanningState state,bool bot)
        {
            if(active.TryGetValue(t,out var existing))
            {
                if(!bot && (!t.IsPlayerControl || t.learningEpoch!=FormationSync.Consent))
                {active.Remove(t);return null;}
                return existing;
            }
            if(t.learningRecorded || active.Count>=256 || t.Leader==null || t.troops<=0 || foe.troops<=0 ||
                (!bot && (!t.formationManual || !t.IsPlayerControl || t.learningEpoch!=FormationSync.Consent)) ||
                t.IsTransport || foe.IsTransport) return null;
            t.learningRecorded=true;
            int kind=t.LandTroopType?.kind??0, enemy=foe.LandTroopType?.kind??0;
            if(kind<1 || kind>5 || enemy<1 || enemy>5 || (long)t.troops*5<(long)foe.troops*4 ||
                (long)foe.troops*5<(long)t.troops*4) return null;
            var a=t.Leader; var b=t.Member1; var c=t.Member2;
            if(b==null){ b=c;c=null; }
            var zone=t.cell?.BelongCity;
            var mission=(MissionType)t.missionType;
            bool attack=mission==MissionType.TroopOccupyCity || mission==MissionType.TroopHarassCity ||
                t.deployType==(int)TroopDeployType.Attack && t.deployTarget>0;
            bool hunt=mission==MissionType.TroopDestroyTroop || mission==MissionType.TroopBanishTroop;
            bool aid=mission==MissionType.TroopSupportCity || mission==MissionType.TroopProtectCity && t.missionTarget!=t.BelongCity?.Id;
            int task=attack?1:hunt?3:aid?4:zone?.BelongForce==t.BelongForce?2:5;
            int target=attack && t.deployTarget>0?t.deployTarget:
                attack || aid || mission==MissionType.TroopProtectCity ? t.missionTarget : task==2?zone.Id:0;
            int level=Troop.CheckTroopTypeLevel(t.LandTroopType,a);
            if(b!=null) level=Math.Max(level,Troop.CheckTroopTypeLevel(t.LandTroopType,b));
            if(c!=null) level=Math.Max(level,Troop.CheckTroopTypeLevel(t.LandTroopType,c));
            var row=new BattleSample {
                id=bot?Guid.NewGuid().ToString("N"):t.formationUpload,kind=kind,enemy=enemy,task=task,terrain=Ground(t.cell),
                role=AIPlanningState.Role(a,b,c), f1=Skill(a,kind),f2=Skill(b,kind),f3=Skill(c,kind),
                command=Band(a.Command),strength=Band(Math.Max(a.Strength,Math.Max(b?.Strength??0,c?.Strength??0))),
                intelligence=Band(Math.Max(a.Intelligence,Math.Max(b?.Intelligence??0,c?.Intelligence??0))),
                aptitude=Math.Max(0,Math.Min(9,level)) };
            if(string.IsNullOrEmpty(row.id))return null;
            if(bot || FormationSync.Demonstrate)
                foreach(var m in state.moves)
                {
                    int age=s.TurnCount-m.ready;
                    if(m.demo==bot || m.deployed || m.origin==0 || m.ready<0 || age<0 || age>2 ||
                        m.destination!=t.BelongCity?.Id || m.owner!=t.BelongForce.Id ||
                        m.person!=a.Id && m.person!=b?.Id && m.person!=c?.Id) continue;
                    row.moved=1; row.lead=age; row.origin=m.origin; row.destination=CityBand(t.BelongCity);
                    break;
                }
            var trace=new Trace { row=row,troop=t,owner=t.BelongForce.Id,target=target,start=s.TurnCount,bot=bot,
                marked=task==3?s.troopsSet.Get(t.missionTarget):null };
            active.Add(t,trace);
            return trace;
        }

        internal static void Before(Troop a,Troop b,out Trace left,out Trace right)
        {
            left=right=null;
            bool bot=Simulating;
            if(!bot && !FormationSync.Extended || a==null || b==null || a.BelongForce==null || b.BelongForce==null ||
                (bot ? a.IsPlayer || b.IsPlayer : a.IsPlayer==b.IsPlayer) || !a.BelongForce.IsEnemy(b.BelongForce)) return;
            var s=Scenario.Cur;
            if(s==null) return;
            var state=AIPlanningState.Of(s);
            var book=state.battles??=new BattleLearning();
            if(bot || a.IsPlayer) left=book.Start(a,b,s,state,bot);
            if(bot || b.IsPlayer) right=book.Start(b,a,s,state,bot);
        }
        internal static void Damage(Trace a,Trace b,int before,int after)
        {
            int loss=Math.Max(0,before-Math.Max(0,after));
            if(a!=null){a.hit+=loss; if(Scenario.Cur.TurnCount-a.start<3)a.earlyHit+=loss;}
            if(b!=null){b.lost+=loss; if(Scenario.Cur.TurnCount-b.start<3)b.earlyLost+=loss;}
        }
        internal void Removed(Troop t,bool destroyed)
        {
            if(t==null) return;
            if(active.TryGetValue(t,out var r)){ r.removed=true;r.dead|=destroyed; }
            if(destroyed)foreach(var x in active.Values) if(x.marked==t)x.won=true;
        }
        internal void Revoke(bool all)
        {
            if(all)active.Clear();
            else foreach(var r in active.Values)r.row.ForgetMove();
        }

        internal void EndTurn(Scenario s,AIPlanningState state)
        {
            finished.Clear();
            foreach(var tr in active.Values)
            {
                var r=tr.row;
                int age=s.TurnCount-tr.start+1;
                var city=tr.target>0?s.citySet.Get(tr.target):null;
                bool captured=r.task==1 && city?.BelongForce?.Id==tr.owner;
                bool fell=(r.task==2 || r.task==4) && city!=null && city.BelongForce?.Id!=tr.owner;
                if(!tr.removed && !tr.won && !captured && !fell && age<24) continue;
                finished.Add(tr.troop);
                if(tr.hit+tr.lost<=0 || age<=0)continue;
                r.duration=Math.Min(24,age);
                r.early=FormationRules.Exchange(tr.earlyHit,tr.earlyLost);
                r.score=FormationRules.Exchange(tr.hit,tr.lost);
                r.outcome=tr.dead || fell?2:tr.won || captured?1:0;
                string rules=state.Rules(s);
                if(tr.bot)
                {
                    if(simulation==null)continue;
                    simulation.rules??=rules;
                    if(simulation.rules==rules && simulation.rows.Count<512)simulation.rows.Add(r);
                }
                else if(FormationSync.Extended && tr.troop.learningEpoch==FormationSync.Consent)
                {
                    if(!FormationSync.Demonstrate)r.ForgetMove();
                    FormationSync.EnqueueV2(rules,r);
                }
            }
            foreach(var t in finished)active.Remove(t);
            finished.Clear();
        }
    }
}
