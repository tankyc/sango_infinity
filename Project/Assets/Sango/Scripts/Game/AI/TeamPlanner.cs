using System;
using System.Collections.Generic;
using Sango.Mod;

namespace Sango.Core
{
    // Only the extra costs are tracked. EnterCity already returns carried goods, people and equipment.
    public sealed class FormationReceipt
    {
        public int city, owner, turn, food, gold, technique, ap;

        public void Refund(City home)
        {
            if (home == null || city != home.Id || owner != home.BelongForce?.Id) return;
            city = -1;
            if (food > 0) home.AddFood(food);
            if (gold > 0) home.AddGold(gold);
            home.BelongForce.RefundFormationTechnique(technique);
            if (ap > 0 && OutpostRuntime.orderResume && OutpostRuntime.orderCityId == home.Id &&
                OutpostRuntime.force == home.BelongForce && Scenario.Cur?.TurnCount == turn)
                OutpostRuntime.actionPoint += ap;
        }
    }

    public enum FormationTask { Defend, Siege, DriveOut, Aid, Garrison, Merge }

    // Synchronous main-thread search. Scratch candidates never own resources or trigger troop events.
    public static class TeamPlanner
    {
        public struct Pick
        {
            public Person a, b, c;
            public TroopType type;
            public int minimum, expected, priority;
            internal int provisions;
            internal TroopType boat;
            public float score;
            public int Count => c != null ? 3 : b != null ? 2 : a != null ? 1 : 0;
            public bool Has(Person p) => p != null && (p == a || p == b || p == c);
            public Person[] Members() => c != null ? new[] {a,b,c} : b != null ? new[] {a,b} : new[] {a};
        }

        static readonly List<Person> pool = new List<Person>(64);
        static readonly HashSet<int> readyIds = new HashSet<int>();
        static readonly List<Person> matched = new List<Person>(3);
        static readonly TroopTypePermissionSet permissions = new TroopTypePermissionSet();
        static readonly FormationProfile profile = new FormationProfile();
        static readonly Pick[] shortlist = new Pick[26];
        static readonly List<TroopTeam> templates = new List<TroopTeam>(12);
        static readonly Dictionary<int, List<TroopTeam>> byLeader = new Dictionary<int, List<TroopTeam>>();
        static readonly List<TroopTeam> generic = new List<TroopTeam>();
        static List<TroopTeam> indexed;
        static int indexedCount;
        public static int decisions, templatePicks, rejected, shadowDifferences;

        public static void Reset()
        {
            byLeader.Clear();
            generic.Clear();
            indexed = null;
            readyIds.Clear();
            templates.Clear();
            matched.Clear();
            pool.Clear();
            profile.Clear();
            Array.Clear(shortlist, 0, shortlist.Length);
            decisions = templatePicks = rejected = shadowDifferences = 0;
        }

        internal static List<TroopTeam> Library()
        {
            var recommended = RecommendedTroopTeams.All;
            if (recommended.Count != 0 || AIConfig.Instance.aiFormationTemplates == null ||
                AIConfig.Instance.aiFormationTemplates.Count == 0 || ModManager.Instance.mEnabledModList?.Count > 0)
                return recommended;
            return AIConfig.Instance.aiFormationTemplates ?? recommended;
        }

        static void Recall(int ring, int limit)
        {
            var all = Library();
            if (indexed != all || indexedCount != all.Count)
            {
                indexed = all;
                indexedCount = all.Count;
                byLeader.Clear();
                generic.Clear();
                foreach (var team in all)
                {
                    if (team == null || team.RequiredMemberCount > 3) continue;
                    if (!team.HasFixedMembers) { generic.Add(team); continue; }
                    int id = team.memberPersonIds[0];
                    if (!byLeader.TryGetValue(id, out var entries))
                        byLeader[id] = entries = new List<TroopTeam>();
                    entries.Add(team);
                }
            }
            templates.Clear();
            readyIds.Clear();
            for (int i = 0; i < pool.Count; i++) readyIds.Add(pool[i].Id);
            for (int i = 0; i < pool.Count && templates.Count < 8; i++)
                if (byLeader.TryGetValue(pool[i].Id, out var group))
                    AddMatching(group, ring, limit, 8);
            AddMatching(generic, ring, limit, 11);
        }

        static void AddMatching(List<TroopTeam> list, int ring, int limit, int cap)
        {
            for (int i = 0; i < list.Count && i < 64 && templates.Count < cap; i++)
            {
                var t = list[i];
                if (t.RequiredMemberCount > limit || !TroopTeamService.RingMatches(t,ring)) continue;
                if (t.HasFixedMembers)
                {
                    bool complete = true;
                    foreach (int id in t.memberPersonIds)
                        if (!readyIds.Contains(id)) { complete = false; break; }
                    if (!complete) continue;
                }
                templates.Add(t);
            }
        }

