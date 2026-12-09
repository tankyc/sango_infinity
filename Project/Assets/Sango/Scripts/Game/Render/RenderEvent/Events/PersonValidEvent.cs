using Sango.Core;
using System.Collections.Generic;

namespace Sango.Render
{
    /// <summary>
    /// 武将登场事件 - 当未登场武将满足条件变为在野状态时触发
    /// 根据武将属性类型展示不同的传闻文本
    /// </summary>
    public class PersonValidEvent : RenderEventBase
    {
        /// <summary>
        /// 当前回合已经播报过登场传闻的州 Id 集合。
        ///
        /// <para>
        /// 【为什么需要】未登场武将每年按一定概率批量落地（Person.OnTurnStart 的 Invalid 分支），
        /// 同一回合常有十几名武将落在同一个州。若逐人弹一个需要点击关闭的对话框，
        /// 玩家要连点十几次才能继续回合。
        /// </para>
        /// <para>
        /// 【口径】仅按**当前回合**去重：同一州本回合只提示一次，换回合自动清空。
        /// 因此这是纯运行期状态，不进存档、不挂在 Scenario 上。
        /// 州为 null（剧本数据缺省份）时统一归到 key 0，文本显示"某地"。
        /// </para>
        /// </summary>
        static readonly HashSet<int> notifiedProvinceIds = new HashSet<int>();

        /// <summary>当前集合所属的回合序号（与 Scenario.TurnCount 比对，变化即清空）</summary>
        static int notifiedTurnCount = -1;

        /// <summary>
        /// 登记某个州并返回本回合是否需要弹出登场传闻（同州每回合仅一次）。
        /// </summary>
        /// <param name="scenario">当前剧本，用于取回合序号</param>
        /// <param name="province">登场武将所在的州，可为 null</param>
        /// <returns>true = 本回合该州首次提示；false = 本回合已提示过，跳过</returns>
        public static bool TryMarkNotifiedThisTurn(Scenario scenario, Province province)
        {
            int turnCount = scenario != null ? scenario.TurnCount : -1;

            // 换回合：清空上一回合的记录，重新开始计数
            if (turnCount != notifiedTurnCount)
            {
                notifiedTurnCount = turnCount;
                notifiedProvinceIds.Clear();
            }

            int key = province != null ? province.Id : 0;
            // HashSet.Add 首次加入返回 true，重复加入返回 false，天然就是"仅一次"语义
            return notifiedProvinceIds.Add(key);
        }

        /// <summary>
        /// 清空回合去重记录（读档 / 回主菜单时由 <see cref="RenderEvent.Reset"/> 调用）。
        ///
        /// <para>
        /// 【为什么必须清】新剧本的 <c>TurnCount</c> 又从 0 起算，若上一局恰好在第 0 回合
        /// 退出，残留的州 Id 会让新局同一回合的登场传闻被误判成"已提示过"而静默。
        /// </para>
        /// </summary>
        public static void ResetNotifiedCache()
        {
            notifiedProvinceIds.Clear();
            notifiedTurnCount = -1;
        }

        /// <summary>武将所在州</summary>
        public Province province;

        /// <summary>目标武将</summary>
        public Person person;

        /// <summary>
        /// 武将属性类型枚举 - 根据五维属性判断武将的定位
        /// </summary>
        private enum PersonType
        {
            /// <summary>武力最高 - 武力突出且为五项中最高</summary>
            武力最高,
            /// <summary>麒麟儿 - 五项全能,文武兼备的奇才</summary>
            麒麟儿,
            /// <summary>智力最高 - 智力拔群且为五项中最高</summary>
            智力最高,
            /// <summary>统率最高 - 统率卓越且为五项中最高</summary>
            统率最高,
            /// <summary>政治型 - 政治能力突出且为五项中最高</summary>
            政治型,
            /// <summary>智力型 - 智力较高且为五项中最高,但未达顶尖水平</summary>
            智力型,
            /// <summary>一般 - 各项属性较为平均,无突出特长</summary>
            一般
        }

