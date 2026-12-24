using System;
using System.Collections.Generic;

namespace Sango.Core
{
    // Runs after both guard assignments. One destination is a resumable unit of work.
    public static class TeamDeployment
    {
        static readonly List<City> targets = new List<City>(8);
        static readonly List<Person> pool = new List<Person>(64);
        static readonly List<Person> match = new List<Person>(3);
        static readonly List<PersonnelMove> proposals = new List<PersonnelMove>(8);
        static readonly List<TroopTeam> learnedTeams = new List<TroopTeam>(4);
        static readonly FormationProfile profile = new FormationProfile();
        static int cursor;
        static Force planning;
        static int turn;

        public static bool Enabled(Force force)
            => force != null && !force.IsPlayer && FormationSync.Enabled && AIConfig.Instance.useTeamDeployment &&
               AIConfig.Instance.useOutpostStateOrder && AIConfig.Instance.usePersonnelPlanner;

        public static void Clear()
        {
            planning = null;
            proposals.Clear();
            learnedTeams.Clear();
            targets.Clear();
            pool.Clear();
            match.Clear();
            profile.Clear();
            cursor = 0;
        }

        public static bool CanMove(Person p, City from, City to)
        {
            if (!TeamPlanner.Ready(p,from) || !from.IsAlive || !to.IsAlive || from == to ||
                from.BelongForce == null || from.BelongForce != to.BelongForce || from.BelongCorps == null ||
                to.BelongCorps == null || p.IsGovernor || p == from.BelongCorps.mComander ||
                p.Id == from.guardId || p.Id == to.guardId ||
                from.BelongCorps.GetAppointValue(Corps.AppointContentType.Person) == 1 ||
                to.BelongCorps.GetAppointValue(Corps.AppointContentType.Person) == 1 ||
                !to.IsCity() && to.BelongCorps.GetAppointValue(Corps.AppointContentType.PortGateGarrison) == 1)
                return false;
            var guards = from.BelongForce.guardPersonIds;
            return guards == null || !guards.ContainsValue(p.Id);
        }

        public static bool Plan(Force force, Scenario s)
        {
            if (!Enabled(force) || OutpostRuntime.force != force)
            {
                Clear();
                PersonnelPlanner.Plan(force,s,AIWorldSnapshot.EnsureCurrent(s));
                return true;
            }
            using (AIDiagnostics.Measure(AIDiagPhase.Deployment))
            {
                var snapshot = AIWorldSnapshot.EnsureCurrent(s);
                var cities = snapshot.CitiesOfForce(force.Id);
                if (cities == null || cities.Count == 0)
                {
                    Clear();
                    PersonnelPlanner.Plan(force,s,snapshot);
                    return true;
                }
                if (planning != force || turn != s.TurnCount)
                {
                    Clear();
                    planning = force;
                    turn = s.TurnCount;
                    var order = FrontPlanner.GetOrder(force);
                    var state = AIPlanningState.Of(s);
                    for (int pass = 0; pass < 2 && targets.Count < 8; pass++)
                        for (int i = 0; i < cities.Count && targets.Count < 8; i++)
                        {
                            var to = cities[i];
                            if (to == null || !to.IsAlive || to.BelongForce != force || to.troops < 6000 ||
                                to.food < 8000 || to.freePersons.Count < 5 || state.Pending(to.Id)) continue;
                            bool priority = CampaignPlanner.Hold(to,s) || order?.RoleOf(to.Id) == FrontCityRole.Assault;
                            if (pass == 0 ? priority : !priority && to.IsBorderCity) targets.Add(to);
                        }
                }
                while (cursor < targets.Count)
                {
                    Search(targets[cursor++],cities,s);
                    if (cursor < targets.Count && AIDecisionScheduler.ShouldYield()) return false;
                }
                proposals.Sort(Compare);
                PersonnelPlanner.Plan(force,s,snapshot,proposals);
                Clear();
                return true;
            }
        }

        static int Compare(PersonnelMove a, PersonnelMove b)
        {
            int score = b.Score.CompareTo(a.Score);
            if (score != 0) return score;
            if (a.ToCityId != b.ToCityId) return a.ToCityId.CompareTo(b.ToCityId);
            return a.PersonId.CompareTo(b.PersonId);
        }

