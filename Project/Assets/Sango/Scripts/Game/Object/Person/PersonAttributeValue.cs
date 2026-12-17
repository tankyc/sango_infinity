using System;
using System.Collections;
using Newtonsoft.Json;

namespace Sango.Core
{
    [JsonObject(MemberSerialization.OptIn)]
    public class PersonAttributeValue : IAarryDataObject
    {
        public int changeId = 5;
        AttributeChangeType _changeType;
        /// <summary>
        /// 能力变化类型
        /// </summary>
        public AttributeChangeType changeType
        {
            get
            {
                if (_changeType == null)
                {
                    if (changeId == 0) changeId = 5;
                    _changeType = GameData.Instance.ScenarioCommonData.AttributeChangeTypes.Get(changeId);
                }
                return _changeType;
            }
            set
            {
                _changeType = value;
            }
        }

        /// <summary>
        /// 基础能力
        /// </summary>
        public int baseValue;

        /// <summary>
        /// 能力经验
        /// </summary>
        public int valueExp;

        /// <summary>
        /// 能力万分比
        /// </summary>
        public int valueFacter = 10000;

        /// <summary>
        /// 额外值
        /// </summary>
        public int extra_value;

        /// <summary>
        /// 能力值,计算出来的
        /// </summary>
        public int _value;

        int expAddValue;
        int ageAddValue;


        /// <summary>
        /// 最终值
        /// </summary>
        public int Value => _value + extra_value;

        /// <summary>
        /// 当前等级到下一次能力增长的进度（0~1）。
        /// 每 <c>AttributeExpLevelNeed</c> 点经验涨 1 点能力，取余即为本级进度；
        /// 已达 <c>MaxAttributeGet</c> 上限（或配置异常）时返回 1。
        /// </summary>
        public float ExpProgress
        {
            get
            {
                Scenario scenario = Scenario.Cur;
                if (scenario == null || scenario.Variables == null)
                    return 0f;

                int need = scenario.Variables.AttributeExpLevelNeed;
                if (need <= 0)
                    return 0f;

                int expMax = scenario.Variables.MaxAttributeGet * need;
                if (valueExp >= expMax)
                    return 1f;

                return (valueExp % need) / (float)need;
            }
        }

        public override string ToString()
        {
            return $"{baseValue},{changeType.Id},{valueExp},{valueFacter},{_value}";
        }

        public IAarryDataObject FromArray(int[] content)
        {
            int count = content.Length;
            if (count == 0) return this;
            if (count > 0) baseValue = content[0];

            if (count > 1) changeId = content[1];
            if (changeId == 0) changeId = 5;
            if (count > 2) valueExp = content[2];
            if (count > 3) valueFacter = content[3];
            if (count > 4) _value = content[4];

            return this;
        }

        public int[] ToArray()
        {
            return new int[] { baseValue, changeType.Id, valueExp, valueFacter, _value };
        }

        /// <summary>
        /// 按"不启用年龄加成"的口径重算派生值：保留能力经验带来的提升（<see cref="valueExp"/>），
        /// 仅把年龄项按 0 计。读档（<c>Person.OnScenarioPrepare</c>）在剧本关闭年龄 / 年龄能力加成时
        /// 走这里；旧实现直接令 <c>_value = baseValue</c>，会把培养、战斗、内政累计的属性经验加成
        /// 在重新读档后从当前值里抹掉，表现为"培养获得的属性加成读档后丢失"。
        /// </summary>
        public void UpdateNoAge()
        {
            Update(0, Scenario.Cur);
        }

        /// <summary>
        /// 按指定年龄重算派生值。
        /// <paramref name="age"/> &gt; 0 且剧本对象可用时同时计入经验项与年龄项；
        /// 否则只计入经验项（年龄项按 0），避免读档时丢失 <see cref="valueExp"/> 的贡献。
        /// </summary>
        /// <param name="age">武将年龄；&lt;= 0 表示不计年龄加成</param>
        /// <param name="scenario">剧本对象；为空时回退到 <see cref="Scenario.Cur"/></param>
        public void Update(int age, Scenario scenario)
        {
            if (scenario == null)
                scenario = Scenario.Cur;

            int need = scenario != null && scenario.Variables != null
                ? scenario.Variables.AttributeExpLevelNeed : 0;
            int maxGet = scenario != null && scenario.Variables != null
                ? scenario.Variables.MaxAttributeGet : 0;

            // 经验项：每 AttributeExpLevelNeed 点经验提升 1 点能力，封顶 MaxAttributeGet。
            // 配置缺失（剧本未就绪 / 门槛为 0）时按 0 计，避免除零，同时不引入不确定结果。
            expAddValue = need > 0
                ? System.Math.Min(maxGet, valueExp / need)
                : 0;

            if (age > 0 && scenario != null && scenario.Variables != null)
            {
                ageAddValue = changeType.GetAgeFactor(age) / 10000;
            }
            else
            {
                // 不计年龄时显式清零，防止启用/关闭切换后残留上一年龄段的加成
                ageAddValue = 0;
            }
            Update();
        }

        void UpdateExpValue(Scenario scenario)
        {
            expAddValue = Math.Min(scenario.Variables.MaxAttributeGet, (valueExp / scenario.Variables.AttributeExpLevelNeed));
            _value = baseValue + (expAddValue + ageAddValue) * valueFacter / 10000;
        }

        void UpdateAgeValue(int age, Scenario scenario)
        {
            Update(age, scenario);
        }

        void Update()
        {
            _value = baseValue + (expAddValue + ageAddValue) * valueFacter / 10000;
        }

        public void SetExp(int exp, Scenario scenario)
        {
            if (scenario == null) return;

            int expNeed = scenario.Variables.AttributeExpLevelNeed;
            if (expNeed <= 0) return;                                   // 防止数据配置为 0 时除零

            // 上限直接按经验实算：expAddValue 是缓存字段，只有 Update/UpdateExpValue 之后才有效，
            // 存档刚载入还没刷新时它可能是 0，用它做封顶判断会失效（经验能越过 MaxAttributeGet）。
            int expMax = scenario.Variables.MaxAttributeGet * expNeed;
            if (valueExp >= expMax) return;                             // 已到顶：保持原样（与旧行为一致）

            int next = Math.Min(exp, expMax);
            if (valueExp != next)
            {
                valueExp = next;
                UpdateExpValue(scenario);
            }
        }
        public void SetFacter(int facter)
        {
            if (facter != valueFacter)
            {
                valueFacter = facter;
                Update();
            }
        }
    }
}
