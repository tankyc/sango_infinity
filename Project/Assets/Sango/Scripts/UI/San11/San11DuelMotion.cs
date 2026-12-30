using UnityEngine;

namespace Sango.Core.San11
{
    // Single-rider motion lists submitted by 504F00. Durations are seconds.
    // Command numbers index the appropriate side's FCVD bank, never LINK directly.
    internal sealed class San11DuelMotion
    {
        readonly Motion[] bank;
        readonly int[] sequence = new int[10];
        readonly System.Random random;
        // 501ADC..501B14: wait 1000 ms, then 670 ms to enable slot 25
        // (weapon), then 530 ms to the paired slash and defender impact.
        internal const float Raise = 1f + .670f;
        const float Cut = .577f, Flurry = 5f / 60;
        internal const float DeadlyContact = Raise + .530f;
        // The dense part of KSEF 202 begins five frames after the release key.
        // Keep the black shot through the peak instead of cutting away at frame 2.
        const float ImpactHold = .2f;

        internal static bool DeadlyTrail(float time) => time >= Raise && time < Raise + Cut;

        internal static Cue KnockdownFor(Cue attack) => attack switch
        {
            Cue.Special or Cue.WeakPoint or Cue.Peerless => Cue.HeavyKnockdown,
            Cue.Hidden or Cue.Feint => Cue.HiddenKnockdown,
            _ => Cue.Knockdown
        };

        internal static bool IsKnockdown(Cue cue) =>
            cue is Cue.Knockdown or Cue.HeavyKnockdown or Cue.HiddenKnockdown;

        // Finish command 6 before blending back to the mounted idle pose.
        internal static float DeadlyBlend(float time) =>
            Mathf.SmoothStep(0, 1, Mathf.Min(time / (Raise / 6), (Raise + Cut + ImpactHold - time) / ImpactHold));

        public San11DuelMotion(Motion[] clips, int side)
        {
            bank = clips;
            random = new System.Random(side + 1);
        }

        float Length(int id) => (bank[id].Frames - 1) / 60f;

        // 50288E / 502A9D bracket the rapid cuts. 4FC510 resets every 50 ms.
        // Cross a tick once, without replaying all missed ticks after a slow frame.
        internal bool FlurryTick(float before, float now)
        {
            float start = Length(21) + Length(45);
            return now >= start && now < Duration(Cue.Peerless) &&
                (before < start || (int)((before - start) / .05f) < (int)((now - start) / .05f));
        }

        // Effect commands after the initial pose, measured on the same local
        // clock as Sample. Crossing a key works even if a game frame skips it.
        public int Release(Cue cue, float before, float now, out float age)
        {
            (int id, float key) = cue switch
            {
                Cue.Special => (202, DeadlyContact),                // 5018B0, slots 34/35
                Cue.WeakPoint => (203, Length(22) + 1f),            // 5020D0, slots 36/37
                Cue.Peerless => (194, Length(21) + .450f),          // 502580, slots 21/22
                Cue.Hidden => (193, .800f),                         // 502AE0, slots 19/20
                Cue.Feint => (200, Length(48) + 1.1f),              // 502ED0, slots 31/32
                _ => (-1, 0f)
            };
            age = now - key;
            return before < key && now >= key ? id : -1;
        }

        public float Duration(Cue cue) => cue switch
        {
            Cue.Special => Raise + Cut + ImpactHold,              // 5018B0 + impact
            Cue.Spirit or Cue.Guard => Length(22),                // 501CF0 / 501EE0
            Cue.WeakPoint => Length(22) + Length(45) + Length(10), // 5020D0
            Cue.Peerless => Length(21) + Length(45) + 9 * Flurry + Length(18),
            Cue.Hidden => Length(11),                             // 502AE0
            Cue.Feint => Length(48) + 1.3f,                       // 502ED0
            _ => 1.4f
        };

        public void Begin(Cue cue)
        {
            if (cue != Cue.Peerless) return;
            // 502580 inserts at most two candidates, excluding the previous motion.
            int last = -1;
            for (int i = 0; i < sequence.Length; i++)
            {
                int a = last == 18 ? 19 : 18;
                int b = last == 18 || last == 19 ? 20 : 19;
                last = sequence[i] = random.Next(2) == 0 ? a : b;
            }
        }

        public void Sample(Cue cue, float progress, ref Motion clip, ref float local)
        {
            int id;
            float t = progress * Duration(cue);
            if (cue == Cue.Special)
            {
                id = t < Raise ? 21 : 6;
                local = t < Raise ? t / Raise : Mathf.Clamp01((t - Raise) / Cut);
            }
            else if (cue == Cue.Peerless || cue == Cue.WeakPoint)
            {
                id = cue == Cue.Peerless ? 21 : 22;
                if (t >= Length(id))
                {
                    t -= Length(id);
                    id = 45;
                    if (t >= Length(id))
                    {
                        t -= Length(id);
                        if (cue == Cue.Peerless)
                        {
                            int hit = Mathf.Min(9, (int)(t / Flurry));
                            t -= hit * Flurry;
                            id = sequence[hit];
                            if (hit < 9)
                            {
                                clip = bank[id];
                                local = t / Flurry;
                                return;
                            }
                        }
                        else id = 10;
                    }
                }
                local = Mathf.Clamp01(t / Length(id));
            }
            else return;
            clip = bank[id];
        }
    }
}
