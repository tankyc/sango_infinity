namespace Sango.Core
{

    // A fixed destination consumes four integers. Coordinates must never be decoded as another command.
    internal readonly struct SkillOffset
    {
        internal readonly SkillCellOffsetType Type;
        internal readonly int Length, X, Y;

        SkillOffset(SkillCellOffsetType type, int length, int x, int y)
        {
            Type = type;
            Length = length;
            X = x;
            Y = y;
        }

        internal static bool TryRead(int[] data, ref int cursor, out SkillOffset step)
        {
            step = default;
            if (data == null || cursor < 0 || cursor > data.Length - 2) return false;
            var type = (SkillCellOffsetType)data[cursor++];
            int length = data[cursor++];
            if (type == SkillCellOffsetType.Master指定位置 || type == SkillCellOffsetType.Target指定位置)
            {
                if (cursor > data.Length - 2) return false;
                step = new SkillOffset(type, 0, data[cursor++], data[cursor++]);
            }
            else
            {
                if (length == int.MinValue) return false;
                step = new SkillOffset(type, length, 0, 0);
            }
            return true;
        }
    }

    public enum SkillCellOffsetType : int
    {
        None = 0,
        /// <summary>
        /// 施法者按施法者->目标方向位移,直到移不动
        /// </summary>
        Master = 1,

        /// <summary>
        /// 目标按施法者->目标方向位移,直到移不动
        /// </summary>
        Target = 2,

        /// <summary>
        /// 施法者按施法者->目标方向位移,直到移不动,并对阻挡者进行碰撞检测
        /// </summary>
        MasterBlock = 3,

        /// <summary>
        /// 目标按施法者->目标方向位移,直到移不动,并对阻挡者进行碰撞检测
        /// </summary>
        TargetBlock = 4,

        /// <summary>
        /// 施法者从最末开始往初始位置找,找到第一个落脚点,位移至此
        /// </summary>
        MasterJustCheckEnd = 5,

        /// <summary>
        /// 施法者随机位移到周围可移动的格子
        /// </summary>
        MasterRandom = 6,

        /// <summary>
        /// 目标随机位移到周围可移动的格子
        /// </summary>
        TargetRandom = 7,

        /// <summary>
        /// 施法者位移到指定位置
        /// </summary>
        Master指定位置 = 8,

        /// <summary>
        /// 目标位移到指定位置
        /// </summary>
        Target指定位置 = 9
    }
}
