using Sango.Manager;
using UnityEngine;

namespace Sango.Core.San11
{
    // Original SE numbers are independent of GameMedia IDs (10/11 there are music).
    internal static class San11Sound
    {
        static readonly double[] next = new double[200];
        static readonly System.Random variants = new System.Random();

        internal static string Resource(int id) =>
            (uint)id >= 200 || id is 87 or 96 or 104 or 149 ? null : $"Assets/Sound/San11/SE_{id:D3}.wav";

        // 6618A0 -> 67C6F0 / 67C790 -> 67BD90. Script arguments are a third
        // numbering scheme. Keep the four blank SE slots here for diagnostics.
        internal static int FromEventCode(int code) => code switch
        {
            >= 0 and <= 3 => code,
            >= 5 and <= 14 => code - 1,
            >= 17 and <= 19 => code - 3,
            200 => 20,
            >= 203 and <= 204 => code - 182,
            208 => 23,
            >= 210 and <= 220 => code - 186,
            >= 300 and <= 310 => code - 264,
            >= 313 and <= 324 => code - 266,
            >= 326 and <= 327 => code - 267,
            >= 331 and <= 332 => code - 270,
            >= 334 and <= 337 => code - 270,
            >= 339 and <= 343 => code - 271,
            >= 347 and <= 349 => code - 274,
            >= 351 and <= 356 => code - 275,
            >= 358 and <= 362 => code - 276,
            >= 364 and <= 369 => code - 277,
            >= 371 and <= 387 => code - 278,
            >= 400 and <= 423 => code - 275,
            425 => 149,
            >= 500 and <= 504 => code - 345,
            >= 506 and <= 507 => code - 346,
            >= 510 and <= 516 => code - 348,
            >= 600 and <= 616 => code - 428,
            618 => 189,
            _ => -1
        };

        // 67D540 adds 347 to the script's cut-in index. 5897A0 selects the sound.
        internal static int EventCutIn(int index) => (uint)index < 60 ? 190 + index / 20 : -1;

        internal static void Play(int id) => PlayOriginal(id, 1f);

        internal static void Stop(int id, ref int channel)
        {
            if (channel < 0) return;
            if (Application.isPlaying) AudioManager.Instance.StopSfxIfPlaying(channel, Resource(id));
            channel = -1;
        }

        // GameMedia and scripted Se commands share the cooldown with direct animation cues.
        // Custom mod paths, music and voices still go to the existing player unchanged.
        internal static int PlayResource(string path, float volume)
        {
            const string prefix = "Assets/Sound/San11/SE_";
            if (path != null && path.Length == prefix.Length + 7 &&
                path.StartsWith(prefix, System.StringComparison.Ordinal) &&
                int.TryParse(path.Substring(prefix.Length, 3), out int id) && Resource(id) == path)
                return PlayOriginal(id, volume);
            return AudioManager.Instance.PlaySfx(path, volume);
        }

        internal static int PlayOriginal(int id, float volume)
        {
            if (!Application.isPlaying || (uint)id >= next.Length || volume <= 0) return -1;
            var audio = AudioManager.Instance;
            if (!audio.IsInitialized || audio.SfxVolume <= 0 || Time.unscaledTimeAsDouble < next[id]) return -1;
            string path = Resource(id);
            if (path == null) return -1;
            int channel = audio.PlaySfx(path, volume);
            if (channel < 0) return channel;
            // 4D0570 / 4D1800, 8B1470. Suppress the same event across both sides.
            if (id is 2 or 3 or 6 or 7 or >= 9 and <= 13 or 24 or 25 or >= 27 and <= 145 or >= 147)
                next[id] = Time.unscaledTimeAsDouble + .3;
            return channel;
        }

        // 597F20, 597A60. Project BuildingKindType has its own numbering.
        internal static int TrapCutIn(BuildingKindType kind) => kind switch
        {
            BuildingKindType.Fire or BuildingKindType.FireBall => 101,
            BuildingKindType.HellFire or BuildingKindType.HellFireBall => 116,
            BuildingKindType.Inferno or BuildingKindType.InfernoBall => 117,
            BuildingKindType.Rockfall => 118,
            _ => -1
        };