        internal static bool Ready(Person p, City city)
            => p != null && p.IsAlive && p.IsFree && !p.ActionOver && p.CanBeTroopMember &&
               p.BelongForce == city.BelongForce && p.BelongCity == city && p.CurrentCity == city;

        internal static bool Allowed(TroopType type, List<Person> people)
        {
            if (type.validItemId <= 0) return true;
            for (int i = 0; i < people.Count; i++)
                if (people[i].HasItem(type.validItemId)) return true;
            if (!FeaturePermission.HasAnyTroopTypePermission) return false;
            permissions.Clear();
            FeaturePermission.CollectTroopTypePermissions(people, permissions);
            return permissions.Allows(type);
        }

        static float Utility(Person p, TroopType type, Person leader)
        {
            if (leader == null)
                return 14 * TroopTeamMatcher.ScorePerson(p, type, out _) + p.Command * .26f +
                    Math.Min(12000, p.TroopsLimit) * .001f;
            return Math.Max(0, p.Intelligence - leader.Intelligence) * .35f +
                Math.Max(0, p.Command - leader.Command) * .25f + Math.Max(0, p.Strength - leader.Strength) * .2f +
                Math.Max(0, Troop.CheckTroopTypeLevel(type,p) - Troop.CheckTroopTypeLevel(type,leader)) * 5f;
        }

        static Person Best(TroopType type, Person leader, Person exclude, bool requireItem)
        {
            Person best = null;
            float high = float.MinValue;
            for (int i = 0; i < pool.Count; i++)
            {
                var p = pool[i];
                if (p == leader || p == exclude || requireItem && !p.HasItem(type.validItemId)) continue;
                float v = Utility(p,type,leader);
                if (v > high || v == high && (best == null || p.Id < best.Id)) { best = p; high = v; }
            }
            return best;
        }

        static void Offer(City city, FormationTask task, TroopType type, TroopTeam team, int available,
            int limit, float counter, ref int count)
        {
            if (matched.Count == 0 || matched.Count > limit || count == shortlist.Length || !Allowed(type,matched))
                return;
            var a = matched[0];
            int expected = city.troops < a.TroopsLimit * 2 ? city.troops / 2000 * 1000 : a.TroopsLimit;
            expected = city.itemStore.CheckCostMin(type.costItems, Math.Min(expected,available));
            int minimum = team?.EffectiveMinTroops ?? 1;
            if (expected < minimum || !type.CheckCost(city,expected)) return;
            Person b = matched.Count > 1 ? matched[1] : null;
            Person c = matched.Count > 2 ? matched[2] : null;
            int intelligence = a.Intelligence, strength = a.Strength, command = a.Command, level = 0, hits = 0;
            for (int i = 0; i < matched.Count; i++)
            {
                Person p = matched[i];
                intelligence = Math.Max(intelligence, p.Intelligence);
                strength = Math.Max(strength, p.Strength);
                command = Math.Max(command, p.Command);
                level = Math.Max(level,Troop.CheckTroopTypeLevel(type,p));
                TroopTeamMatcher.ScorePerson(p,type,out int h);
                hits = Math.Max(hits,h);
            }
            int role = AIPlanningState.Role(a,b,c);
            float fit = task == FormationTask.Siege ? (type.IsMachine() ? 100 : command) :
                task == FormationTask.DriveOut || task == FormationTask.Aid ? (strength + command) / 2f :
                task == FormationTask.Merge ? Math.Min(100, expected / 80f) : (command + intelligence) / 2f;
            float power = Math.Min(40,expected / 200f) + Math.Min(30,level * 7.5f) +
                Math.Min(30,(command + intelligence + strength) * .1f);
            float synergy = Math.Min(100, (intelligence - a.Intelligence) + (strength - a.Strength) * .5f +
                (command - a.Command) * .5f + 20 * hits + (team != null ? 25 : 0));
            float score = .25f * Math.Min(100,fit) + .25f * power + .20f * synergy +
                .15f * (50 + 100 * counter) + 5 + profile.Adjustment(type.kind,role,false,a,b,c,level) +
                5f * (available - expected) / Math.Max(1,available) - (matched.Count - 1) * 1.5f;
            var pick = new Pick { a=a, b=b, c=c, type=type, minimum=minimum, expected=expected,
                priority=team?.priority ?? 0, score=score };
            for (int i = 0; i < count; i++)
            {
                var prev = shortlist[i];
                if (prev.type == type && prev.a == a && prev.Count == pick.Count &&
                    (b == null || prev.Has(b)) && (c == null || prev.Has(c)))
                {
                    if (Better(pick,prev)) shortlist[i] = pick;
                    return;
                }
            }
            shortlist[count++] = pick;
        }

