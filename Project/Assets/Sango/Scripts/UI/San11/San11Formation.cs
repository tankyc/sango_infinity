using UnityEngine;

namespace Sango.Core.San11
{
    internal sealed partial class San11Renderer
    {
        // 4FEC80, 504FE0: 838658 and 8386A0 index the two sets of
        // positions 10..21 and 22..33. Size is the larger joined team.
        static readonly int[] rankIndex = {10,12,16, -1,13,17, -1,-1,18, 11,14,19, -1,15,20, -1,-1,21};
        static readonly Vector3[] ranks =
        {
            new Vector3(0,0,-300), new Vector3(0,0,50), new Vector3(0,0,-300), new Vector3(500,0,-300),
            new Vector3(0,0,50), new Vector3(500,0,100), new Vector3(0,0,-300), new Vector3(400,0,-550),
            new Vector3(700,0,-300), new Vector3(0,0,50), new Vector3(400,0,300), new Vector3(700,0,50),
            new Vector3(0,0,-250), new Vector3(0,0,0), new Vector3(0,0,-250), new Vector3(2100,0,-300),
            new Vector3(0,0,0), new Vector3(2100,0,50), new Vector3(0,0,-250), new Vector3(2500,0,-550),
            new Vector3(2500,0,-300), new Vector3(0,0,0), new Vector3(2500,0,300), new Vector3(2500,0,50)
        };
        readonly Player[,] reserves = new Player[2,3];
        int formSize;
        float formTime, darkTime;
        bool returning;

        public void Challenge(int side, float seconds)
        {
            effects?.ClearDust();
            camera?.Challenge(side);
            players[side]?.Play(Cue.Enter, seconds);
        }

        public void Blackout(float seconds)
        {
            if (seconds > 0) effects?.ClearDust();
            darkTime = seconds;
        }
        public bool Dark => darkTime > 0;

        public void Arrange(int size)
        {
            ClearRanks();
            formSize = size;
            formTime = 0;
            camera?.Formation(size, true);
        }

        public void Reserve(int side, int rank, San11Actor actor)
        {
            reserves[side,rank] = new Player(actor,side);
        }

        public void Depart()
        {
            if (formSize == 0 || returning) return;
            returning = true;
            formTime = 0;
            camera?.Formation(formSize, false);
        }

        void ClearRanks()
        {
            for (int side = 0; side < 2; side++)
                for (int rank = 1; rank < formSize; rank++)
                {
                    reserves[side,rank]?.Dispose();
                    reserves[side,rank] = null;
                }
            formSize = 0;
            returning = false;
        }

        Vector3 RankPosition(int side, int rank)
        {
            int index = rankIndex[side * 9 + rank * 3 + formSize - 1] - 10;
            float t = returning ? formTime / 2 : 1 - formTime;
            return Vector3.Lerp(ranks[index], ranks[index+12], t);
        }

        public bool ProjectRank(int side, int rank, out Vector2 point)
        {
            point = default;
            if (returning || rank >= formSize || formTime < 1 || !InScene ||
                (rank > 0 && reserves[side,rank] == null)) return false;
            Vector3 pos = RankPosition(side, rank) + Vector3.up * 320;
            Vector3 projected = StageCamera.WorldToViewportPoint(pos);
            if (projected.z <= 0) return false;
            point = new Vector2(1 - projected.x, projected.y);
            return true;
        }
    }
}