        static void Search(City to, List<City> cities, Scenario s)
        {
            var state = AIPlanningState.Of(s);
            state.Profile(planning.Id,to.Id,turn,profile);
            pool.Clear();
            foreach (Person p in to.freePersons) if (TeamPlanner.Ready(p,to)) pool.Add(p);
            int cap = FormationRules.Limit(pool.Count + 1);
            if (cap < 2) return;
            int deadline = CampaignPlanner.Hold(to,s) ? 1 : 3;
            var intent = state.GetIntent(planning.Id);
            if (intent?.from == to.Id) deadline = Math.Min(deadline,intent.until-turn);
            if (deadline <= 0) return;
            var cfg = AIConfig.Instance;
            PersonnelMove best = null;
            int examined = 0;
            int ring = to.ResolveRing();
            var teams = TeamPlanner.Library();
            profile.task=CampaignPlanner.Hold(to,s)?2:intent?.from==to.Id?1:4;
            profile.enemyKind=profile.Threat(turn);
            profile.terrain=BattleLearning.Ground(to.CenterCell);
            learnedTeams.Clear();
            var patterns=profile.book?.prototypes;
            if(patterns!=null)
                for(int i=0;i<patterns.Count && i<12 && learnedTeams.Count<4;i++)
                {
                    var proto=patterns[i];
                    if(proto.moveBias<=0 || proto.Size<2 || proto.Size>cap)continue;
                    int id=0;
                    foreach(var entry in s.CommonData.TroopTypes.objects)
                    {
                        var t=entry.Value;
                        if(t!=null && t.kind==proto.kind && t.isLand && t.isFight && t.IsValid(planning)
                            && (id==0 || t.Id<id))id=t.Id;
                    }
                    if(id>0) learnedTeams.Add(new TroopTeam { troopTypeId=id, minTroops=3000,
                        ring=ring, featureIds=proto.slots.featureIds });
                }
            for (int ci = 0; ci < cities.Count && examined < 4; ci++)
            {
                var from = cities[ci];
                if (from == null || from == to || !from.IsAlive || from.BelongForce != planning ||
                    from.IsBorderCity || from.BelongCorps == null || from.freePersons.Count <= cfg.personnelKeepRear ||
                    targets.Contains(from)) continue;
                var info = OutpostRuntime.Find(from.Id);
                if (info == null || info.state == OutpostState.Battle || info.enemyUnitCount > 0 ||
                    info.personCount <= Math.Max(info.minPersonCount,from.IsCity() ? cfg.personnelIdealPersonsCity :
                        cfg.personnelIdealPersonsSubCity) || from.IsCity() && !CityFacilityRequirement.MeetsMinGovFacilityCount(from))
                    continue;
                examined++;
                int distance = from.Distance(to);
                if (distance < 0 || distance > deadline) continue;
                distance = Math.Max(1,distance);
                int eligible = 0;
                for (int i = 0; i < from.freePersons.Count && i < 16 && eligible < 4; i++)
                {
                    var p = from.freePersons[i];
                    if (!CanMove(p,from,to) || state.Cooling(p.Id,turn,cfg.personnelMoveCooldownTurns)) continue;
                    bool useful = false;
                    for (int t = 0; t < teams.Count+learnedTeams.Count && t < 32; t++)
                    {
                        var team = t<learnedTeams.Count?learnedTeams[t]:teams[t-learnedTeams.Count];
                        if (team == null || team.RequiredMemberCount < 2 || team.RequiredMemberCount > cap ||
                            !TroopTeamService.RingMatches(team,ring) || !team.HasRecommendedTroopType) continue;
                        bool fits = TroopTeamMatcher.ContainsPerson(team,p.Id);
                        if (!fits && team.HasFixedFeatures)
                            foreach (var feature in team.featureIds)
                                if (feature > 0 && p.HasFeature(feature)) { fits = true; break; }
                        if (!fits) continue;
                        useful = true;
                        var type = s.CommonData.TroopTypes.Get(team.troopTypeId);
                        if (type == null || !type.isLand || !type.isFight || type.kind == 1 || !type.IsValid(planning) ||
                            !type.CheckCost(to,team.EffectiveMinTroops) || to.troops < team.EffectiveMinTroops * 2L ||
                            type.IsMachine() && to.AttackTroopsCount < 4 ||
                            TroopTeamMatcher.MatchInto(team,pool,type,team.RequiredMemberCount,match)) continue;
                        pool.Add(p);
                        bool completed = TroopTeamMatcher.MatchInto(team,pool,type,team.RequiredMemberCount,match);
                        pool.RemoveAt(pool.Count-1);
                        if (!completed || !match.Contains(p) || match[0].TroopsLimit < team.EffectiveMinTroops ||
                            !TeamPlanner.Allowed(type,match)) continue;
                        int role = AIPlanningState.Role(match[0],match[1],match.Count > 2 ? match[2] : null);
                        int level=0;
                        foreach(var member in match)level=Math.Max(level,Troop.CheckTroopTypeLevel(type,member));
                        int adjustment = profile.Adjustment(type.kind,role,true,match[0],match[1],
                            match.Count>2?match[2]:null,level,deadline-distance);
                        if(t<learnedTeams.Count && adjustment<=0)continue;
                        int urgency = CampaignPlanner.Hold(to,s) ? 8 : 5;
                        int loss = Math.Max(p.Politics,p.Command) / 18;
                        int gain = CompletionGain(type,match,pool,team.EffectiveMinTroops) + adjustment;
                        int net = gain + urgency - loss - 3 * distance - 4;
                        if (net < 10 || best != null && (net < best.Score || net == best.Score && p.Id > best.PersonId))
                            continue;
                        if (best == null) best = new PersonnelMove();
                        best.PersonId = p.Id;
                        best.FromCityId = from.Id;
                        best.ToCityId = to.Id;
                        best.Score = net;
                        best.Team = team;
                        best.Deadline = turn + deadline;
                    }
                    // Transfer the role, never the player's identity. Only an actually missing deputy qualifies.
                    if (FormationSync.Adaptive && TryRole(to,s,p,ring,out TroopTeam learned,out int learnedNet))
                    {
                        useful = true;
                        int net = learnedNet - 3 * distance - Math.Max(p.Politics,p.Command) / 18 - 4;
                        if (net >= 10 && (best == null || net > best.Score))
                            best = new PersonnelMove { PersonId=p.Id, FromCityId=from.Id, ToCityId=to.Id,
                                Score=net, Team=learned, Deadline=turn+deadline };
                    }
                    if (useful) eligible++;
                }
            }
            if (best != null) proposals.Add(best);
        }