        public override void Enter(Scenario scenario)
        {
            IsDone = false;

            // 根据属性获取武将类型,匹配不同传闻
            PersonType type = ClassifyPerson(person);
            string rumorText = GetRumorText(type);

            GameDialog.Instance.Open(GameDialog.DialogStyle.ClickSay, rumorText,
            () =>
            {
                IsDone = true;
            });
        }

        /// <summary>
        /// 根据武将五维属性判断其类型
        /// 判断优先级: 麒麟儿 > 武力最高 > 统率最高 > 智力最高 > 政治型 > 智力型 > 一般
        /// </summary>
        /// <param name="p">待分类的武将</param>
        /// <returns>武将属性类型</returns>
        private PersonType ClassifyPerson(Person p)
        {
            int cmd = p.Command;
            int str = p.Strength;
            int intel = p.Intelligence;
            int pol = p.Politics;
            int gla = p.Glamour;

            // 计算五项属性中的最高值
            int maxAttr = System.Math.Max(cmd,
                System.Math.Max(str,
                System.Math.Max(intel,
                System.Math.Max(pol, gla))));

            // 麒麟儿: 五项属性均在80以上,文武双全的稀世奇才
            if (cmd >= 80 && str >= 80 && intel >= 80 && pol >= 80 && gla >= 80)
                return PersonType.麒麟儿;

            // 武力最高: 武力 >= 90 且为五项中最高,万夫不当的猛将
            if (str >= 90 && str == maxAttr)
                return PersonType.武力最高;

            // 统率最高: 统率 >= 90 且为五项中最高,精通兵法的统帅
            if (cmd >= 90 && cmd == maxAttr)
                return PersonType.统率最高;

            // 智力最高: 智力 >= 90 且为五项中最高,神机妙算的奇才
            if (intel >= 90 && intel == maxAttr)
                return PersonType.智力最高;

            // 政治型: 政治 >= 80 且为五项中最高,精通政务的能臣
            if (pol >= 80 && pol == maxAttr)
                return PersonType.政治型;

            // 智力型: 智力 >= 80 且为五项中最高,足智多谋的策士
            if (intel >= 80 && intel == maxAttr)
                return PersonType.智力型;

            // 一般: 各项属性平均,无突出特长
            return PersonType.一般;
        }

        /// <summary>
        /// 根据武将类型获取对应的传闻文本
        /// </summary>
        /// <param name="type">武将属性类型</param>
        /// <returns>传闻描述文本</returns>
        private string GetRumorText(PersonType type)
        {
            string provinceName = province != null ? province.ColorName : "某地";

            switch (type)
            {
                case PersonType.武力最高:
                    return $"据传闻，在{provinceName}出现了一名豪杰。"
                         + "此人拥有万夫不当之勇，力量无人能及，堪称当代无双的猛将。";

                case PersonType.麒麟儿:
                    return $"据传闻，在{provinceName}出现了一名稀世奇才。"
                         + "精通文武两道，无论是统兵作战还是治国安邦，皆有过人之能，"
                         + "世人称之为麒麟儿。";

                case PersonType.智力最高:
                    return $"据传闻，在{provinceName}出现了一名奇才。"
                         + "此人神机妙算，运筹帷幄之中，决胜千里之外，"
                         + "其智谋堪比古之名军师。";

                case PersonType.统率最高:
                    return $"据传闻，在{provinceName}出现了一名帅才。"
                         + "精通兵法韬略，治军严明，善于调兵遣将，"
                         + "是一位不可多得的统军大将。";

                case PersonType.政治型:
                    return $"据传闻，在{provinceName}出现了一名能臣。"
                         + "精通政务，长于治国安民，善于经营之道，"
                         + "是一位可堪大任的政治人才。";

                case PersonType.智力型:
                    return $"据传闻，在{provinceName}出现了一名策士。"
                         + "此人足智多谋，善于出谋划策，"
                         + "常能于危急之际想出破敌之策。";

                case PersonType.一般:
                default:
                    return $"据传闻，在{provinceName}出现了一名有才能的人。"
                         + "据说其具有不俗的能力，值得关注。";
            }
        }
    }
}
