using System;
using System.Collections.Generic;

namespace Sango.Core.San11
{
    internal enum SchemeResult { Success, Failed, Detected }
    internal enum SchemeCue { Sound, GlobalSound, Voice, Effect, Flat, Portrait, Opening, Message, Attack, Reaction, Settle }

    // Target -1 is the caster, 0 the selected cell, 1..n its affected neighbours.
    // Attack.Id is the attacker index. Opening.Id and Message.Id are 49CB60 templates.
    internal readonly struct SchemeEvent
    {
        internal readonly int Ms, Id, Target;
        internal readonly SchemeCue Kind;
        internal SchemeEvent(int ms, SchemeCue kind, int id, int target)
        {
            Ms = ms;
            Kind = kind;
            Id = id;
            Target = target;
        }
    }

    internal sealed class SchemePlan
    {
        internal readonly IReadOnlyList<SchemeEvent> Events;
        internal readonly int DurationMs, ImpactMs;

        internal SchemePlan(List<SchemeEvent> events, int duration, int impact)
        {
            Events = events;
            DurationMs = duration;
            ImpactMs = impact;
        }
    }

    // 5933A0 -> 591270..592ED0. Consume the existing hit/critical and area rolls.
    // This score never picks a new combat target, changes a buff or calls GameRandom.
    internal static class TroopSchemePresentation
    {
        internal const int AttackMs = 2500;
        internal const int AttackHitMs = 1200; // Unity TroopCast.Hit
        internal const int PortraitMs = 1500; // 584ECC

        // 402310 -> 4442A0 -> 444150, with the two-high-words seed from 444040.
        // Keep the visual stream local to a cast. Its seed comes from the replay,
        // and sampling a paused or skipped frame never consumes another draw.
        internal sealed class VisualRolls
        {
            readonly uint[] state = new uint[624];
            int index;

            internal VisualRolls(uint seed)
            {
                for (int i = 0; i < state.Length; ++i)
                {
                    uint hi = seed & 0xffff0000u;
                    seed = unchecked(69069u * seed + 1);
                    state[i] = hi | (seed >> 16);
                    seed = unchecked(69069u * seed + 1);
                }
            }

            internal int Next(uint limit)
            {
                int i = index;
                index = (i + 1) % state.Length;
                uint x = (state[i] & 0x80000000u) | (state[index] & 0x7fffffffu);
                uint y = state[(i + 397) % state.Length] ^ (x >> 1) ^ ((x & 1) == 0 ? 0u : 0x9908b0dfu);
                state[i] = y;
                y ^= y >> 11;
                y ^= (y << 7) & 0x9d2c5680u;
                y ^= (y << 15) & 0xefc60000u;
                y ^= y >> 18;
                return (int)(y % limit);
            }
        }

        internal static bool Supports(Skill skill)
        {
            if (skill == null || !skill.IsStrategy() || skill.timelineData != null) return false;
            var type = (StrategyType)skill.strategyType;
            if (type < StrategyType.Shouka || type > StrategyType.Rakurai) return false;
            return skill.visualType == "Strategy" ||
                   type == StrategyType.Rakurai && skill.visualType == "ThunderboltSkill" ||
                   type == StrategyType.Yojutsu && skill.visualType == "DemonSkill";
        }