        static bool Better(Pick x, Pick y)
        {
            if (y.a == null || x.score != y.score) return y.a == null || x.score > y.score;
            if (x.Count != y.Count) return x.Count < y.Count;
            if (x.priority != y.priority) return x.priority > y.priority;
            if (x.type.Id != y.type.Id) return x.type.Id < y.type.Id;
            if (x.a.Id != y.a.Id) return x.a.Id < y.a.Id;
            if (x.b != y.b) return x.b.Id < y.b.Id;
            return x.c != y.c && x.c.Id < y.c.Id;
        }

        public static Pick Rank(City city, Scenario s, List<TroopType> types, FormationTask task,
            int keep, int maxEmit, int enemyKind, int destination, bool shadow, int turns = 0)
        {
            using (AIDiagnostics.Measure(AIDiagPhase.FormationRank))
            {
                decisions++;
                pool.Clear();
                bool urgent = task == FormationTask.Defend || task == FormationTask.DriveOut;
                foreach (var p in city.freePersons)
                    if (Ready(p,city) && (urgent || p.Id != city.guardId && !PersonnelPlanner.Reserved(city,p) &&
                        !(city.BelongForce.guardPersonIds?.TryGetValue(city.Id, out int g) == true && g == p.Id))) pool.Add(p);
                int limit = Math.Min(pool.Count,FormationRules.Limit(city.freePersons.Count));
                int available = city.troops - keep;
                if (maxEmit > 0) available = Math.Min(available,maxEmit);
                if (limit == 0 || available <= 0 || task == FormationTask.Siege && pool.Count < 2)
                { rejected++; return default; }
                profile.Clear();
                if (!shadow && FormationSync.Adaptive)
                {
                    AIPlanningState.Of(s).Profile(city.BelongForce.Id,city.Id,s.TurnCount,profile,
                        task == FormationTask.Siege ? s.citySet.Get(destination)?.BelongForce?.Id ?? 0 : 0);
                    if (enemyKind <= 0) enemyKind = profile.Threat(s.TurnCount);
                    profile.task=BattleLearning.Task(task);
                    profile.enemyKind=enemyKind;
                    profile.terrain=BattleLearning.Ground((s.citySet.Get(destination)??city).CenterCell);
                }
                var matrix = s.Variables.troops_type_restraint;
                float confidence = task == FormationTask.DriveOut && enemyKind > 0 ? 1 : profile.Confidence;
                int count = 0, combinations = 0;
                TroopType preferred = null;
                float high = float.MinValue;
                for (int i = 0; i < types.Count && combinations < 6; i++)
                {
                    var type = types[i];
                    float counter = FormationRules.Counter(matrix,type.kind,enemyKind) * confidence;
                    Person lead = Best(type,null,null,false);
                    if (lead == null) continue;
                    combinations++;
                    float value = Utility(lead,type,null) + counter * 25;
                    if (value > high) { high = value; preferred = type; }
                    matched.Clear();
                    matched.Add(lead);
                    Offer(city,task,type,null,available,limit,counter,ref count);
                    if (limit >= 2)
                    {
                        Person second = Best(type,lead,null,type.validItemId > 0 && !Allowed(type,matched));
                        if (second != null)
                        {
                            matched.Add(second);
                            Offer(city,task,type,null,available,limit,counter,ref count);
                            if (limit >= 3)
                            {
                                var third = Best(type,lead,second,false);
                                if (third != null)
                                {
                                    matched.Add(third);
                                    Offer(city,task,type,null,available,limit,counter,ref count);
                                }
                            }
                        }
                    }
                    Person alternate = Best(type,null,lead,false);
                    if (alternate != null && count < 14)
                    {
                        matched.Clear();
                        matched.Add(alternate);
                        Offer(city,task,type,null,available,limit,counter,ref count);
                    }
                }
                int ring = city.ResolveRing();
                Recall(ring,limit);
                // Reserve ordinary and preset alternatives. Never grant a network pattern the preset bonus.
                var prototypes=profile.book?.prototypes;
                if(prototypes!=null && available>=3000)
                {
                    int used=0;
                    for(int i=0;i<prototypes.Count && i<12 && used<2 && combinations<9;i++)
                    {
                        var proto=prototypes[i];
                        if(proto.bias<=0 || proto.Size>limit)continue;
                        TroopType type=null;
                        foreach(var option in types)
                            if(option.kind==proto.kind && (type==null || option.Id<type.Id)) type=option;
                        if(type==null || !TroopTeamMatcher.MatchInto(proto.slots,pool,type,limit,matched))continue;
                        if(AIPlanningState.Role(matched[0],matched.Count>1?matched[1]:null,
                            matched.Count>2?matched[2]:null)!=proto.role)continue;
                        used++; combinations++;
                        Offer(city,task,type,null,available,limit,
                            FormationRules.Counter(matrix,type.kind,enemyKind)*confidence,ref count);
                    }
                }
                var reserved = !shadow && TeamDeployment.Enabled(city.BelongForce)
                    ? s.aiPlanning?.ReservedTeam(city.BelongForce.Id,city.Id,s.TurnCount) : null;
                if (reserved != null && TroopTeamService.RingMatches(reserved,ring))
                {
                    templates.Remove(reserved);
                    templates.Insert(0,reserved);
                }
                foreach (var team in templates)
                {
                    if (combinations >= 12) break;
                    var type = TroopTeamMatcher.ResolveTroopType(team,types);
                    if (type == null && !team.HasRecommendedTroopType) type = preferred;
                    if (type == null || available < team.EffectiveMinTroops) continue;
                    if (!TroopTeamMatcher.MatchInto(team,pool,type,limit,matched)) continue;
                    combinations++;
                    Offer(city,task,type,team,available,limit,
                        FormationRules.Counter(matrix,type.kind,enemyKind) * confidence,ref count);
                }
                // A high-scoring template that cannot pay for its boat and rations must not
                // suppress other legal teams. Reuse the same check as the final dispatch.
                if (turns > 0)
                {
                    int write = 0;
                    for (int i = 0; i < count; i++)
                    {
                        var candidate = shortlist[i];
                        if (!CityAI.TryLoadout(s,city,candidate.type,candidate.expected,turns,
                            task == FormationTask.Siege,true,out candidate.boat,out candidate.provisions)) continue;
                        shortlist[write++] = candidate;
                    }
                    Array.Clear(shortlist,write,count-write);
                    count = write;
                }
                if (count == 0) { rejected++; return default; }
                Pick winner = default;
                int take = AIConfig.Instance.useTeamLookahead && task != FormationTask.Merge ? Math.Min(3,count) : 1;
                for (int i = 0; i < take; i++)
                {
                    for (int j = i + 1; j < count; j++)
                        if (Better(shortlist[j],shortlist[i]))
                        { var tmp = shortlist[i]; shortlist[i] = shortlist[j]; shortlist[j] = tmp; }
                    var first = shortlist[i];
                    float next = 0;
                    if (take > 1)
                        for (int n = 0; n < count; n++)
                        {
                            var second = shortlist[n];
                            if (first.Has(second.a) || first.Has(second.b) || first.Has(second.c) ||
                                first.expected + second.expected > available ||
                                second.Count > FormationRules.Limit(pool.Count - first.Count) ||
                                task == FormationTask.Siege && pool.Count - first.Count < 2 ||
                                !CanSupplyPair(city,first,second)) continue;
                            next = Math.Max(next,second.score);
                        }
                    first.score += .7f * next;
                    if (Better(first,winner)) winner = first;
                }
                if (winner.minimum > 1) templatePicks++;
                Array.Clear(shortlist,0,count);
                return winner;
            }
        }

