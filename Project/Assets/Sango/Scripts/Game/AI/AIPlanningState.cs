using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace Sango.Core
{
    // Serialized on Scenario. No references to Person, Troop, a player account or a live network request.
    public sealed class AIPlanningState
    {
        public int version = 1;
        public int nextSerial;
        public List<Encounter> encounters = new List<Encounter>();
        public List<Transfer> moves = new List<Transfer>();
        public List<Intent> intents = new List<Intent>();
        [JsonIgnore] public FormationModel model;
        [JsonIgnore] internal FormationBook book;
        [JsonIgnore] internal BattleLearning battles;
        [JsonIgnore] string rules;
        internal string Rules(Scenario s) => rules??=FormationRuleset.Key(s);
        [JsonIgnore] int frozenTurn = -1;
        public int dropped, settled, ordered, arrived, fielded;

        public sealed class Encounter
        {
            public int serial, observer, enemy, home, kind, role, first, last, points, lost, dealt;
            public bool eligible, moved, closed;
            public string upload;
        }

        public sealed class Transfer
        {
            public int person, owner, destination, origin, turn, due, ready = -1;
            public bool demo, deployed;
            public TroopTeam team;
        }

        public sealed class Intent
        {
            public int force, from, target, start, until, hold, holdUntil, kind;
        }

        public static AIPlanningState Of(Scenario s)
        {
            if (s.aiPlanning == null || s.aiPlanning.version != 1) s.aiPlanning = new AIPlanningState();
            var state = s.aiPlanning;
            if (state.frozenTurn != s.TurnCount)
            {
                state.frozenTurn = s.TurnCount;
                var basic = FormationSync.Snapshot();
                state.model = basic != null && FormationSync.Vanilla ? basic : null;
                state.book = FormationSync.SnapshotV2(state,s);
            }
            return state;
        }

        public static int Role(Person a, Person b, Person c)
        {
            if (a == null) return 0;
            int iq = Math.Max(b?.Intelligence ?? 0, c?.Intelligence ?? 0);
            int power = Math.Max(b?.Strength ?? 0, c?.Strength ?? 0);
            return FormationRules.Role(1 + (b == null ? 0 : 1) + (c == null ? 0 : 1),
                iq - a.Intelligence, power - a.Strength);
        }

        public static void PlayerSortie(Troop troop)
        {
            if (troop == null || !troop.IsPlayerControl || ScenarioTestDriver.IsRunning) return;
            troop.formationManual = true;
            troop.learningRecorded = false;
            troop.learningEpoch = FormationSync.Extended ? FormationSync.Consent : -1;
            troop.formationUpload = FormationSync.Share ? Guid.NewGuid().ToString("N") : null;
        }

        public static void PlayerTransfer(Person person, City to)
        {
            bool observe = FormationSync.Demonstrate && person?.BelongCorps?.IsPlayerControl == true &&
                to != null && person.missionType == 0 && person.BelongForce == to.BelongForce;
            int origin=observe ? BattleLearning.CityBand(person.BelongCity) : 0;
            person.TransformToCity(to);
            if (observe && person.missionType == (int)MissionType.PersonReturn && person.missionTarget == to.Id)
                Of(Scenario.Cur).TrackMove(person, to, true, origin:origin);
        }

        public void TrackMove(Person p, City to, bool demo, TroopTeam team = null, int origin=0)
        {
            for (int i = moves.Count - 1; i >= 0; i--)
                if (moves[i].person == p.Id) moves.RemoveAt(i);
            int now = Scenario.Cur.TurnCount;
            moves.Add(new Transfer { person = p.Id, owner = to.BelongForce.Id, destination = to.Id,
                origin = origin!=0 ? origin : BattleLearning.CityBand(p.BelongCity),
                turn = now, due = now + Math.Max(1, p.missionCounter), demo = demo, team = team });
            if (!demo) ordered++;
        }

        public bool Cooling(int id, int turn, int duration)
        {
            for (int i = 0; i < moves.Count; i++)
                if (!moves[i].demo && moves[i].person == id && turn - moves[i].turn < duration) return true;
            return false;
        }

        public TroopTeam ReservedTeam(int owner, int cityId, int turn)
        {
            foreach (var m in moves)
                if (!m.demo && !m.deployed && m.ready == turn && m.owner == owner && m.destination == cityId)
                    return m.team;
            return null;
        }

        public bool Pending(int cityId)
        {
            for (int i = 0; i < moves.Count; i++)
                if (!moves[i].demo && moves[i].destination == cityId && moves[i].ready < 0) return true;
            return false;
        }

        bool Joined(Troop troop, int turn, bool demo)
        {
            bool joined = false;
            for (int i = 0; i < moves.Count; i++)
            {
                var m = moves[i];
                if (m.demo != demo || m.ready < 0 || m.deployed || turn < m.ready || turn - m.ready > 2 ||
                    m.destination != troop.BelongCity?.Id || m.owner != troop.BelongForce?.Id) continue;
                if (troop.Leader?.Id != m.person && troop.Member1?.Id != m.person && troop.Member2?.Id != m.person) continue;
                m.deployed = true;
                joined = true;
                if (!demo) fielded++;
            }
            return joined;
        }

        // Capture before ChangeTroops, which may destroy the defender and clear its members.
        public static Encounter Contact(Troop attacker, Troop defender, out bool playerAttacks)
        {
            playerAttacks = false;
            if (attacker == null || defender == null) return null;
            attacker.formationReceipt = defender.formationReceipt = null;
            if (!FormationSync.Share && !FormationSync.Enabled) return null;
            if (attacker.IsPlayer == defender.IsPlayer) return null;
            playerAttacks = attacker.IsPlayer;
            var player = playerAttacks ? attacker : defender;
            var ai = playerAttacks ? defender : attacker;
            var s = Scenario.Cur;
            if (s == null || ai.BelongForce == null || player.BelongForce == null ||
                !ai.BelongForce.IsEnemy(player.BelongForce)) return null;
            using (AIDiagnostics.Measure(AIDiagPhase.Observation))
            {
                var state = Of(s);
                int now = s.TurnCount;
                if (FormationSync.Enabled) state.Joined(ai, now, false);
                bool manual = player.formationManual && player.IsPlayerControl && !ScenarioTestDriver.IsRunning;
                bool upload = manual && FormationSync.Share && player.formationUpload != null && FormationSync.Vanilla;
                bool adaptive = FormationSync.Adaptive;
                if (!adaptive && !upload && (!manual || !FormationSync.Share || player.formationSerial == 0)) return null;
                if (player.IsTransport || ai.IsTransport) return null;
                int observer = ai.BelongForce.Id;
                // Reinforcements may have marched from another front. A fight abroad is not a threat to home.
                City theatre = player.cell?.BelongCity ?? ai.cell?.BelongCity;
                int defended = theatre != null && theatre.BelongForce == ai.BelongForce ? theatre.Id : 0;
                if (player.formationSerial == 0) player.formationSerial = ++state.nextSerial;
                for (int i = state.encounters.Count - 1; i >= 0; i--)
                {
                    var e = state.encounters[i];
                    if (e.serial != player.formationSerial || e.observer != observer || e.enemy != player.BelongForce.Id) continue;
                    if (!adaptive && e.upload == null) return null;
                    if (e.home == 0) e.home = defended;
                    e.last = now;
                    return e.closed ? null : e;
                }
                if (!adaptive && !upload) return null;
                int kind = player.LandTroopType?.kind ?? 0;
                if (player.Leader == null || kind < 1 || kind > 5 || player.troops <= 0 || ai.troops <= 0)
                    return null;
                if (state.encounters.Count >= 512) { state.dropped++; return null; }
                bool balanced = (long)player.troops * 5 >= (long)ai.troops * 4 &&
                    (long)ai.troops * 5 >= (long)player.troops * 4;
                var row = new Encounter
                {
                    serial = player.formationSerial, observer = observer, enemy = player.BelongForce.Id,
                    home = defended, first = now, last = now, kind = kind,
                    role = Role(player.Leader, player.Member1, player.Member2), eligible = balanced,
                    moved = manual && FormationSync.Demonstrate && state.Joined(player, now, true),
                    upload = upload && balanced ? player.formationUpload : null
                };
                player.formationUpload = null; // one shared sample at most even when multiple forces are involved
                state.encounters.Add(row);
                return row;
            }
        }

        public static void Damage(Encounter sample, bool attacking, int before, int after)
        {
            if (sample == null || sample.closed || !sample.eligible) return;
            int loss = Math.Max(0, before - Math.Max(0, after));
            if (attacking) sample.dealt += loss;
            else sample.lost += loss;
        }

        public void EndTurn(Scenario s)
        {
            using (AIDiagnostics.Measure(AIDiagPhase.FoldLearning))
            {
                battles?.EndTurn(s,this);
                int now = s.TurnCount;
                for (int i = encounters.Count - 1; i >= 0; i--)
                {
                    var row = encounters[i];
                    if (!row.closed && now >= row.first + 2)
                    {
                        row.closed = true;
                        row.eligible &= row.lost > 0 || row.dealt > 0;
                        row.points = FormationRules.Exchange(row.dealt, row.lost);
                        if (row.eligible) settled++;
                        if (row.eligible && row.upload != null && FormationSync.Share)
                            FormationSync.Enqueue(new FormationSample { id = row.upload, kind = row.kind,
                                role = row.role, score = row.points, moved = row.moved && FormationSync.Demonstrate ? 1 : 0 });
                        row.upload = null;
                    }
                    if (now - row.last >= 12) encounters.RemoveAt(i);
                }
                for (int i = moves.Count - 1; i >= 0; i--)
                {
                    var m = moves[i];
                    Person p = s.personSet.Get(m.person);
                    if (p == null || p.BelongForce?.Id != m.owner || p.IsPrisoner || p.IsDead ||
                        m.demo && !FormationSync.Demonstrate || s.citySet.Get(m.destination)?.BelongForce?.Id != m.owner)
                    { moves.RemoveAt(i); continue; }
                    if (m.ready < 0)
                    {
                        // PersonReturn advances one path step at a time, with no countdown. The live
                        // mission and its destination are authoritative for both transfer paths.
                        var expected = m.demo ? MissionType.PersonReturn : MissionType.PersonTransform;
                        if (p.missionType == (int)expected && p.missionTarget == m.destination) continue;
                        if (p.missionType != 0 || p.CurrentCity?.Id != m.destination || p.BelongCity?.Id != m.destination)
                        {
                            moves.RemoveAt(i);
                            continue;
                        }
                        m.ready = now + 1;
                        if (!m.demo) arrived++;
                    }
                    if (now >= m.ready) m.team = null;
                    if (now - m.ready >= 2 && (m.demo || now + 1 - m.turn >= AIConfig.Instance.personnelMoveCooldownTurns))
                        moves.RemoveAt(i);
                }
            }
        }

        public void ForgetUploads()
        {
            foreach (var row in encounters) row.upload = null;
        }
        public void ForgetDemonstrations()
        {
            moves.RemoveAll(m => m.demo);
            foreach (var row in encounters) row.moved = false;
        }

        public Intent GetIntent(int force)
        {
            foreach (var item in intents) if (item.force == force) return item;
            return null;
        }

        // Only evidence from this observing force, from completed turns, enters the city's preference.
        public void Profile(int force, int city, int turn, FormationProfile p, int enemy = 0)
        {
            p.Clear();
            if (!FormationSync.Adaptive) return;
            p.model = model;
            p.book = ScenarioTestDriver.IsRunning ? null : book;
            if (enemy == 0)
            {
                // Prefer this front's last confirmed opponent. Never add two opponents' sightings together.
                int recent = -1;
                bool homeContact = false;
                for (int i = 0; i < encounters.Count; i++)
                {
                    var row = encounters[i];
                    if (row.observer != force || row.first >= turn || turn - row.first > 12) continue;
                    bool here = row.home == city;
                    if (homeContact && !here) continue;
                    if (here && !homeContact || row.last > recent || row.last == recent && row.enemy < enemy)
                    { homeContact = here; recent = row.last; enemy = row.enemy; }
                }
            }
            for (int i = 0; i < encounters.Count; i++)
            {
                var e = encounters[i];
                int age = turn - e.first;
                if (e.observer != force || age < 1 || age > 12 || enemy != 0 && e.enemy != enemy) continue;
                if (e.home == city) p.Vote(e, age);
                if (e.eligible && e.closed) p.Learn(e, age, FormationSync.Demonstrate);
            }
        }
    }

    public sealed class FormationProfile
    {
        public FormationModel model;
        internal FormationBook book;
        internal int task, enemyKind, terrain;
        readonly double[] votes = new double[6], scores = new double[73], weights = new double[73];
        readonly int[] count = new int[6], last = new int[6], days = new int[6], samples = new int[73], battles = new int[73];
        double total;

        public void Clear()
        {
            model = null;
            book=null;
            task=enemyKind=terrain=0;
            total = 0;
            Array.Clear(votes,0,6); Array.Clear(count,0,6); Array.Clear(last,0,6); Array.Clear(days,0,6);
            Array.Clear(scores,0,73); Array.Clear(weights,0,73); Array.Clear(samples,0,73); Array.Clear(battles,0,73);
        }

        public void Vote(AIPlanningState.Encounter e, int age)
        {
            int k = e.kind;
            if (k < 1 || k > 5) return;
            double w = Math.Pow(0.5, age / 6.0);
            votes[k] += w;
            total += w;
            count[k]++;
            days[k] |= 1 << age;
            last[k] = Math.Max(last[k], e.last);
        }

        public int Threat(int turn)
        {
            for (int k = 1; k <= 5; k++)
                if (count[k] >= 3 && (days[k] & (days[k] - 1)) != 0 &&
                    turn - last[k] <= 6 && votes[k] >= 0.6 * total) return k;
            return 0;
        }
        public float Confidence => (float)(total / (total + 4));

        public void Learn(AIPlanningState.Encounter e, int age, bool authorized = false)
        {
            if (e.kind < 1 || e.kind > 5 || e.role < 1 || e.role > 6) return;
            Accumulate(e,age,e.kind * 6 + e.role);
            if (e.moved && authorized) Accumulate(e,age,36 + e.kind * 6 + e.role);
        }

        void Accumulate(AIPlanningState.Encounter e, int age, int index)
        {
            double w = Math.Pow(0.5, age / 6.0);
            samples[index]++;
            battles[index] |= 1 << age;
            scores[index] += w * e.points / 1000.0;
            weights[index] += w;
        }

        public int Adjustment(int kind, int role, bool move, Person a=null, Person b=null, Person c=null,
            int aptitude=0, int availableLead=-1)
        {
            if (kind < 1 || kind > 5 || role < 1 || role > 6) return 0;
            int key = kind * 6 + role + (move ? 36 : 0);
            int shared = book!=null && book.rows.Length>0 ?
                book.Bonus(kind,role,move,task,enemyKind,terrain,a,b,c,aptitude,availableLead) :
                FormationSync.Bonus(model, kind, role, move);
            if (samples[key] < 5 || (battles[key] & (battles[key] - 1)) == 0) return shared;
            double gain = FormationRules.Gain(scores[key], weights[key]);
            if (gain <= 0) return Math.Min(0, shared);
            return gain < 0.08 ? shared : Math.Min(6, (int)(gain * 30) + shared);
        }
    }
}