        internal static int TrapImpact(BuildingKindType kind) => kind switch
        {
            BuildingKindType.Fire or BuildingKindType.FireShip => 61,
            BuildingKindType.HellFire or BuildingKindType.Inferno => 62,
            _ => -1
        };

        internal static int FireballShot(BuildingKindType kind) => kind switch
        {
            BuildingKindType.FireBall => 9,
            BuildingKindType.HellFireBall => 10,
            BuildingKindType.InfernoBall => 11,
            _ => -1
        };

        // 5B0EC8 and 592A5B set the damage type at +70h, read by 565DB0 at +25Ch.
        internal static int StrategyAttack(StrategyType type) => type switch
        {
            StrategyType.Fukuhei => 69,
            StrategyType.Doushiuchi => 80,
            _ => -1
        };

        internal static void DrumTower(Troop troop)
        {
            if (!troop.buildingImproveMap.TryGetValue("BuildingImproveTroopAttack", out var buff)) return;
            var tower = buff?.Building;
            if (tower?.BuildingType?.kind == (int)BuildingKindType.DrumTower &&
                tower.Render?.IsEffectVisible() == true)
                Play(111); // 584C07
        }

        internal static int Disaster(City.DisasterType type) => type switch
        {
            City.DisasterType.Ekibyou => 20,
            City.DisasterType.Inago => 21,
            City.DisasterType.Housaku => 22,
            _ => -1
        };

        // 505500 -> 4FCA70 -> 838C18[5/30]. 4FD550 skips slot 21.
        internal static int Charge(int field) => field switch { 0 => 130, 1 or 2 => 154, _ => -1 };

        // The 501330 sound belongs to the defender command, not the wind-up.
        // Pick cosmetic variants locally, without advancing the simulation RNG.
        internal static int DuelImpact(Cue reaction, Cue attack, bool alternate) => reaction switch
        {
            Cue.Dodge => 132,
            Cue.Block or Cue.HighBlock => alternate ? 131 : 133,
            Cue.HeavyHit or Cue.HiddenHit => 129,
            Cue.FeintHit => 125,
            Cue.Hit or Cue.Knockdown => attack switch
            {
                Cue.StrikeA => 127,
                Cue.StrikeB or Cue.StrikeC => 128,
                Cue.StrikeD => 129,
                Cue.StrikeE => alternate ? 125 : 126,
                _ => -1
            },
            _ => -1
        };

        internal static void Duel(Cue cue, Cue opponent = Cue.Idle)
        {
            bool alternate = variants.Next(2) != 0;
            if (cue == Cue.FeintHit) Play(138); // 503343, counterattack before impact
            Play(cue switch
            {
                Cue.Special or Cue.Peerless => 147, // 5018B0, 502580
                Cue.Spirit or Cue.Guard or Cue.WeakPoint => 148, // 501CF0, 501EE0, 5020D0
                Cue.Hidden => 139, // 502AE0
                Cue.Feint => alternate ? 136 : 137, // 502ED0
                _ => DuelImpact(cue, opponent, alternate)
            });
        }

        // 50A4EF / 505EC0 tests the winner's player slot. Slot 27 selects BGM.
        internal static void DuelResult(bool playerWon)
        {
            Play(134); // 5048F3
            if (!playerWon) Play(151); // 50490D, slot 28
        }

        // 518220 -> 51CD40 -> 517CA0 / 8B50A0. Card placement is command 8.
        internal static int Debate(Cue cue, bool angry = false) => cue switch
        {
            Cue.Attack => 155,
            Cue.Draw => 156,
            Cue.Ignore or Cue.Compose or Cue.Agitate => 157,
            Cue.Hit => 158,
            Cue.Rage => 159,
            Cue.Shout or Cue.Ftk => 160,
            Cue.Topic or Cue.StrongTopic when angry => 160, // 5195C0
            Cue.HeavyHit => 161,
            Cue.Fall or Cue.PushFall or Cue.Lose => 163,
            Cue.Counter => 164,
            Cue.Provoked => 166,
            Cue.Rethink => 168,
            _ => -1
        };
    }
}