        // ImpactMs is the one callback to the simulation. DurationMs also retains
        // the final movement and effect tail for Unity's queued render event.
        internal static SchemePlan Plan(StrategyType type, SchemeResult result, bool critical, bool player,
            bool chain = false, int targetCount = 1, bool hasTarget = true, bool alternate = false,
            bool counter = false, bool targetPlayer = false, bool targetTroop = true,
            int lightningJitter = 0, IReadOnlyList<bool> troopTargets = null, uint? visualSeed = null,
            bool chainReport = false)
        {
            int opening = type switch
            {
                StrategyType.Fire => hasTarget ? 0x1B68 : 0x1B69,
                StrategyType.Shouka => 0x1B9B,
                StrategyType.Gihou => 0x1BB7,
                StrategyType.Kakuran => 0x1BC4,
                StrategyType.Chinsei => 0x1BD2,
                StrategyType.Fukuhei => 0x1BED,
                StrategyType.Doushiuchi => 0x1C0F,
                StrategyType.Yojutsu => 0x1C31,
                StrategyType.Rakurai => 0x1C3D,
                _ => 0
            };
            if (opening == 0) return null;
            bool hit = result == SchemeResult.Success;
            critical &= hit;
            bool primaryTroop = hasTarget && targetTroop;
            var events = new List<SchemeEvent>(12);
            int ms = 0, impact = -1;
            void Add(SchemeCue kind, int id, int target = -1) => events.Add(new SchemeEvent(ms, kind, id, target));
            void Settle()
            {
                if (impact >= 0) return;
                impact = ms;
                Add(SchemeCue.Settle, 0, 0);
            }
            bool TroopAt(int i) => i == 0 ? primaryTroop :
                troopTargets == null || (i < troopTargets.Count && troopTargets[i]);

            VisualRolls rolls = null;
            int Draw(uint limit, int fallback) => visualSeed.HasValue
                ? (rolls ??= new VisualRolls(visualSeed.Value)).Next(limit) : fallback;
            int VoiceVariant() => Draw(2, alternate ? 1 : 0);

            // 593A1C..593A75. The counter announcement belongs to the new
            // caster and finishes before its own scheme opening.
            if (counter)
            {
                Add(SchemeCue.Message, 0x1D97);
                ms += 1000;
            }
            Add(SchemeCue.Opening, opening);
            // 59213D and 592FA2 precede the common cast, including on critical hits.
            if (player && hit && type is StrategyType.Yojutsu or StrategyType.Rakurai)
            {
                bool thunder = type == StrategyType.Rakurai;
                Add(SchemeCue.GlobalSound, thunder ? 121 : 120);
                Add(SchemeCue.Flat, thunder ? 127 : 126);
                ms += 1000;
            }

            // 591060. The counter (593A6A, mode 1) takes precedence over the
            // critical flag. Mode 2 is a chain and uses the regular cast branch.
            Add(SchemeCue.Voice, type switch
            {
                StrategyType.Fire => 53 - VoiceVariant(),
                StrategyType.Shouka => 54,
                StrategyType.Chinsei => 55,
                StrategyType.Yojutsu or StrategyType.Rakurai => 56,
                _ => 50
            });
            if (counter) Add(SchemeCue.Sound, 91);
            else if (critical) Add(SchemeCue.GlobalSound, 79);
            else Add(SchemeCue.Sound, 57);
            Add(SchemeCue.Effect, counter ? 77 : critical ? 79 : 58);
            ms += 1000;

            if (!hit)
            {
                if (result == SchemeResult.Failed && primaryTroop &&
                    type is StrategyType.Fire or StrategyType.Gihou or StrategyType.Kakuran
                        or StrategyType.Fukuhei or StrategyType.Doushiuchi)
                    Add(SchemeCue.Voice, 70, 0);
                int failure = type switch
                {
                    StrategyType.Fire => 0x1B8F,
                    StrategyType.Shouka => 0x1BAD,
                    StrategyType.Gihou => 0x1BC3,
                    StrategyType.Kakuran => 0x1BD1,
                    StrategyType.Chinsei => 0x1BE3,
                    StrategyType.Fukuhei => 0x1C03,
                    StrategyType.Doushiuchi => 0x1C26,
                    StrategyType.Yojutsu => 0x1C32,
                    _ => 0x1C4C
                };
                bool self = type is StrategyType.Fire or StrategyType.Shouka or StrategyType.Chinsei or StrategyType.Rakurai;
                Add(SchemeCue.Message, failure, self ? -1 : 0);
                // 593548..5935CA: a normal miss never gets the detection cues.
                if (result == SchemeResult.Detected && hasTarget)
                {
                    Add(SchemeCue.Effect, 84, 0);
                    Add(SchemeCue.Sound, 95, 0);
                    if (primaryTroop) Add(SchemeCue.Voice, 69, 0);
                }
            }
            else switch (type)
            {
                case StrategyType.Fire:
                    // SetFire owns both the persistent fire and its sound.
                    Settle();
                    Add(SchemeCue.Message, hasTarget ? 0x1B76 : 0x1B82, hasTarget ? 0 : -1);
                    break;
                case StrategyType.Shouka:
                    // 5916D0. PutoutFire owns SE 58 on a real fire.
                    for (int i = 0; i < (chain ? targetCount : 1); i++) Add(SchemeCue.Effect, 59, i);
                    Settle();
                    if (primaryTroop) Add(SchemeCue.Message, 0x1BA5, 0);
                    break;
                case StrategyType.Gihou:
                case StrategyType.Kakuran:
                    // 59190D / 591B5D. BuffManager emits SE 40/39 on transition.
                    if (primaryTroop) Add(SchemeCue.Voice, 66 + 2 * VoiceVariant(), 0);
                    // 4AEAFA / 4AEB1E select the affected unit's speech template.
                    for (int i = 0; i < (chain ? targetCount : 1); i++)
                        if (TroopAt(i)) Add(SchemeCue.Message, type == StrategyType.Gihou ? 0x16E4 : 0x16D6, i);
                    Settle();
                    break;
                case StrategyType.Chinsei:
                    // 4AD8A0. Only the selected unit has the audible recovery.
                    Settle();
                    if (primaryTroop)
                    {
                        Add(SchemeCue.Message, 0x1BDC, 0);
                        Add(SchemeCue.Effect, 60, 0);
                    }
                    if (critical || chain)
                        for (int i = 1; i < targetCount; i++)
                            if (TroopAt(i)) Add(SchemeCue.Effect, 60, i);
                    break;
                case StrategyType.Fukuhei:
                case StrategyType.Doushiuchi:
                    // 5928BB / 592A66 request attacks. 565DB0 reads +25C = 1/2.
                    bool ambush = type == StrategyType.Fukuhei;
                    int source = ambush ? -1 : 0;
                    if (!primaryTroop) break;
                    if (ambush)
                    {
                        Add(SchemeCue.Message, 0x1BF8, 0);
                        // 5B0EA9..5B0EB3 pass critical at +14h; 5AFF25 forces
                        // the nested attack critical. 5861F8..586228 then call
                        // 584E80 for a visible player, independently of 591060.
                        // 592A20..592A3F (infighting) pass zero in that slot.
                        if (critical && player)
                        {
                            Add(SchemeCue.Portrait, 0);
                            ms += PortraitMs;
                        }
                    }
                    for (int i = ambush ? 0 : 1; i < targetCount; i++)
                    {
                        if (!TroopAt(i)) continue;
                        Add(SchemeCue.Effect, ambush ? 75 : 62, source);
                        Add(SchemeCue.Sound, San11Sound.StrategyAttack(type), source);
                        // 570121 -> 561C60: the first attacker has +248 = 1.
                        // 565E9D returns early for ambush. Infighting continues
                        // through 565F44 with +24C = 0.
                        if (!ambush) Add(SchemeCue.Voice, 29 - VoiceVariant(), source);
                        Add(SchemeCue.Attack, source, i);
                        ms += AttackHitMs;
                        // 570269 -> 564030 -> 5660DD. TroopCast supplies the
                        // physical hit and sound, then the defender reacts.
                        Add(SchemeCue.Voice, 66 + VoiceVariant(), i);
                        Settle();
                        ms += AttackMs - AttackHitMs;
                        if (ambush || !critical) break;
                    }
                    if (!ambush && impact >= 0) Add(SchemeCue.Message, 0x1C1B, 0);
                    break;
                case StrategyType.Yojutsu:
                    // 5921E1..5922B4. Use the caller's affected troops, in order.
                    if (primaryTroop)
                    {
                        Add(SchemeCue.Sound, 81, 0);
                        Add(SchemeCue.Effect, 63, 0);
                        ms += 2000;
                    }
                    bool anyTroop = false;
                    for (int i = 0; i < targetCount; i++)
                    {
                        if (!TroopAt(i)) continue;
                        anyTroop = true;
                        Add(SchemeCue.Sound, 84, i);
                        Add(SchemeCue.Effect, 68, i);
                        ms += 500;
                    }
                    // 5922E5..592368. Only after settlement can playback find
                    // the first newly affected troop, or substitute the first
                    // resisting troop's line 70 if none changed status.
                    Settle();
                    if (anyTroop) Add(SchemeCue.Voice, 66 + 2 * VoiceVariant(), 0);
                    break;
                case StrategyType.Rakurai:
                    // 593271, 5932AD -> 592D60. The selected cell is struck even
                    // on empty ground. Only troop reactions add the 1000 ms wait.
                    Add(SchemeCue.Message, primaryTroop ? 0x1C3E : 0x1C4B, primaryTroop ? 0 : -1);
                    for (int i = 0; i < Math.Max(1, targetCount); i++)
                    {
                        Add(SchemeCue.Effect, 64, i);
                        Add(SchemeCue.Sound, 85, i);
                        // 592DBE draws separately for every struck cell.
                        ms += 100 + Draw(100, Math.Clamp(lightningJitter, 0, 99));
                        if (!TroopAt(i)) continue;
                        // 592E0E -> 570B40 -> 56406A: troop action 29.
                        Add(SchemeCue.Reaction, 29, i);
                        // 5B1330 clears +0 and sets +8 to -1 even for a critical
                        // spell. 564030 -> 561AF0 sets +248 and +250, so 5671A0
                        // enters 565FF0 at the ordinary hit branch (5660B4).
                        Add(SchemeCue.Effect, 36, i);
                        Add(SchemeCue.Sound, 60, i);
                        Add(SchemeCue.Voice, 66 + VoiceVariant(), i);
                        ms += 1000;
                    }
                    break;
            }
            Settle();
            // 4AEC24: the local report follows a successful change of status.
            if (hit && primaryTroop && type is StrategyType.Gihou or StrategyType.Kakuran)
            {
                if (player) Add(SchemeCue.GlobalSound, 2);
                else if (targetPlayer) Add(SchemeCue.GlobalSound, 3);
            }
            // 5936E4 -> 593902..59393B: only the first five schemes can
            // announce a chain. Infinity has already resolved the spread in
            // Settle, so preserve the pause without issuing another cast.
            if (chainReport && chain && hit && !counter && targetCount > 1 &&
                type is StrategyType.Fire or StrategyType.Shouka or StrategyType.Gihou
                    or StrategyType.Kakuran or StrategyType.Chinsei)
            {
                Add(SchemeCue.Message, 0x1D96);
                ms += 1000;
            }
            return new SchemePlan(events, ms + 1000, impact);
        }
    }
}