        // Estimate what the mandatory members add over the best available independent commander.
        // An exact template is a candidate only. A much weaker commander can still lose the comparison.
        internal static int CompletionGain(TroopType type, List<Person> complete, List<Person> local, int minTroops)
        {
            int baseline = 0;
            foreach (Person p in local)
                if (p.TroopsLimit >= minTroops) baseline = Math.Max(baseline,LeaderScore(p,type));
            Person leader = complete[0];
            int iq = leader.Intelligence, power = leader.Strength, command = leader.Command;
            int aptitude = Troop.CheckTroopTypeLevel(type,leader);
            foreach (var p in complete)
            {
                iq = Math.Max(iq,p.Intelligence);
                power = Math.Max(power,p.Strength);
                command = Math.Max(command,p.Command);
                aptitude = Math.Max(aptitude,Troop.CheckTroopTypeLevel(type,p));
            }
            int complement = (iq - leader.Intelligence + power - leader.Strength + command - leader.Command) / 3
                + 4 * (aptitude - Troop.CheckTroopTypeLevel(type,leader));
            return LeaderScore(leader,type) + Math.Min(25,complement) + 10 - baseline;
        }

        static int LeaderScore(Person p, TroopType type) => (2*p.Command+p.Strength+p.Intelligence)/5 +
            4*Math.Min(5,Troop.CheckTroopTypeLevel(type,p));

        static bool TryRole(City to, Scenario s, Person candidate, int ring, out TroopTeam learned, out int value)
        {
            learned = null;
            value = 0;
            Person leader = null;
            for (int i = 0; i < pool.Count; i++)
                if (leader == null || pool[i].Command > leader.Command ||
                    pool[i].Command == leader.Command && pool[i].Id < leader.Id) leader = pool[i];
            if (leader == null || leader.TroopsLimit < 3000) return false;
            int role = AIPlanningState.Role(leader,candidate,null);
            if (role != 2 && role != 3) return false;
            foreach (var p in pool)
                if (p != leader && AIPlanningState.Role(leader,p,null) == role) return false;
            int typeId = 0;
            for (int kind = 2; kind <= 5; kind++)
            {
                int bonus = profile.Adjustment(kind,role,true);
                if (bonus < 2) continue;
                // Resolve the current scenario's type by kind. Never assume the standard type IDs in a mod.
                var types = s.CommonData.TroopTypes;
                foreach (var entry in types.objects)
                {
                    var type = entry.Value;
                    if (type == null || type.kind != kind || !type.isLand || !type.isFight || type.validItemId != 0 ||
                        !type.IsValid(to.BelongForce) || !type.CheckCost(to,3000)) continue;
                    match.Clear();
                    match.Add(leader);
                    match.Add(candidate);
                    int candidateValue = CompletionGain(type,match,pool,3000) + bonus + 5;
                    if (candidateValue < value || candidateValue == value && type.Id >= typeId) continue;
                    value = candidateValue;
                    typeId = type.Id;
                }
            }
            if (typeId <= 0) return false;
            learned = new TroopTeam {memberPersonIds = new[] {leader.Id,candidate.Id}, troopTypeId = typeId,
                ring = ring, minTroops = 3000};
            return true;
        }

        public static bool StillNeeded(PersonnelMove move, Person p, City from, City to, Scenario s)
        {
            if (move.Team == null) return true;
            if (!Enabled(from.BelongForce) || !CanMove(p,from,to) || s.aiPlanning?.Pending(to.Id) == true) return false;
            int distance = from.Distance(to);
            if (distance < 0 || s.TurnCount + Math.Max(1,distance) > move.Deadline) return false;
            var team = move.Team;
            var type = s.CommonData.TroopTypes.Get(team.troopTypeId);
            if (type == null || !type.IsValid(to.BelongForce) || !type.CheckCost(to,team.EffectiveMinTroops) ||
                to.troops < team.EffectiveMinTroops * 2L || to.food < 8000) return false;
            pool.Clear();
            foreach (var local in to.freePersons) if (TeamPlanner.Ready(local,to)) pool.Add(local);
            if (FormationRules.Limit(pool.Count + 1) < team.RequiredMemberCount ||
                TroopTeamMatcher.MatchInto(team,pool,type,team.RequiredMemberCount,match)) return false;
            pool.Add(p);
            return TroopTeamMatcher.MatchInto(team,pool,type,team.RequiredMemberCount,match)
                && TeamPlanner.Allowed(type,match);
        }
    }
}
