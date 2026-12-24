using System;
using System.Collections.Generic;

namespace Sango.Core
{
    // Protocol v1 carries role classes only. It has no game object, person ID or location fields.
    [Serializable]
    public sealed class FormationSample
    {
        public string id;
        public int kind, role, score, moved;
    }

    [Serializable]
    public sealed class FormationBatch
    {
        public int schema = 1;
        public List<FormationSample> rows = new List<FormationSample>(16);
    }

    [Serializable]
    public sealed class FormationWeight
    {
        public int kind, role, bias, moveBias;
    }

    [Serializable]
    public sealed class FormationModel
    {
        public int schema;
        public long generated;
        public FormationWeight[] rows;

        public bool Valid(long now)
        {
            if (schema != 1 || generated <= 0 || generated > now + 300 ||
                rows == null || rows.Length > 30) return false;
            int seen = 0;
            foreach (var r in rows)
            {
                if (r == null || r.kind < 1 || r.kind > 5 || r.role < 1 || r.role > 6 ||
                    r.bias < -500 || r.bias > 500 || r.moveBias < -500 || r.moveBias > 500)
                    return false;
                int bit = 1 << ((r.kind - 1) * 6 + r.role - 1);
                if ((seen & bit) != 0) return false;
                seen |= bit;
            }
            return true;
        }

        // A model is a small tie-breaker. It cannot add orders, grant units or bypass validation.
        public int Bonus(int kind, int role, bool deployment)
        {
            foreach (var r in rows)
                if (r.kind == kind && r.role == role)
                    return Math.Max(-4, Math.Min(4, (deployment ? r.moveBias : r.bias) / 40));
            return 0;
        }
    }

    public static class FormationRules
    {
        public static int Limit(int n) => n < 1 ? 0 : n < 6 ? 1 : n < 14 ? 2 : 3;

        // Role is defined by the additional capability relative to the leader.
        public static int Role(int size, int intelligenceGain, int strengthGain)
        {
            if (size <= 1) return 1;
            if (size == 3) return intelligenceGain >= 15 ? 5 : 6;
            return intelligenceGain >= 15 ? 2 : strengthGain >= 15 ? 3 : 4;
        }

        public static int Exchange(int inflicted, int received)
        {
            long total = (long)inflicted + received;
            return total <= 0 ? 500 : (int)(1000L * inflicted / total);
        }

        public static double Gain(double weightedScore, double weight, double prior = 0.5)
            => (weightedScore + 5 * prior) / (weight + 5) - prior;

        public static float Counter(float[][] matrix, int mine, int enemy)
        {
            if (matrix == null || mine <= 0 || enemy <= 0 || mine >= matrix.Length || enemy >= matrix.Length ||
                matrix[mine] == null || matrix[enemy] == null || matrix[mine].Length <= enemy ||
                matrix[enemy].Length <= mine) return 0;
            float diff = matrix[mine][enemy] - matrix[enemy][mine];
            return float.IsNaN(diff) ? 0 : Math.Max(-0.5f, Math.Min(0.5f, diff));
        }
    }
}