        static bool CanSupplyPair(City city, Pick a, Pick b)
        {
            long food = (long)a.provisions + b.provisions;
            if (food > city.food || !Resources(city,a.type,a.expected,b.type,b.expected,(int)food)) return false;
            if (a.boat == null || b.boat == null) return true;
            if (!Resources(city,a.boat,a.expected,b.boat,b.expected,(int)food)) return false;
            return food + ((long)a.type.costFood+a.boat.costFood)*a.expected +
                ((long)b.type.costFood+b.boat.costFood)*b.expected <= city.food &&
                ((long)a.type.costGold+a.boat.costGold)*a.expected +
                ((long)b.type.costGold+b.boat.costGold)*b.expected <= city.gold &&
                ((long)a.type.costTechPoint+a.boat.costTechPoint)*a.expected +
                ((long)b.type.costTechPoint+b.boat.costTechPoint)*b.expected <= city.BelongForce.TechniquePoint;
        }

        public static bool Resources(City city, TroopType a, int n, TroopType b, int m, int provisions)
        {
            if (!a.CheckCost(city,n) || !b.CheckCost(city,m) ||
                (long)a.costFood*n + (long)b.costFood*m + provisions > city.food ||
                (long)a.costGold*n + (long)b.costGold*m > city.gold ||
                (long)a.costTechPoint*n + (long)b.costTechPoint*m > city.BelongForce.TechniquePoint) return false;
            if (a.costItems != null && b.costItems != null)
                for (int i = 0; i + 1 < a.costItems.Length; i += 2)
                    for (int j = 0; j + 1 < b.costItems.Length; j += 2)
                        if (a.costItems[i] == b.costItems[j] &&
                            ((long)a.costItems[i+1]*n + 999)/1000 + ((long)b.costItems[j+1]*m + 999)/1000 >
                                city.itemStore.GetNumber(a.costItems[i])) return false;
            return true;
        }
    }
}
