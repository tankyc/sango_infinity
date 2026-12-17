using Newtonsoft.Json;
using System.Collections.Generic;

namespace Sango.Core
{
    /// <summary>
    /// 势力加成数据。
    /// <para>
    /// 设计要点（对应"可配置、可动态调整"两项需求）：
    /// 1. 基础值字段带 <see cref="JsonProperty"/>，可写在剧本 forceSet / 存档 JSON 中，属于静态配置；
    /// 2. 增量字段带 <see cref="JsonIgnore"/>，只由 <c>ForceChange*</c> 修改型 Action 在 Init 时累加、
    ///    Clear 时撤销，不写档。这样读档重建 actionList 时不会把上局已写档的增量再加一遍；
    /// 3. 对外只暴露"基础值 + 运行时增量"的只读属性/方法，业务侧（Person / Troop / City）不关心来源。
    /// </para>
    /// 兵种类加成以兵种 kind 为键；kind=0 表示"全兵种"，与具体兵种的配置相加后一起返回。
    /// </summary>
    [JsonObject(MemberSerialization.OptIn)]
    public class ForceBonusData
    {
        // ============================== 静态配置值（入档） ==============================

        /// <summary>全势力武将带兵上限加成（对齐原版军制改革 gunseikaikaku_command_）</summary>
        [JsonProperty]
        public int troopsLimit;

        /// <summary>全势力部队/据点士气上限加成（对齐原版熟练兵 jukurenhei_energy_）</summary>
        [JsonProperty]
        public int moraleLimit;

        /// <summary>兵种攻击力加成，key 为兵种 kind，0 = 全兵种</summary>
        [JsonProperty]
        public Dictionary<int, int> troopAttack = new Dictionary<int, int>();

        /// <summary>兵种防御力加成，key 为兵种 kind，0 = 全兵种</summary>
        [JsonProperty]
        public Dictionary<int, int> troopDefence = new Dictionary<int, int>();

        /// <summary>兵种移动力加成，key 为兵种 kind，0 = 全兵种</summary>
        [JsonProperty]
        public Dictionary<int, int> troopMoveAbility = new Dictionary<int, int>();

        // ============================== 运行时增量（不入档） ==============================

        [JsonIgnore] int troopsLimitDelta;
        [JsonIgnore] int moraleLimitDelta;
        [JsonIgnore] readonly Dictionary<int, int> troopAttackDelta = new Dictionary<int, int>();
        [JsonIgnore] readonly Dictionary<int, int> troopDefenceDelta = new Dictionary<int, int>();
        [JsonIgnore] readonly Dictionary<int, int> troopMoveAbilityDelta = new Dictionary<int, int>();

        /// <summary>势力带兵上限加成（配置值 + Action 增量）</summary>
        public int TroopsLimit { get { return troopsLimit + troopsLimitDelta; } }

        /// <summary>势力士气上限加成（配置值 + Action 增量）</summary>
        public int MoraleLimit { get { return moraleLimit + moraleLimitDelta; } }

        /// <summary>取得指定兵种的攻击力加成</summary>
        public int GetTroopAttack(int kind) { return GetValue(troopAttack, troopAttackDelta, kind); }

        /// <summary>取得指定兵种的防御力加成</summary>
        public int GetTroopDefence(int kind) { return GetValue(troopDefence, troopDefenceDelta, kind); }

        /// <summary>取得指定兵种的移动力加成</summary>
        public int GetTroopMoveAbility(int kind) { return GetValue(troopMoveAbility, troopMoveAbilityDelta, kind); }

        /// <summary>由修改型 Action 增减带兵上限加成</summary>
        public void AddTroopsLimit(int delta) { troopsLimitDelta += delta; }

        /// <summary>由修改型 Action 增减士气上限加成</summary>
        public void AddMoraleLimit(int delta) { moraleLimitDelta += delta; }

        /// <summary>由修改型 Action 增减指定兵种的攻击力加成</summary>
        public void AddTroopAttack(int kind, int delta) { AddValue(troopAttackDelta, kind, delta); }

        /// <summary>由修改型 Action 增减指定兵种的防御力加成</summary>
        public void AddTroopDefence(int kind, int delta) { AddValue(troopDefenceDelta, kind, delta); }

        /// <summary>由修改型 Action 增减指定兵种的移动力加成</summary>
        public void AddTroopMoveAbility(int kind, int delta) { AddValue(troopMoveAbilityDelta, kind, delta); }

        /// <summary>
        /// 清空全部运行时增量。Force.Init 重建 actionList 前调用，
        /// 防止同一进程内重复初始化造成增量残留（Clear 未成对被调用时尤其重要）。
        /// </summary>
        public void ResetDeltas()
        {
            troopsLimitDelta = 0;
            moraleLimitDelta = 0;
            troopAttackDelta.Clear();
            troopDefenceDelta.Clear();
            troopMoveAbilityDelta.Clear();
        }

        /// <summary>
        /// 读取加成：kind=0 的"全兵种"值与具体兵种值相加。
        /// 配置字典可能为 null（旧存档没有这些字段），因此统一做空指针保护。
        /// </summary>
        static int GetValue(Dictionary<int, int> baseValues, Dictionary<int, int> deltas, int kind)
        {
            int result = 0;
            int value;

            if (baseValues != null)
            {
                if (baseValues.TryGetValue(0, out value)) result += value;
                if (baseValues.TryGetValue(kind, out value)) result += value;
            }
            if (deltas != null)
            {
                if (deltas.TryGetValue(0, out value)) result += value;
                if (deltas.TryGetValue(kind, out value)) result += value;
            }
            return result;
        }

        /// <summary>把增量累加到指定兵种，结果为 0 时移除键，避免字典无限膨胀</summary>
        static void AddValue(Dictionary<int, int> deltas, int kind, int delta)
        {
            if (deltas == null) return;

            int current;
            deltas.TryGetValue(kind, out current);
            current += delta;
            if (current == 0) deltas.Remove(kind);
            else deltas[kind] = current;
        }
    }
}
