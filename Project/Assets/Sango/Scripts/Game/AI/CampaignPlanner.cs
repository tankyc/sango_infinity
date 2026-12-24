using System;
using System.Collections.Generic;

namespace Sango.Core
{
    // A front can make one offensive commitment and reserve one threatened staging city.
    public static class CampaignPlanner
    {
        static readonly FormationProfile local = new FormationProfile();

        public static bool Active(Force f) => f != null && !f.IsPlayer && FormationSync.Adaptive;

        public static void Plan(Force force, Scenario s, List<City> own, FrontOrder order)
        {
            using (AIDiagnostics.Measure(AIDiagPhase.Intent))
            {
                var state = AIPlanningState.Of(s);
                int turn = s.TurnCount;
                var intent = state.GetIntent(force.Id);
                if (intent == null)
                {
                    intent = new AIPlanningState.Intent {force = force.Id};
                    state.intents.Add(intent);
                }
                var hold = s.citySet.Get(intent.hold);
                if (turn > intent.holdUntil || hold == null || hold.BelongForce != force)
                    intent.hold = intent.kind = 0;
                float pressure = 0;
                foreach (var city in own)
                {
                    if (city == null || !city.IsAlive || city.BelongForce != force) continue;
                    state.Profile(force.Id,city.Id,turn,local);
                    int kind = local.Threat(turn);
                    if (kind > 0 && (local.Confidence > pressure ||
                        local.Confidence == pressure && city.Id < intent.hold))
                    {
                        pressure = local.Confidence;
                        intent.hold = city.Id;
                        intent.kind = kind;
                        intent.holdUntil = turn + 1;
                    }
                }
                int source = 0, goal = 0;
                float best = 0, previous = 0;
                foreach (var from in own)
                {
                    if (from == null || !from.IsAlive || from.BelongForce != force) continue;
                    order.CityRoles[from.Id] = from.Id == intent.hold ? FrontCityRole.Hold :
                        from.IsBorderCity ? FrontCityRole.Support : FrontCityRole.Rear;
                    if (s.IsPeacePeriod || from.Id == intent.hold || from.NeighborList == null ||
                        from.BelongCorps == null || from.troops < s.Variables.minTroopsKeepWhenAttack ||
                        from.food < s.Variables.minFoodKeepWhenAttack) continue;
                    for (int i = 0; i < from.NeighborList.Count; i++)
                    {
                        City to = from.NeighborList[i];
                        if (to == null || to == from || !to.IsAlive || to.BelongForce == force ||
                            to.BelongForce != null && !force.IsEnemy(to.BelongForce) ||
                            !from.BelongCorps.CheckTargetIsAppointTarget(to)) continue;
                        // Public map, ownership, own resources and doctrine only. Never rank by hidden garrison.
                        float strategic = to.IsCity() ? 85 : 65;
                        float ready = Math.Min(100, from.troops / 200f);
                        float supply = Math.Min(100, from.food / 300f);
                        float opportunity = to.BelongForce == null ? 100 : 0;
                        float score = .30f * strategic + .25f * ready + .20f * order.DoctrineParams.Aggression +
                            .15f * opportunity + .10f * supply;
                        if (from.Id == intent.from && to.Id == intent.target) previous = score;
                        if (score > best || score == best && (to.Id < goal || to.Id == goal && from.Id < source))
                        { source = from.Id; goal = to.Id; best = score; }
                    }
                }
                if (best < 55) goal = source = 0;
                bool keep = previous >= 55 && turn <= intent.until &&
                    (turn - intent.start < 2 || best < previous + order.DoctrineParams.TargetSwitchGain);
                if (!keep)
                {
                    if (intent.target != goal || intent.from != source || turn > intent.until)
                    { intent.start = turn; intent.until = turn + 5; }
                    intent.from = source;
                    intent.target = goal;
                }
                order.PrimaryTargetCityId = intent.target;
                if (intent.target > 0) order.CityRoles[intent.from] = FrontCityRole.Assault;
            }
        }

        static AIPlanningState.Intent Current(City city, Scenario s)
            => Active(city.BelongForce) ? s.aiPlanning?.GetIntent(city.BelongForce.Id) : null;

        public static bool Hold(City city, Scenario s)
        {
            var intent = Current(city,s);
            return intent != null && intent.hold == city.Id && s.TurnCount <= intent.holdUntil;
        }

        public static int Target(City city, Scenario s)
        {
            var intent = Current(city,s);
            return intent != null && intent.from == city.Id && s.TurnCount <= intent.until ? intent.target : 0;
        }

        public static bool Allows(City city, int target, Scenario s)
        {
            if (Hold(city,s)) return false;
            int goal = Target(city,s);
            return goal == 0 || goal == target;
        }
    }
}
