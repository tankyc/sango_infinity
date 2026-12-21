using Sango.Core.Player;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Sango.Core
{
    public enum PersonSortTileType : int
    {
        Name = 0,

    }

    public enum PersonSortGroupType : int
    {
        //自定义,功能独有
        Custom = 0,
        //所属
        Belong,
        //能力
        Attribute,
        //特技
        Feature,
        //适应
        Ability,
        //任务
        Mission,
        //个人
        Personal,
        //血缘
        Consanguinity,

        Max
    }

    public class PersonSortFunction : Singleton<PersonSortFunction>
    {
        public delegate string PersonValueStrGet(Person person);
        public delegate int PersonValueGet(Person person);
        public delegate int PersonSortFunc(Person person1, Person person2);

        /// <summary>
        /// 判断武将是否允许修改该属性的委托（编辑前拦截，如君主身份不可修改）
        /// </summary>
        /// <param name="person">目标武将</param>
        /// <returns>是否允许修改</returns>
        public delegate bool PersonCanSetCall(Person person);

        /// <summary>
        /// 获取Person对象属性值的object类型代理
        /// </summary>
        /// <param name="person">武将对象</param>
        /// <returns>属性值</returns>
        public delegate object PersonValueObjGet(Person person);

        /// <summary>
        /// 设置Person对象属性值的代理
        /// </summary>
        /// <param name="person">武将对象</param>
        /// <param name="value">新的属性值</param>
        public delegate void PersonValueObjSet(Person person, object value);

        /// <summary>
        /// 【动态特技组标记】
        ///
        /// 放在列定义里代表"这里是一组特技列"，本身不显示任何内容；
        /// 真正的列由 <see cref="ExpandFeatureGroups"/> 在构建表格时展开成
        /// "特技1 … 特技N"，列数 N 取剧本参数 maxActiveFeatureCount
        /// （见 <see cref="GetFeatureColumnCount"/>）。
        ///
        /// 【为什么用标记而不是直接给 N 列】
        /// 列清单在十几处静态初始化器里（出征 / 运输 / 移动 / 褒赏 / 赐物 / 召唤 / 建筑工作…）
        /// 以 `PersonSortFunction.SortByFeatureList` 单个元素的形式出现。用标记可以让这些
        /// 调用点零改动，同时把"到底几列"这件随剧本变化的事收敛到一处展开逻辑，
        /// 避免每处各写一段循环、日后漏改。
        ///
        /// 【编辑能力】标记上保留"整体替换特技列表"的编辑信息（editType / dataSetType /
        /// valueObjGet / valueObjSet），展开时赋给第 1 列 —— 编辑器里点第一个特技格
        /// 仍然能编辑整份特技列表。
        /// </summary>
        public class FeatureGroupTitle : ObjectSortTitle
        {
            public PersonValueObjGet valueObjGet;
            public PersonValueObjSet valueObjSet;

            public FeatureGroupTitle()
            {
                name = "特技";
                // 【列宽】支持 5 个中文字（5 × 1.05 = 5.25 字符宽 / 131 px）。
                // 本类只是展开用的组标记、本身不绘制内容，宽度仅用于与展开后的
                // "特技N" 列保持同一口径，避免将来有界面直接拿它算列宽时又回到 3.6。
                width = 5f * ScenarioVariables.NameWidthPerChar;
                alignment = (int)TextAnchor.MiddleLeft;
                editType = DataEditType.FeatureListId;
                dataSetType = DataSetType.Feature;
            }

            public override object GetValue(SangoObject obj)
            {
                return valueObjGet?.Invoke((Person)obj);
            }

            public override void SetValue(SangoObject obj, object value)
            {
                valueObjSet?.Invoke((Person)obj, value);
            }

            /// <summary>标记本身不显示内容（展开后才有真实列）</summary>
            public override string GetValueStr(SangoObject obj)
            {
                return string.Empty;
            }

            /// <summary>标记本身不参与排序（展开后才有真实列）</summary>
            public override int Sort(SangoObject a, SangoObject b)
            {
                return 0;
            }
        }

        public class SortTitle : ObjectSortTitle
        {
            public PersonValueStrGet valueStrGetCall;
            public PersonSortFunc valueSortFunc;
            public PersonValueObjGet valueObjGet;
            public PersonValueObjSet valueObjSet;

            /// <summary>
            /// 是否允许修改该武将属性的委托（为空表示默认允许）
            /// </summary>
            public PersonCanSetCall canSetCall;

            public override object GetValue(SangoObject obj)
            {
                return valueObjGet?.Invoke((Person)obj);
            }

            public override void SetValue(SangoObject obj, object value)
            {
                valueObjSet?.Invoke((Person)obj, value);
            }

            public override string GetValueStr(SangoObject obj)
            {
                return valueStrGetCall.Invoke((Person)obj);
            }

            public override int Sort(SangoObject a, SangoObject b)
            {
                return valueSortFunc.Invoke((Person)a, (Person)b);
            }

            /// <summary>
            /// 是否允许修改目标武将的该属性（君主身份等特殊属性不可修改）
            /// </summary>
            /// <param name="obj">目标对象</param>
            /// <returns>是否允许修改</returns>
            public override bool CanSetValue(SangoObject obj)
            {
                Person person = obj as Person;
                if (person == null)
                {
                    return base.CanSetValue(obj);
                }
                if (canSetCall != null)
                {
                    return canSetCall(person);
                }
                return true;
            }

            public SortTitle Copy()
            {
                return new SortTitle
                {
                    name = name,
                    alignment = alignment,
                    width = width,
                    isNameColumn = isNameColumn,
                    nameExtraChars = nameExtraChars,
                    valueStrGetCall = valueStrGetCall,
                    valueSortFunc = valueSortFunc,
                    valueObjGet = valueObjGet,
                    valueObjSet = valueObjSet,
                    canSetCall = canSetCall,
                    editType = editType,
                    dataSetType = dataSetType,
                    minValue = minValue,
                    maxValue = maxValue,
                    customData = customData,
                };
            }
        }

        /// <summary>
        /// 从通用object值中收集目标类型的对象列表
        /// 兼容List&lt;T&gt;/SangoObjectList&lt;T&gt;/单个对象/null等输入，并自动去重
        /// </summary>
        /// <typeparam name="T">对象类型</typeparam>
        /// <param name="value">通用值</param>
        /// <returns>收集到的对象列表</returns>
        private static List<T> CollectObjectList<T>(object value) where T : SangoObject, new()
        {
            return CollectObjectList<T>(value, null);
        }

        /// <summary>
        /// 从通用object值中收集目标类型的对象列表
        /// 兼容List&lt;T&gt;/SangoObjectList&lt;T&gt;/单个对象/Id数组/null等输入，并自动去重；
        /// 传入数据集时，Id集合（如int[]）会按Id从数据集中还原为对象
        /// </summary>
        /// <typeparam name="T">对象类型</typeparam>
        /// <param name="value">通用值</param>
        /// <param name="dataSet">用于Id还原的数据集，可为空</param>
        /// <returns>收集到的对象列表</returns>
        private static List<T> CollectObjectList<T>(object value, Database<T> dataSet) where T : SangoObject, new()
        {
            List<T> list = new List<T>();
            if (value is T)
            {
                list.Add((T)value);
                return list;
            }
            if (value is System.Collections.IEnumerable enumerable)
            {
                foreach (object item in enumerable)
                {
                    if (item is T typed)
                    {
                        if (!list.Contains(typed))
                        {
                            list.Add(typed);
                        }
                    }
                    else if (item is int id && dataSet != null)
                    {
                        // Id集合：按Id从数据集中还原对象（如 FeatureListId 的 int[] 形态）
                        T obj = dataSet.Find(id);
                        if (obj != null && !list.Contains(obj))
                        {
                            list.Add(obj);
                        }
                    }
                }
            }
            return list;
        }

        /// <summary>
        /// 判断传入值是否为空集合（用于区分“用户清空”与“类型转换失败”）
        /// </summary>
        /// <param name="value">传入值</param>
        /// <returns>是否为空集合（非集合类型一律返回false）</returns>
        private static bool IsEmptyEnumerable(object value)
        {
            if (value is string)
            {
                return false;
            }
            if (value is System.Collections.IEnumerable enumerable)
            {
                System.Collections.IEnumerator it = enumerable.GetEnumerator();
                return !it.MoveNext();
            }
            return false;
        }

        /// <summary>
        /// 设置武将的特技列表（特殊数据修改接口：整体替换特技集合）
        /// </summary>
        /// <param name="person">目标武将</param>
        /// <param name="value">新的特技列表</param>
        public static void SetPersonFeatureList(Person person, object value)
        {
            if (person == null) return;
            // 传入数据集以支持从Id数组还原特技
            Scenario scenario = Scenario.Cur;
            List<Feature> newList = CollectObjectList<Feature>(value, scenario != null ? scenario.CommonData.Features : null);
            // 防御：传入值非空却收集不到任何特技，说明传入值类型不匹配，保留原数据避免误清空
            // （注意：这个 return 必须放在创建列表之前 —— 旧实现在这之前就 new 了空表，
            //   类型不匹配时会白白给原本无特技的武将挂上一个空 SangoObjectList）
            if (newList.Count == 0 && value != null && !IsEmptyEnumerable(value))
            {
                Sango.Log.Error("设置武将:" + person.Name + " 的特技失败:传入值类型 " + value.GetType().Name + " 无法转换为特技列表,已保留原数据");
                return;
            }

            // 【整体替换为空 → 回落到 null】无特技武将不持有 FeatureList（见 Person.OnScenarioPrepare 注释）
            if (newList.Count == 0)
            {
                person.FeatureList = null;
                person.FeatureListId = null;
            }
            else
            {
                // 确实要写入时才惰性建表
                person.EnsureFeatureList();
                person.FeatureList.Clear();
                for (int i = 0; i < newList.Count; i++)
                {
                    if (newList[i] != null)
                    {
                        person.FeatureList.Add(newList[i]);
                    }
                }
                person.FeatureListId = person.FeatureList?.ToArray() ?? null;
            }
            person.InitPersonActions();
        }

        /// <summary>
        /// 设置武将的配偶列表（特殊数据修改接口）
        /// 1.先解除目标武将与其原配偶的双向登记关系；
        /// 2.再与每个新配偶建立双向登记关系；
        /// 3.维持唯一约束：一个武将只能被一个其他武将登记为配偶（已在他人配偶中的武将只能归属一个“A”）
        /// </summary>
        /// <param name="person">目标武将（A）</param>
        /// <param name="value">新的配偶列表（B集合）</param>
        public static void SetPersonSpouseList(Person person, object value)
        {
            if (person == null) return;
            // 传入数据集以支持从Id数组还原武将
            Scenario scenario = Scenario.Cur;
            List<Person> newList = CollectObjectList<Person>(value, scenario != null ? scenario.personSet : null);
            if (person.SpouseList == null)
            {
                Sango.Log.Warning("武将:" + person.Name + " 的配偶列表尚未初始化,无法修改");
                return;
            }
            // 防御：传入值非空却收集不到任何配偶，说明传入值类型不匹配，保留原数据避免误清空
            if (newList.Count == 0 && value != null && !IsEmptyEnumerable(value))
            {
                Sango.Log.Error("设置武将:" + person.Name + " 的配偶失败:传入值类型 " + value.GetType().Name + " 无法转换为武将列表,已保留原数据");
                return;
            }

            // 1.解除旧关系：移除未保留的旧配偶，同时解除对方列表中对自己的登记
            List<Person> oldList = new List<Person>();
            foreach (Person old in person.SpouseList)
            {
                if (old != null) oldList.Add(old);
            }
            person.SpouseList.Clear();
            for (int i = 0; i < oldList.Count; i++)
            {
                Person oldSpouse = oldList[i];
                if (newList.Contains(oldSpouse)) continue;
                if (oldSpouse.SpouseList != null && oldSpouse.SpouseList.Contains(person))
                {
                    oldSpouse.SpouseList.Remove(person);
                }
            }

            // 2.建立新关系：把配偶登记进目标武将列表，并让每个配偶只归属于目标武将一人
            for (int i = 0; i < newList.Count; i++)
            {
                Person spouse = newList[i];
                if (spouse == null || spouse == person) continue;
                if (!person.SpouseList.Contains(spouse))
                {
                    person.SpouseList.Add(spouse);
                }
                if (spouse.SpouseList == null) continue;
                // 解除配偶与其原有配偶的双向登记，确保其只对应一个“A”
                List<Person> otherSpouses = new List<Person>();
                foreach (Person other in spouse.SpouseList)
                {
                    if (other != null && other != person) otherSpouses.Add(other);
                }
                for (int j = 0; j < otherSpouses.Count; j++)
                {
                    Person other = otherSpouses[j];
                    spouse.SpouseList.Remove(other);
                    if (other.SpouseList != null && other.SpouseList.Contains(spouse))
                    {
                        other.SpouseList.Remove(spouse);
                    }
                }
                if (!spouse.SpouseList.Contains(person))
                {
                    spouse.SpouseList.Add(person);
                }
            }
        }

        public void GetSortTitleGroup(PersonSortGroupType personSortTileGroupType, List<ObjectSortTitle> titleList)
        {
            switch (personSortTileGroupType)
            {
                case PersonSortGroupType.Belong:
                    {
                        titleList.Add(SortByName);
                        titleList.Add(SortByBelongForce);
                        titleList.Add(SortByBelongCorps);
                        titleList.Add(SortByBelongCity);
                        titleList.Add(SortByCurrentCity);
                        titleList.Add(SortByState);
                        titleList.Add(SortByIsCityLeader);
                        titleList.Add(SortByLoyalty);
                        titleList.Add(SortByMerit);
                        break;
                    }
                case PersonSortGroupType.Attribute:
                    {
                        titleList.Add(SortByName);
                        titleList.Add(SortByState);
                        titleList.Add(SortByCommand);
                        titleList.Add(SortByStrength);
                        titleList.Add(SortByIntelligence);
                        titleList.Add(SortByPolitics);
                        titleList.Add(SortByGlamour);
                        titleList.Add(SortByStamina);
                        titleList.Add(SortByInjury);
                        titleList.Add(SortByEquippedWeapon);
                        titleList.Add(SortByEquippedArmor);
                        titleList.Add(SortByEquippedHorse);
                        titleList.Add(SortByEquippedTreasure);
                        break;
                    }
                case PersonSortGroupType.Feature:
                    {
                        titleList.Add(SortByName);
                        // 【动态特技组】这里只放组标记，真正的 N 列由本方法末尾统一展开
                        // （见 ExpandFeatureGroups），与出征/运输/褒赏等界面走同一条逻辑。
                        titleList.Add(SortByFeatureList);
                        // 说明列不在这里单独添加：展开特技组时会统一补齐"说明1 … 说明N"
                        // （见 ExpandFeatureGroups → CreateFeatureDescColumn），
                        // 这里再放一列 SortByFeatureDesc 会变成重复的整段说明。
                        break;
                    }
                case PersonSortGroupType.Ability:
                    {
                        titleList.Add(SortByName);
                        titleList.Add(SortBySpearLv);
                        titleList.Add(SortByHalberdLv);
                        titleList.Add(SortByCrossbowLv);
                        titleList.Add(SortByRideLv);
                        titleList.Add(SortByMachineLv);
                        titleList.Add(SortByWaterLv);
                        //                        titleList.Add(SortByFeatureList);//删
                        break;
                    }
                case PersonSortGroupType.Mission:
                    {
                        titleList.Add(SortByName);
                        titleList.Add(SortByMissionType);
                        titleList.Add(SortByMissionTarget);
                        // 剩余天数：在途武将能看到还要走多久（原版有 order_timer，这里按图距现算）
                        titleList.Add(SortByRemainDays);
                        //                        titleList.Add(GetSortByDistanceDay);
                        titleList.Add(SortByAction);
                        break;
                    }
                case PersonSortGroupType.Personal:
                    {
                        titleList.Add(SortByName);
                        titleList.Add(SortByOfficial);
                        titleList.Add(SortByTroopsLimit);
                        titleList.Add(SortByCost);
                        titleList.Add(SortByPersonality);
                        titleList.Add(SortByAge);
                        titleList.Add(SortBySex);
                        break;
                    }
                case PersonSortGroupType.Consanguinity:
                    {
                        titleList.Add(SortByName);
                        titleList.Add(SortByFather);
                        titleList.Add(SortByMother);
                        titleList.Add(SortByBrother);
                        titleList.Add(SortBySpouse);
                        break;
                    }
            }

            // 【动态特技组展开】分组里放的是组标记（SortByFeatureList），
            // 这里统一替换成实际的 N 列，保证"特技"分组与直接传列清单的界面列数一致。
            List<ObjectSortTitle> expanded = ExpandFeatureGroups(titleList);
            if (!ReferenceEquals(expanded, titleList))
            {
                titleList.Clear();
                titleList.AddRange(expanded);
            }
        }

        public string GetSortTitleGroupName(PersonSortGroupType personSortTileGroupType)
        {
            switch (personSortTileGroupType)
            {
                case PersonSortGroupType.Belong: return "所属";
                case PersonSortGroupType.Attribute: return "能力";
                case PersonSortGroupType.Feature: return "特技";
                case PersonSortGroupType.Ability: return "适应";
                case PersonSortGroupType.Mission: return "任务";
                case PersonSortGroupType.Personal: return "个人";
                case PersonSortGroupType.Consanguinity: return "血缘";
            }

            return "";
        }
        public static SortTitle SortById = new SortTitle()
        {
            name = "编号",
            width = 2.5f,
            valueStrGetCall = x => x.Id.ToString(),
            valueSortFunc = (a, b) => a.Id.CompareTo(b.Id),
            valueObjGet = x => x.Id,
            valueObjSet = (x, v) => x.Id = (int)v,
        };

        public static SortTitle SortByName = new SortTitle()
        {
            isNameColumn = true,        // 名字列：宽度按剧本参数"名字最大支持字数"计算(1.05×字数)
            name = "武将",
            width = 4.20f,
            // Name 是 SangoObject 的可空属性：剧本里存在未命名/占位武将（Name 为 null）时，
            // 旧写法 a.Name.CompareTo(b.Name) 会在排序比较器里抛 NullReferenceException，
            // 而 List.Sort 会把它包装成 InvalidOperationException 中断整个 UI
            //（实战崩栈：PersonSortFunction.SortByName ← UIPersonCreateDetail.OpenCompatibilityPersonSelect）。
            valueStrGetCall = x => x.Name ?? string.Empty,
            valueSortFunc = (a, b) => string.CompareOrdinal(a?.Name, b?.Name),
            valueObjGet = x => x.Name,
            valueObjSet = null// (x, v) => x.Name = (string)v,
            //editType = DataEditType.Text,
        };

        public static SortTitle SortByTroopsLimit = new SortTitle()
        {
            name = "指挥",
            width = 2.80f,
            valueStrGetCall = x => x.TroopsLimit.ToString(),
            valueSortFunc = (a, b) => a.TroopsLimit.CompareTo(b.TroopsLimit),
            valueObjGet = x => x.TroopsLimit,
            valueObjSet = null,
        };

        public static SortTitle SortByCommand = new SortTitle()
        {
            name = "统率",
            width = 2.00f,
            valueStrGetCall = x => ObjectSortTitle.GetAttributeColorText(x.Command),
            valueSortFunc = (a, b) => a.Command.CompareTo(b.Command),
            valueObjGet = x => x.Command,
            valueObjSet = null,
        };

        public static SortTitle SortByStrength = new SortTitle()
        {
            name = "武力",
            width = 2.00f,
            valueStrGetCall = x => ObjectSortTitle.GetAttributeColorText(x.Strength),
            valueSortFunc = (a, b) => a.Strength.CompareTo(b.Strength),
            valueObjGet = x => x.Strength,
            valueObjSet = null,
        };

        public static SortTitle SortByIntelligence = new SortTitle()
        {
            name = "智力",
            width = 2.00f,
            valueStrGetCall = x => ObjectSortTitle.GetAttributeColorText(x.Intelligence),
            valueSortFunc = (a, b) => -a.Intelligence.CompareTo(b.Intelligence),
            valueObjGet = x => x.Intelligence,
            valueObjSet = null,
        };

        public static SortTitle SortByPolitics = new SortTitle()
        {
            name = "政治",
            width = 2.00f,
            valueStrGetCall = x => ObjectSortTitle.GetAttributeColorText(x.Politics),
            valueSortFunc = (a, b) => b.Politics.CompareTo(a.Politics),
            valueObjGet = x => x.Politics,
            valueObjSet = null,
        };

        public static SortTitle SortByGlamour = new SortTitle()
        {
            name = "魅力",
            width = 2.00f,
            valueStrGetCall = x => ObjectSortTitle.GetAttributeColorText(x.Glamour),
            valueSortFunc = (a, b) => a.Glamour.CompareTo(b.Glamour),
            valueObjGet = x => x.Glamour,
            valueObjSet = null,
        };

        public static SortTitle SortByBaseCommand = new SortTitle()
        {
            name = "统率",
            width = 2.00f,
            valueStrGetCall = x => ObjectSortTitle.GetAttributeColorText(x.command.baseValue),
            valueSortFunc = (a, b) => a.command.baseValue.CompareTo(b.command.baseValue),
            valueObjGet = x => x.command.baseValue,
            valueObjSet = (x, v) =>
            {
                x.command.baseValue = (int)v;
                x.command.UpdateNoAge();
            },
            editType = DataEditType.IntCalculator,
            minValue = 1,
            maxValue = 100,
        };

        public static SortTitle SortByBaseStrength = new SortTitle()
        {
            name = "武力",
            width = 2.00f,
            valueStrGetCall = x => ObjectSortTitle.GetAttributeColorText(x.strength.baseValue),
            valueSortFunc = (a, b) => a.strength.baseValue.CompareTo(b.strength.baseValue),
            valueObjGet = x => x.strength.baseValue,
            valueObjSet = (x, v) =>
            {
                x.strength.baseValue = (int)v;
                x.strength.UpdateNoAge();
            },
            editType = DataEditType.IntCalculator,
            minValue = 1,
            maxValue = 100,
        };

        public static SortTitle SortByBaseIntelligence = new SortTitle()
        {
            name = "智力",
            width = 2.00f,
            valueStrGetCall = x => ObjectSortTitle.GetAttributeColorText(x.intelligence.baseValue),
            valueSortFunc = (a, b) => -a.intelligence.baseValue.CompareTo(b.intelligence.baseValue),
            valueObjGet = x => x.intelligence.baseValue,
            valueObjSet = (x, v) =>
            {
                x.intelligence.baseValue = (int)v;
                x.intelligence.UpdateNoAge();
            },
            editType = DataEditType.IntCalculator,
            minValue = 1,
            maxValue = 100,
        };

        public static SortTitle SortByBasePolitics = new SortTitle()
        {
            name = "政治",
            width = 2.00f,
            valueStrGetCall = x => ObjectSortTitle.GetAttributeColorText(x.politics.baseValue),
            valueSortFunc = (a, b) => b.politics.baseValue.CompareTo(a.politics.baseValue),
            valueObjGet = x => x.politics.baseValue,
            valueObjSet = (x, v) =>
            {
                x.politics.baseValue = (int)v;
                x.politics.UpdateNoAge();
            },
            editType = DataEditType.IntCalculator,
            minValue = 1,
            maxValue = 100,

        };

        public static SortTitle SortByBaseGlamour = new SortTitle()
        {
            name = "魅力",
            width = 2.00f,
            valueStrGetCall = x => ObjectSortTitle.GetAttributeColorText(x.glamour.baseValue),
            valueSortFunc = (a, b) => a.glamour.baseValue.CompareTo(b.glamour.baseValue),
            valueObjGet = x => x.glamour.baseValue,
            valueObjSet = (x, v) =>
            {
                x.glamour.baseValue = (int)v;
                x.glamour.UpdateNoAge();
            },
            editType = DataEditType.IntCalculator,
            minValue = 1,
            maxValue = 100,
        };


        public static SortTitle SortByCommandChangeType = new SortTitle()
        {
            name = "成长",
            width = 3.00f,
            valueStrGetCall = x => x.command.changeType.ToString(),
            valueSortFunc = (a, b) => a.command.changeType.Id.CompareTo(b.command.changeType.Id),
            valueObjGet = x => x.command.changeType,
            valueObjSet = (x, v) => x.command.changeType = (AttributeChangeType)v,
            editType = DataEditType.IntDropdown,
            dataSetType = DataSetType.AttributeChangeType
        };

        public static SortTitle SortByStrengthChangeType = new SortTitle()
        {
            name = "成长",
            width = 3.00f,
            valueStrGetCall = x => x.strength.changeType.ToString(),
            valueSortFunc = (a, b) => a.strength.changeType.Id.CompareTo(b.strength.changeType.Id),
            valueObjGet = x => x.strength.changeType,
            valueObjSet = (x, v) => x.strength.changeType = (AttributeChangeType)v,
            editType = DataEditType.IntDropdown,
            dataSetType = DataSetType.AttributeChangeType
        };

        public static SortTitle SortByIntelligenceChangeType = new SortTitle()
        {
            name = "成长",
            width = 3.00f,
            valueStrGetCall = x => x.intelligence.changeType.ToString(),
            valueSortFunc = (a, b) => a.intelligence.changeType.Id.CompareTo(b.intelligence.changeType.Id),
            valueObjGet = x => x.strength.changeType,
            valueObjSet = (x, v) => x.strength.changeType = (AttributeChangeType)v,
            editType = DataEditType.IntDropdown,
            dataSetType = DataSetType.AttributeChangeType
        };

        public static SortTitle SortByPoliticsChangeType = new SortTitle()
        {
            name = "成长",
            width = 3.00f,
            valueStrGetCall = x => x.politics.changeType.ToString(),
            valueSortFunc = (a, b) => a.politics.changeType.Id.CompareTo(b.politics.changeType.Id),
            valueObjGet = x => x.politics.changeType,
            valueObjSet = (x, v) => x.politics.changeType = (AttributeChangeType)v,
            editType = DataEditType.IntDropdown,
            dataSetType = DataSetType.AttributeChangeType

        };

        public static SortTitle SortByGlamourChangeType = new SortTitle()
        {
            name = "成长",
            width = 3.00f,
            valueStrGetCall = x => x.glamour.changeType.ToString(),
            valueSortFunc = (a, b) => a.glamour.changeType.Id.CompareTo(b.glamour.changeType.Id),
            valueObjGet = x => x.glamour.changeType,
            valueObjSet = (x, v) => x.glamour.changeType = (AttributeChangeType)v,
            editType = DataEditType.IntDropdown,
            dataSetType = DataSetType.AttributeChangeType
        };

        public static SortTitle SortByMilitaryAbility = new SortTitle()
        {
            name = "军事",
            width = 2.00f,
            valueStrGetCall = x => x.MilitaryAbility.ToString(),
            valueSortFunc = (a, b) => a.MilitaryAbility.CompareTo(b.MilitaryAbility),
            valueObjGet = x => x.MilitaryAbility,
            valueObjSet = null,
        };

        public static SortTitle SortByBaseCommerceAbility = new SortTitle()
        {
            name = "商业",
            width = 2.00f,
            valueStrGetCall = x => x.BaseCommerceAbility.ToString(),
            valueSortFunc = (a, b) => a.BaseCommerceAbility.CompareTo(b.BaseCommerceAbility),
            valueObjGet = x => x.BaseCommerceAbility,
            valueObjSet = null,
        };

        public static SortTitle SortByBaseSecurityAbility = new SortTitle()
        {
            name = "治安",
            width = 2.00f,
            valueStrGetCall = x => x.BaseSecurityAbility.ToString(),
            valueSortFunc = (a, b) => a.BaseSecurityAbility.CompareTo(b.BaseSecurityAbility),
            valueObjGet = x => x.BaseSecurityAbility,
            valueObjSet = null,
        };

        public static SortTitle SortByBaseTrainTroopAbility = new SortTitle()
        {
            name = "训练",
            width = 2.00f,
            valueStrGetCall = x => x.BaseTrainTroopAbility.ToString(),
            valueSortFunc = (a, b) => a.BaseTrainTroopAbility.CompareTo(b.BaseTrainTroopAbility),
            valueObjGet = x => x.BaseTrainTroopAbility,
            valueObjSet = null,
        };

        public static SortTitle SortByBaseAgricultureAbility = new SortTitle()
        {
            name = "农业",
            width = 2.00f,
            valueStrGetCall = x => x.BaseAgricultureAbility.ToString(),
            valueSortFunc = (a, b) => a.BaseAgricultureAbility.CompareTo(b.BaseAgricultureAbility),
            valueObjGet = x => x.BaseAgricultureAbility,
            valueObjSet = null,
        };

        public static SortTitle SortByBaseBuildAbility = new SortTitle()
        {
            name = "建设",
            width = 2.00f,
            valueStrGetCall = x => x.BaseBuildAbility.ToString(),
            valueSortFunc = (a, b) => a.BaseBuildAbility.CompareTo(b.BaseBuildAbility),
            valueObjGet = x => x.BaseBuildAbility,
            valueObjSet = null,
        };

        public static SortTitle SortByBaseCreativeAbility = new SortTitle()
        {
            name = "生产",
            width = 2.00f,
            valueStrGetCall = x => x.BaseCreativeAbility.ToString(),
            valueSortFunc = (a, b) => a.BaseCreativeAbility.CompareTo(b.BaseCreativeAbility),
            valueObjGet = x => x.BaseCreativeAbility,
            valueObjSet = null,
        };

        public static SortTitle SortByBaseSearchingAbility = new SortTitle()
        {
            name = "搜寻",
            width = 2.00f,
            valueStrGetCall = x => x.BaseSearchingAbility.ToString(),
            valueSortFunc = (a, b) => a.BaseSearchingAbility.CompareTo(b.BaseSearchingAbility),
            valueObjGet = x => x.BaseSearchingAbility,
            valueObjSet = null,
        };

        public static SortTitle SortByBaseRecruitmentAbility = new SortTitle()
        {
            name = "招募",
            width = 2.00f,
            valueStrGetCall = x => x.BaseRecruitmentAbility.ToString(),
            valueSortFunc = (a, b) => a.BaseRecruitmentAbility.CompareTo(b.BaseRecruitmentAbility),
            valueObjGet = x => x.BaseRecruitmentAbility,
            valueObjSet = null,
        };

        public static SortTitle SortBySpearLv = new SortTitle()
        {
            name = "枪兵",
            width = 2.00f,
            valueStrGetCall = x => ObjectSortTitle.GetAbilityColorText(Scenario.Cur.Variables.GetAbilityName(x.SpearLv), x.SpearLv),
            valueSortFunc = (a, b) => a.SpearLv.CompareTo(b.SpearLv),
            valueObjGet = x => x.SpearLv,
            valueObjSet = null,
        };

        public static SortTitle SortByHalberdLv = new SortTitle()
        {
            name = "戟兵",
            width = 2.00f,
            valueStrGetCall = x => ObjectSortTitle.GetAbilityColorText(Scenario.Cur.Variables.GetAbilityName(x.HalberdLv), x.HalberdLv),
            valueSortFunc = (a, b) => a.HalberdLv.CompareTo(b.HalberdLv),
            valueObjGet = x => x.HalberdLv,
            valueObjSet = null,
        };

        public static SortTitle SortByCrossbowLv = new SortTitle()
        {
            name = "弓兵",
            width = 2.00f,
            valueStrGetCall = x => ObjectSortTitle.GetAbilityColorText(Scenario.Cur.Variables.GetAbilityName(x.CrossbowLv), x.CrossbowLv),
            valueSortFunc = (a, b) => a.CrossbowLv.CompareTo(b.CrossbowLv),
            valueObjGet = x => x.CrossbowLv,
            valueObjSet = null,
        };

        public static SortTitle SortByRideLv = new SortTitle()
        {
            name = "骑兵",
            width = 2.00f,
            valueStrGetCall = x => ObjectSortTitle.GetAbilityColorText(Scenario.Cur.Variables.GetAbilityName(x.RideLv), x.RideLv),
            valueSortFunc = (a, b) => a.RideLv.CompareTo(b.RideLv),
            valueObjGet = x => x.RideLv,
            valueObjSet = null,
        };

        public static SortTitle SortByWaterLv = new SortTitle()
        {
            name = "水军",
            width = 2.00f,
            valueStrGetCall = x => ObjectSortTitle.GetAbilityColorText(Scenario.Cur.Variables.GetAbilityName(x.WaterLv), x.WaterLv),
            valueSortFunc = (a, b) => a.WaterLv.CompareTo(b.WaterLv),
            valueObjGet = x => x.WaterLv,
            valueObjSet = null,
        };

        public static SortTitle SortByMachineLv = new SortTitle()
        {
            name = "兵器",
            width = 2.00f,
            valueStrGetCall = x => ObjectSortTitle.GetAbilityColorText(Scenario.Cur.Variables.GetAbilityName(x.MachineLv), x.MachineLv),
            valueSortFunc = (a, b) => a.MachineLv.CompareTo(b.MachineLv),
            valueObjGet = x => x.MachineLv,
            valueObjSet = null,
        };

        public static SortTitle SortByBaseSpearLv = new SortTitle()
        {
            name = "枪兵",
            width = 2.00f,
            valueStrGetCall = x => ObjectSortTitle.GetAbilityColorText(PersonAbilityValue.GetLevelName(x.spearLv.baseValue), x.spearLv.baseValue),
            valueSortFunc = (a, b) => a.spearLv.baseValue.CompareTo(b.spearLv.baseValue),
            valueObjGet = x => x.spearLv.baseValue,
            // 只改原始适应力，之后必须重算当前等级（value），否则战斗读到的等级不会变
            valueObjSet = (x, v) =>
            {
                x.spearLv.baseValue = (int)v;
                x.spearLv.Update();
            },
            editType = DataEditType.IdDropdown,
            dataSetType = DataSetType.PersonAbilityName,
        };
        public static SortTitle SortByBaseHalberdLv = new SortTitle()
        {
            name = "戟兵",
            width = 2.00f,
            valueStrGetCall = x => ObjectSortTitle.GetAbilityColorText(PersonAbilityValue.GetLevelName(x.halberdLv.baseValue), x.halberdLv.baseValue),
            valueSortFunc = (a, b) => a.halberdLv.baseValue.CompareTo(b.halberdLv.baseValue),
            valueObjGet = x => x.halberdLv.baseValue,
            // 只改原始适应力，之后必须重算当前等级（value）
            valueObjSet = (x, v) =>
            {
                x.halberdLv.baseValue = (int)v;
                x.halberdLv.Update();
            },
            editType = DataEditType.IdDropdown,
            dataSetType = DataSetType.PersonAbilityName,
        };

        public static SortTitle SortByBaseCrossbowLv = new SortTitle()
        {
            name = "弓兵",
            width = 2.00f,
            valueStrGetCall = x => ObjectSortTitle.GetAbilityColorText(PersonAbilityValue.GetLevelName(x.crossbowLv.baseValue), x.crossbowLv.baseValue),
            valueSortFunc = (a, b) => a.crossbowLv.baseValue.CompareTo(b.crossbowLv.baseValue),
            valueObjGet = x => x.crossbowLv.baseValue,
            // 只改原始适应力，之后必须重算当前等级（value）
            valueObjSet = (x, v) =>
            {
                x.crossbowLv.baseValue = (int)v;
                x.crossbowLv.Update();
            },
            editType = DataEditType.IdDropdown,
            dataSetType = DataSetType.PersonAbilityName,
        };

        public static SortTitle SortByBaseRideLv = new SortTitle()
        {
            name = "骑兵",
            width = 2.00f,
            valueStrGetCall = x => ObjectSortTitle.GetAbilityColorText(PersonAbilityValue.GetLevelName(x.rideLv.baseValue), x.rideLv.baseValue),
            valueSortFunc = (a, b) => a.rideLv.baseValue.CompareTo(b.rideLv.baseValue),
            valueObjGet = x => x.rideLv.baseValue,
            // 只改原始适应力，之后必须重算当前等级（value）
            valueObjSet = (x, v) =>
            {
                x.rideLv.baseValue = (int)v;
                x.rideLv.Update();
            },
            editType = DataEditType.IdDropdown,
            dataSetType = DataSetType.PersonAbilityName,
        };

        public static SortTitle SortByBaseWaterLv = new SortTitle()
        {
            name = "水军",
            width = 2.00f,
            valueStrGetCall = x => ObjectSortTitle.GetAbilityColorText(PersonAbilityValue.GetLevelName(x.waterLv.baseValue), x.waterLv.baseValue),
            valueSortFunc = (a, b) => a.waterLv.baseValue.CompareTo(b.waterLv.baseValue),
            valueObjGet = x => x.waterLv.baseValue,
            // 只改原始适应力，之后必须重算当前等级（value）
            valueObjSet = (x, v) =>
            {
                x.waterLv.baseValue = (int)v;
                x.waterLv.Update();
            },
            editType = DataEditType.IdDropdown,
            dataSetType = DataSetType.PersonAbilityName,
        };

        public static SortTitle SortByBaseMachineLv = new SortTitle()
        {
            name = "兵器",
            width = 2.00f,
            valueStrGetCall = x => ObjectSortTitle.GetAbilityColorText(PersonAbilityValue.GetLevelName(x.machineLv.baseValue), x.machineLv.baseValue),
            valueSortFunc = (a, b) => a.machineLv.baseValue.CompareTo(b.machineLv.baseValue),
            valueObjGet = x => x.machineLv.baseValue,
            // 只改原始适应力，之后必须重算当前等级（value）
            valueObjSet = (x, v) =>
            {
                x.machineLv.baseValue = (int)v;
                x.machineLv.Update();
            },
            editType = DataEditType.IdDropdown,
            dataSetType = DataSetType.PersonAbilityName,
        };


        /// <summary>
        /// 特技总数（生效的自带 + 全部额外附加），用于"特技"列排序。
        /// </summary>
        /// <param name="person">武将</param>
        /// <returns>数量</returns>
        static int GetTotalFeatureCount(Person person)
        {
            if (person == null) return 0;
            int count = person.ActiveFeatureCount;
            if (person.extra_feature_list != null)
                count += person.extra_feature_list.Count;
            return count;
        }

        /// <summary>
        /// 动态特技列的兜底上限。
        ///
        /// 剧本参数 <see cref="ScenarioVariables.maxActiveFeatureCount"/> 为 0 表示"不限制"，
        /// 此时没有确定的列数，取场上实际拥有的最大特技数；再夹在本值以内，
        /// 避免有人把参数设成 0 之后表格被撑成几十列。
        /// </summary>
        const int FeatureColumnFallbackCount = 8;

        /// <summary>
        /// 计算"特技"分组要生成几列。
        ///
        /// 【规则】
        ///   · 剧本参数 maxActiveFeatureCount &gt; 0 → 直接用它（即"最大生效特技数量"），
        ///     这也是 <see cref="Person.ActiveFeatureCount"/> 的上限口径，两者必须一致，
        ///     否则会出现"列比能生效的特技多"或"生效的特技没列可放"；
        ///   · 参数 &lt;= 0（不限制）→ 取当前场景里所有武将的最大生效特技数，至少 1 列。
        ///
        /// 【为什么是动态的】原实现只有一列 <see cref="SortByFeatureList"/>，把全部特技名
        /// 逗号拼在一个格子里：剧本把上限调到 4~5 时，那格宽度仍固定 6 字，
        /// 名字被截断、也看不出"第几个特技"。改为每列一格、列数随剧本参数变化。
        /// </summary>
        /// <returns>特技列数（&gt;= 1）</returns>
        public static int GetFeatureColumnCount()
        {
            int max = Person.GetMaxActiveFeatureCount();
            if (max > 0)
                return System.Math.Min(max, FeatureColumnFallbackCount);

            int count = 1;
            Scenario scenario = Scenario.Cur;
            if (scenario != null && scenario.personSet != null)
            {
                scenario.personSet.ForEach(p =>
                {
                    if (p == null) return;
                    int active = p.ActiveFeatureCount;
                    if (active > count)
                        count = System.Math.Min(active, FeatureColumnFallbackCount);
                });
            }
            return count;
        }

        /// <summary>
        /// 生成第 <paramref name="index"/> 列（0 基）的特技列：一格只显示一个特技。
        /// </summary>
        /// <param name="index">特技在 FeatureList 里的下标</param>
        /// <returns>该列的排序标题</returns>
        public static SortTitle CreateFeatureColumn(int index)
        {
            return new SortTitle()
            {
                name = $"特技{index + 1}",
                // 【列宽】支持 5 个中文字（5 × 1.05 = 5.25 字符宽 / 131 px）。
                // 设计要求里存在 5 字特技（如「八门金锁阵」），原值 3.60f 只够 3 个字。
                // 这是武将列表 / 出征 / 运输 / 褒赏等所有带"特技"分组的界面共用的列定义，
                // 改这里一处即可全部生效。
                width = 5f * ScenarioVariables.NameWidthPerChar,
                alignment = (int)TextAnchor.MiddleLeft,
                valueStrGetCall = x =>
                {
                    // 只展示**生效**范围内的（超出剧本上限的特技处于休眠，不占列）
                    if (x == null || x.FeatureList == null || index >= x.ActiveFeatureCount)
                        return string.Empty;
                    Feature f = x.FeatureList[index];
                    return f != null ? f.Name : string.Empty;
                },
                // 按"该位置的特技 Id"排序：没有该位特技的排到最后
                valueSortFunc = (a, b) => GetFeatureIdAt(a, index).CompareTo(GetFeatureIdAt(b, index)),
                valueObjGet = null,
                valueObjSet = null,
            };
        }

        /// <summary>
        /// 生成第 <paramref name="index"/> 个特技的"说明"列，与同下标的"特技N"列一一对应。
        ///
        /// 【为什么要拆】原 <see cref="SortByFeatureDesc"/> 是一列，把全部特技的说明用换行拼在
        /// 同一个单元格里：特技上限调到 4~5 时，第几个特技对应哪段说明要靠数行数，
        /// 而且单元格撑得极高。拆成"特技N / 说明N"一一对应后，横向一眼能对上。
        ///
        /// 【列位置】不再紧跟特技列，而是排在"特技1 … 特技N → 附加"之后，
        /// 连续排成"说明1 … 说明N"，见 <see cref="ExpandFeatureGroups"/>。
        ///
        /// 说明列不参与排序（与原 SortByFeatureDesc 的 valueSortFunc 一致）。
        /// </summary>
        /// <param name="index">特技在 FeatureList 里的下标</param>
        /// <returns>该位置的说明列</returns>
        public static SortTitle CreateFeatureDescColumn(int index)
        {
            return new SortTitle()
            {
                name = $"说明{index + 1}",
                width = 30.00f,
                alignment = (int)TextAnchor.MiddleLeft,
                valueStrGetCall = x =>
                {
                    // 与特技列同一口径：只取生效范围内的
                    if (x == null || x.FeatureList == null || index >= x.ActiveFeatureCount)
                        return string.Empty;
                    Feature f = x.FeatureList[index];
                    return f != null ? (f.desc ?? string.Empty) : string.Empty;
                },
                valueSortFunc = (a, b) => 0,
                valueObjGet = null,
                valueObjSet = null,
            };
        }

        /// <summary>
        /// 取某武将第 index 个生效特技的 Id（用于列排序）。
        /// </summary>
        /// <param name="person">武将</param>
        /// <param name="index">特技下标</param>
        /// <returns>特技 Id；该位置没有生效特技时返回 <see cref="int.MaxValue"/></returns>
        static int GetFeatureIdAt(Person person, int index)
        {
            if (person == null || person.FeatureList == null || index >= person.ActiveFeatureCount)
                return int.MaxValue;
            Feature f = person.FeatureList[index];
            return f != null ? f.Id : int.MaxValue;
        }

        /// <summary>
        /// 把列清单里的"动态特技组"标记（<see cref="FeatureGroupTitle"/>）展开成 N 个真实特技列。
        ///
        /// 幂等：列表里没有标记时**原样返回同一个对象**（不重建，避免每次刷新都产生 GC 垃圾）；
        /// 已经展开过的列表也没有标记，所以重复调用安全。
        ///
        /// 展开后的列顺序（分段排列，不交替）：
        ///   特技1 … 特技N → 附加 → 说明1 … 说明N → 附加说明。
        ///
        /// 展开规则：
        ///   · 列数取 <see cref="GetFeatureColumnCount"/>；
        ///   · 第 1 列继承组标记的编辑信息（点它 = 编辑整份特技列表），其余列只读；
        ///   · 其余列的位置、顺序与传入顺序保持一致，不改变任何现有列。
        /// </summary>
        /// <param name="source">原始列清单（可含标记）</param>
        /// <returns>展开后的列清单；无标记时返回入参本身</returns>
        public static List<ObjectSortTitle> ExpandFeatureGroups(List<ObjectSortTitle> source)
        {
            if (source == null || source.Count == 0)
                return source;

            int groupIndex = -1;
            for (int i = 0; i < source.Count; i++)
            {
                if (source[i] is FeatureGroupTitle)
                {
                    groupIndex = i;
                    break;
                }
            }
            if (groupIndex < 0)
                return source;

            FeatureGroupTitle group = (FeatureGroupTitle)source[groupIndex];
            int columnCount = GetFeatureColumnCount();

            // 容量一次算够：组标记换成 N 个特技列 + 1 个"附加"，再补 N 个说明列 + 1 个"附加说明"，
            // 避免 List 扩容造成额外 GC（组标记本身占 1 个位置，所以是 source.Count - 1 + 2N + 2）。
            List<ObjectSortTitle> result = new List<ObjectSortTitle>(source.Count + columnCount * 2 + 1);
            for (int i = 0; i < groupIndex; i++)
                result.Add(source[i]);

            // 【第一段：全部特技列】先连续排满 "特技1 … 特技N"，
            // 不再与说明列交替，方便横向对照多个武将的特技名。
            for (int i = 0; i < columnCount; i++)
            {
                SortTitle column = CreateFeatureColumn(i);
                if (i == 0)
                {
                    // 第 1 列同时承担"整份特技列表"的编辑入口，保持编辑器可编辑
                    column.valueObjGet = group.valueObjGet;
                    column.valueObjSet = group.valueObjSet;
                    column.editType = group.editType;
                    column.dataSetType = group.dataSetType;
                }
                result.Add(column);
            }

            // 【附加特技列】装备 / 官职附加的特技不占剧本名额（见 Person.ActiveFeatureCount 注释），
            // 但旧版单列拼串是"自带 + 附加"一起显示的。展开成"一格一个"后，
            // 若不单独补一列，装备（如太平要术）带来的特技会在表格里彻底消失。
            // 所以固定追加 1 列"附加"，只显示 extra_feature_list，不影响前 N 列的口径。
            result.Add(new SortTitle()
            {
                name = "附加",
                // 【列宽】与"特技N"列同宽，支持 5 个中文字（5 × 1.05 = 5.25 字符宽）
                width = 5f * ScenarioVariables.NameWidthPerChar,
                alignment = (int)TextAnchor.MiddleLeft,
                valueStrGetCall = x =>
                {
                    if (x.extra_feature_list == null || x.extra_feature_list.Count == 0)
                        return string.Empty;
                    StringBuilder sb = new StringBuilder();
                    for (int i = 0; i < x.extra_feature_list.Count; i++)
                    {
                        Feature f = x.extra_feature_list[i];
                        if (f == null) continue;
                        if (sb.Length > 0) sb.Append(", ");
                        sb.Append(f.Name);
                    }
                    return sb.ToString();
                },
                valueSortFunc = (a, b) => 0,
                valueObjGet = null,
                valueObjSet = null,
            });

            // 【第二段：全部说明列】特技名与附加列排完之后，再连续排 "说明1 … 说明N"，
            // 与前面的 "特技N" 一一对应（同一行里，说明N 对应 特技N）。
            for (int i = 0; i < columnCount; i++)
                result.Add(CreateFeatureDescColumn(i));

            // 附加特技的说明：与"特技N/说明N"同样的分段结构，只是附加数量不固定，
            // 这里把它们的说明换行拼在这一列（附加通常是 0~2 个，不会撑高）。
            result.Add(new SortTitle()
            {
                name = "附加说明",
                width = 30.00f,
                alignment = (int)TextAnchor.MiddleLeft,
                valueStrGetCall = x =>
                {
                    if (x.extra_feature_list == null || x.extra_feature_list.Count == 0)
                        return string.Empty;
                    StringBuilder sb = new StringBuilder();
                    for (int i = 0; i < x.extra_feature_list.Count; i++)
                    {
                        Feature f = x.extra_feature_list[i];
                        if (f == null) continue;
                        if (sb.Length > 0) sb.Append("\n");
                        sb.Append(f.desc ?? string.Empty);
                    }
                    return sb.ToString();
                },
                valueSortFunc = (a, b) => 0,
                valueObjGet = null,
                valueObjSet = null,
            });

            for (int i = groupIndex + 1; i < source.Count; i++)
                result.Add(source[i]);

            return result;
        }

        /// <summary>
        /// 【特技列 · 动态组】列定义里的"特技"位置统一用这个标记。
        ///
        /// 展开后是 N 个"特技1 … 特技N"列（N = 剧本参数 maxActiveFeatureCount，
        /// 未配置时取场上最大特技数），每格一个特技，替代原来的"单列逗号拼串"。
        ///
        /// 展开点：
        ///   · <see cref="GetSortTitleGroup"/> 返回前（覆盖选择器分组切换）；
        ///   · <c>UIObjectDisplay.ApplySortItems</c>（覆盖所有直接传入列清单的界面）。
        /// 两处都调用 <see cref="ExpandFeatureGroups"/>，对已展开的列表是幂等的。
        /// </summary>
        public static FeatureGroupTitle SortByFeatureList = new FeatureGroupTitle()
        {
            valueObjGet = x => x.FeatureList,
            valueObjSet = (x, v) => SetPersonFeatureList(x, v),
        };

        /// <summary>
        /// 【已拆分，勿再直接加进列清单】
        ///
        /// 这是"把全部特技说明换行拼成一列"的旧实现。现在说明列由
        /// <see cref="ExpandFeatureGroups"/> 统一生成"说明1 … 说明N"
        /// （<see cref="CreateFeatureDescColumn"/>），排在"特技N → 附加"之后。
        ///
        /// 保留该字段只为不破坏潜在的外部引用（例如编辑器列的序列化/自定义列清单）；
        /// **任何列清单都不应再添加它**，否则会出现一整段重复说明。
        /// </summary>
        public static SortTitle SortByFeatureDesc = new SortTitle()
        {
            name = "说明",
            width = 30.00f,
            valueStrGetCall = x =>
            {
                // 只列**生效**的特技说明，与"特技"列保持同一口径
                int activeCount = x.ActiveFeatureCount;
                if (activeCount <= 0)
                    return string.Empty;

                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < activeCount; i++)
                {
                    var feat = x.FeatureList[i];
                    sb.Append(feat.desc ?? string.Empty);
                    if (i < activeCount - 1)
                        sb.Append("\n");
                }
                return sb.ToString();
            },
            valueSortFunc = (a, b) => 0,
            valueObjGet = null,
            valueObjSet = null,
        };

        public static SortTitle SortBySex = new SortTitle()
        {
            name = "性别",
            width = 2.00f,
            valueStrGetCall = x => x.sex == 0 ? "男" : "女",
            valueSortFunc = (a, b) => a.sex.CompareTo(b.sex),
            valueObjGet = x => x.sex,
            valueObjSet = (x, v) => x.sex = (int)v,
            editType = DataEditType.IntDropdown,
            customData = DataEditPresetOptions.SexOptions,
        };

        public static SortTitle SortByLoyalty = new SortTitle()
        {
            name = "忠诚",
            width = 2.00f,
            valueStrGetCall = (x) =>
            {
                if (x.BelongForce == null || x == x.BelongForce.mGovernor) return "---";
                // 显示层截断到 100：内部值域是 0..Person.MaxLoyalty(255)，
                // 配偶/义兄弟(>=150)、亲爱(>=120)、君主(>=250) 这些"死忠"超额的部分
                // 不对玩家展示（对齐原版：UI 只显示 0~100）。
                return System.Math.Min(100, x.loyalty).ToString();
            },
            // 排序仍按内部真实值：同为显示 100 的两个人，死忠应当排在刚好 100 的前面
            valueSortFunc = (a, b) => a.loyalty.CompareTo(b.loyalty),
            valueObjGet = x => x.loyalty,
            valueObjSet = (x, v) => x.loyalty = (int)v,
            editType = DataEditType.IntCalculator,
            minValue = 0,
            maxValue = Person.MaxLoyalty,
        };

        public static SortTitle SortByMerit = new SortTitle()
        {
            name = "功绩",
            width = 4.00f,
            valueStrGetCall = x => x.merit.ToString(),
            valueSortFunc = (a, b) => a.merit.CompareTo(b.merit),
            valueObjGet = x => x.merit,
            valueObjSet = (x, v) => x.merit = (int)v,
            editType = DataEditType.IntCalculator,
            minValue = 0,
            maxValue = 100000,
        };

        public static SortTitle SortByExp = new SortTitle()
        {
            name = "经验",
            width = 2.00f,
            valueStrGetCall = x => x.Exp.ToString(),
            valueSortFunc = (a, b) => a.Exp.CompareTo(b.Exp),
            valueObjGet = x => x.Exp,
            valueObjSet = null,
        };

        public static SortTitle SortByLevel = new SortTitle()
        {
            name = "等级",
            width = 2.00f,
            valueStrGetCall = x => x.Level.Name,
            valueSortFunc = (a, b) => a.Level.Id.CompareTo(b.Level.Id),
            valueObjGet = x => x.Level,
            valueObjSet = null,
        };

        public static SortTitle GetSortByFeatrueId(int id)
        {
            Feature feature = Scenario.Cur != null ? Scenario.Cur.GetObject<Feature>(id) : null;

            // 【防御】特性数据缺失（Mod 删特性 / 老剧本没有该 Id）时 feature 为 null，
            // 直接取 feature.Name 会让运输、招募、探索、内政等所有带"特性列"的界面在 OnEnter 崩掉。
            // 这里退化成占位列：列仍然存在（避免各调用方判空），但统一显示"无"、排序为稳定顺序。
            if (feature == null)
            {
                Sango.Log.Warning($"[Sort] 特性 Id={id} 在当前剧本数据中不存在，已使用占位排序项");
                return new SortTitle()
                {
                    name = id.ToString(),
                    width = 2.00f,
                    valueStrGetCall = x => "✕",
                    valueSortFunc = (a, b) => a.HasFeature(id).CompareTo(b.HasFeature(id)),
                    valueObjGet = x => false,
                    valueObjSet = null,
                };
            }

            return new SortTitle()
            {
                name = feature.Name,
                width = 2.00f,
                valueStrGetCall = x => x.HasFeature(id) ? "○" : "✕",
                valueSortFunc = (a, b) => a.HasFeature(id).CompareTo(b.HasFeature(id)),
                valueObjGet = x => x.HasFeature(id),
                valueObjSet = null,
            };
        }

        public static SortTitle GetSortByHasItemId(int id)
        {
            ItemType itemType = Scenario.Cur.GetObject<ItemType>(id);
            return new SortTitle()
            {
                name = itemType.Name,
                width = 2.00f,
                valueStrGetCall = x => x.HasItem(id) ? "○" : "✕",
                valueSortFunc = (a, b) => a.HasItem(id).CompareTo(b.HasItem(id)),
                valueObjGet = x => x.HasItem(id),
                valueObjSet = null,
            };
        }

        public static SortTitle GetSortByContainsInList(string title, List<Person> list)
        {
            return new SortTitle()
            {
                name = title,
                width = 2.00f,
                valueStrGetCall = x => list.Contains(x) ? "○" : "✕",
                valueSortFunc = (a, b) => list.Contains(a).CompareTo(list.Contains(b)),
                valueObjGet = x => list.Contains(x),
                valueObjSet = null,
            };
        }

        public static SortTitle GetSortBySearchingRecommend(List<Person> recommendList, int featureId)
        {
            return new SortTitle()
            {
                name = "军师推荐",
                width = 3.20f,
                valueStrGetCall = x =>
                {
                    bool isRecommend = recommendList.Contains(x);
                    if (isRecommend) return "○";
                    return "✕";
                },
                valueSortFunc = (a, b) =>
                {
                    bool aRecommend = recommendList.Contains(a);
                    bool bRecommend = recommendList.Contains(b);
                    bool aFeature = a.HasFeature(featureId);
                    bool bFeature = b.HasFeature(featureId);

                    int aScore = (aRecommend ? 2 : 0) + (aFeature ? 1 : 0);
                    int bScore = (bRecommend ? 2 : 0) + (bFeature ? 1 : 0);

                    if (aScore != bScore)
                        return -aScore.CompareTo(bScore);

                    return -a.Politics.CompareTo(b.Politics);
                },
                valueObjGet = x => recommendList.Contains(x),
                valueObjSet = null,
            };
        }

        public static SortTitle GetSortByRecruitRecommend(List<Person> recommendList)
        {
            return new SortTitle()
            {
                name = "军师推荐",
                width = 3.20f,
                valueStrGetCall = x => recommendList.Contains(x) ? "○" : "✕",
                valueSortFunc = (a, b) =>
                {
                    bool aRecommend = recommendList.Contains(a);
                    bool bRecommend = recommendList.Contains(b);
                    if (aRecommend != bRecommend)
                        return -aRecommend.CompareTo(bRecommend);
                    return -a.Glamour.CompareTo(b.Glamour);
                },
                valueObjGet = x => recommendList.Contains(x),
                valueObjSet = null,
            };
        }

        /// <summary>
        /// "已派遣"列：本势力是否已经派出武将前去登庸该目标。
        /// ○ = 已派遣（再选会造成重复派发/浪费行动力），✕ = 未派遣。
        ///
        /// 数据来自势力级任务队列 <see cref="Force.IsRecruitingTarget"/>，
        /// 避免每渲染一行目标就去遍历全势力名册。
        /// </summary>
        /// <param name="force">发起登庸的势力（通常为 <c>TargetCity.BelongForce</c>）</param>
        public static SortTitle GetSortByRecruitDispatched(Force force)
        {
            return new SortTitle()
            {
                name = "已派遣",
                width = 3.00f,
                valueStrGetCall = x => (force != null && force.IsRecruitingTarget(x)) ? "○" : "✕",
                valueSortFunc = (a, b) =>
                {
                    bool aDispatched = force != null && force.IsRecruitingTarget(a);
                    bool bDispatched = force != null && force.IsRecruitingTarget(b);
                    if (aDispatched != bDispatched)
                        return -aDispatched.CompareTo(bDispatched);   // 已派遣在前
                    return -a.Glamour.CompareTo(b.Glamour);
                },
                valueObjGet = x => force != null && force.IsRecruitingTarget(x),
                valueObjSet = null,
            };
        }

        public static SortTitle GetSortByDistanceDay(City where)
        {
            return new SortTitle()
            {
                name = "期间",
                width = 2.00f,
                valueStrGetCall = x => $"{x.DistanceDays(where) * 10}日",
                valueSortFunc = (a, b) => a.DistanceDays(where).CompareTo(b.DistanceDays(where)),
                valueObjGet = x => x.DistanceDays(where),
                valueObjSet = null,
            };
        }

        public static SortTitle SortByAction = new SortTitle()
        {
            name = "行动",
            width = 2.00f,
            valueStrGetCall = x =>
            {
                if (x == null)
                    return "—";
                // 在途武将的 ActionOver 恒为 true（IsFree 为 false 导致回合开始就被置 true），
                // 直接显示"已"会让玩家误以为"这个月已经动过了"，实际是在赶路
                if (x.IsOnTheWay())
                    return "移动中";
                return x.ActionOver ? "已" : "未";
            },
            valueSortFunc = (a, b) => a.ActionOver.CompareTo(b.ActionOver),
            valueObjGet = x => x.ActionOver,
            valueObjSet = (x, v) => x.ActionOver = (bool)v,
        };

        /// <summary>
        /// 任务类型的中文名。
        ///
        /// 原先直接输出枚举的整数值（"8"），玩家看不出在干什么；
        /// 这里做一次映射，并把"PersonReturn 且人还在路上"显示成"移动中"，
        /// 因为 PersonReturn 同时承担"出发前往目标城"和"返程"两种语义，
        /// 光看枚举分不出来。
        /// </summary>
        /// <param name="person">武将</param>
        /// <returns>任务名</returns>
        public static string GetMissionTypeName(Person person)
        {
            if (person == null)
                return "—";
            if (person.missionType == 0)
                return "无";

            switch ((MissionType)person.missionType)
            {
                case MissionType.PersonReturn:
                    return person.IsOnTheWay() ? "移动中" : "返回";

                case MissionType.PersonTransform: return "调动";
                case MissionType.PersonRecruitPerson: return "登用";
                case MissionType.PersonDiplomacy:
                    {
                        // 俘虏交换类外交进一步区分口径：交换俘虏 / 赎回俘虏 / 归还俘虏
                        // 任务参数 p4 = 索要/赎回的俘虏，p5 = 我方交还的俘虏（见 DiplomacyManager.DispatchDiplomat）
                        if (person.missionParams2 == (int)DiplomacyActionType.Exchange)
                        {
                            return DiplomacyActionExchange.GetExchangeModeName(person.missionParams5 > 0, person.missionParams4 > 0);
                        }
                        return "外交";
                    }
                case MissionType.PersonCityStrategy: return "计略";
                case MissionType.PersonBuild: return "建造";
                case MissionType.PersonWork: return "工作";
                case MissionType.PersonResearch: return "研究";
                case MissionType.PersonCreateBoat: return "造船";
                case MissionType.PersonCreateMachine: return "造兵器";
                case MissionType.PersonInTroop: return "随军";

                default:
                    return ((MissionType)person.missionType).ToString();
            }
        }

        /// <summary>
        /// 按 Id 从当前剧本取武将，取不到时返回 null（供任务描述解析俘虏名字）。
        /// </summary>
        /// <param name="scenario">当前剧本</param>
        /// <param name="personId">武将 Id</param>
        /// <returns>武将对象或 null</returns>
        static Person GetMissionPersonOrNull(Scenario scenario, int personId)
        {
            if (scenario == null || scenario.personSet == null || personId <= 0)
                return null;
            return scenario.personSet.Get(personId);
        }

        /// <summary>
        /// 任务目标的可读名（城名 / 武将名 / 建筑名）。
        ///
        /// 不同任务把目标存在不同字段里，直接显示 missionTarget 的整数 Id
        /// 对玩家没有意义（"目标 37"）。这里按任务类型解析成对象名。
        /// </summary>
        /// <param name="person">武将</param>
        /// <returns>目标名</returns>
        public static string GetMissionTargetName(Person person)
        {
            if (person == null || person.missionType == 0)
                return "无";

            Scenario scenario = Scenario.Cur;
            if (scenario == null)
                return person.missionTarget.ToString();

            switch ((MissionType)person.missionType)
            {
                case MissionType.PersonReturn:
                case MissionType.PersonCityStrategy:
                    {
                        City city = scenario.citySet.Get(person.missionTarget);
                        return city != null ? city.Name : person.missionTarget.ToString();
                    }

                case MissionType.PersonDiplomacy:
                    {
                        City city = scenario.citySet.Get(person.missionTarget);
                        string cityName = city != null ? city.Name : person.missionTarget.ToString();
                        // 俘虏交换/赎回任务在目标城后附上具体武将名，让玩家一眼看出押谁去换谁回来
                        if (person.missionParams2 == (int)DiplomacyActionType.Exchange)
                        {
                            Person offer = GetMissionPersonOrNull(scenario, person.missionParams5);
                            Person request = GetMissionPersonOrNull(scenario, person.missionParams4);
                            string summary = DiplomacyActionExchange.GetCaptiveSummary(offer, request);
                            if (!string.IsNullOrEmpty(summary))
                                return $"{cityName}（{summary}）";
                        }
                        return cityName;
                    }

                case MissionType.PersonRecruitPerson:
                    {
                        Person target = scenario.personSet.Get(person.missionTarget);
                        return target != null ? target.Name : person.missionTarget.ToString();
                    }

                case MissionType.PersonBuild:
                    {
                        Building building = scenario.GetObject<Building>(person.missionTarget);
                        return building != null ? building.Name : person.missionTarget.ToString();
                    }

                default:
                    return person.missionTarget.ToString();
            }
        }

        public static SortTitle SortByMissionType = new SortTitle()
        {
            name = "任务",
            width = 2.00f,
            valueStrGetCall = x => GetMissionTypeName(x),
            valueSortFunc = (a, b) => a.missionType.CompareTo(b.missionType),
            valueObjGet = x => x.missionType,
            // 调试工具直接写字段会绕过 NotifyMissionChanged，让势力任务队列下次查询时重建，
            // 避免"已派遣"列 / 在途武将表与真实任务状态不一致。
            valueObjSet = (x, v) => { x.missionType = (int)v; x.BelongForce?.InvalidateMissionPersons(); },
        };

        public static SortTitle SortByMissionTarget = new SortTitle()
        {
            name = "目标",
            width = 2.40f,
            valueStrGetCall = x => GetMissionTargetName(x),
            valueSortFunc = (a, b) => a.missionTarget.CompareTo(b.missionTarget),
            valueObjGet = x => x.missionTarget,
            valueObjSet = (x, v) => { x.missionTarget = (int)v; x.BelongForce?.InvalidateMissionPersons(); },
        };

        /// <summary>
        /// 任务剩余天数（在途武将专用）。
        ///
        /// 项目里没有 order_timer 这类倒计时，这里按"当前位置到目标城的邻接步数 × 10 日"
        /// 现算，口径与 City.Distance / DistanceDays 一致。逐回合推进会自然变小。
        /// </summary>
        public static SortTitle SortByRemainDays = new SortTitle()
        {
            name = "剩余",
            width = 2.00f,
            valueStrGetCall = x =>
            {
                if (x == null || x.missionType == 0)
                    return "—";
                int days = x.RemainMissionDays();
                return days > 0 ? $"{days}日" : "—";
            },
            valueSortFunc = (a, b) => a.RemainMissionDays().CompareTo(b.RemainMissionDays()),
            valueObjGet = x => x.RemainMissionDays(),
            valueObjSet = null,
        };

        public static SortTitle SortByIsFree = new SortTitle()
        {
            name = "空闲",
            width = 2.00f,
            valueStrGetCall = x => x.IsFree ? "○" : "✕",
            valueSortFunc = (a, b) => a.IsFree.CompareTo(b.IsFree),
            valueObjGet = x => x.IsFree,
            valueObjSet = null,
        };

        public static SortTitle SortByIsWild = new SortTitle()
        {
            name = "在野",
            width = 2.00f,
            valueStrGetCall = x => x.IsWild ? "○" : "✕",
            valueSortFunc = (a, b) => a.IsWild.CompareTo(b.IsWild),
            valueObjGet = x => x.IsWild,
            valueObjSet = null,
        };

        public static SortTitle SortByAge = new SortTitle()
        {
            name = "年龄",
            width = 2.00f,
            valueStrGetCall = x => x.Age.ToString(),
            valueSortFunc = (a, b) => a.Age.CompareTo(b.Age),
            valueObjGet = x => x.Age,
            valueObjSet = null,
        };

        public static SortTitle SortByBelongForce = new SortTitle()
        {
            isNameColumn = true,        // 名字列：显示势力名，宽度按剧本参数"名字最大支持字数"计算(1.05×字数)
            name = "势力",
            width = 4.20f,
            valueStrGetCall = x => x.BelongForce?.Name ?? "",
            valueSortFunc = (a, b) => SangoObject.Compare(a.BelongForce, b.BelongForce),
            valueObjGet = x => x.BelongForce,
            valueObjSet = (x, v) =>
            {
                // 势力由军团派生（Open311: Person::get_force_id = district_->force_），
                // 编辑器改势力只能通过"改挂到目标势力主军团"实现。
                Force force = v as Force;
                if (force == null)
                    x.ChangeCorps(null);
                else if (x.BelongCorps == null || x.BelongCorps.BelongForce != force)
                    x.ChangeCorps(force.CapitalCorps);
            },
            editType = DataEditType.Object,
            dataSetType = DataSetType.Force,
        };

        public static SortTitle SortByBelongCorps = new SortTitle()
        {
            // 名字列：显示军团名(第N军团)，宽度按剧本参数"名字最大支持字数"计算；军团名额外预留 4 字
            isNameColumn = true,
            nameExtraChars = 4,
            name = "军团",
            width = 6.40f,
            valueStrGetCall = x => x.BelongCorps?.ForceNumberName ?? "",
            valueSortFunc = (a, b) => SangoObject.Compare(a.BelongCorps, b.BelongCorps),
            valueObjGet = x => x.BelongCorps,
            valueObjSet = (x, v) => x.BelongCorps = (Corps)v,
            editType = DataEditType.Object,
            dataSetType = DataSetType.Corps,
        };

        public static SortTitle SortByBelongTroop = new SortTitle()
        {
            isNameColumn = true,        // 名字列：显示部队名(主将名)，宽度按剧本参数"名字最大支持字数"计算(1.05×字数)
            name = "部队",
            width = 2.00f,
            valueStrGetCall = x => x.mBelongTroop?.Name ?? "",
            valueSortFunc = (a, b) => SangoObject.Compare(a.mBelongTroop, b.mBelongTroop),
            valueObjGet = x => x.mBelongTroop,
            valueObjSet = (x, v) => x.mBelongTroop = (Troop)v,
            editType = DataEditType.IntDropdown,
            dataSetType = DataSetType.Troop,
        };

        public static SortTitle SortByBelongCity = new SortTitle()
        {
            name = "所属",
            width = 3.40f,
            valueStrGetCall = x => x.BelongCity?.Name ?? "",
            valueSortFunc = (a, b) => SangoObject.Compare(a.BelongCity, b.BelongCity),
            valueObjGet = x => x.BelongCity,
            valueObjSet = (x, v) => x.BelongCity = (City)v,
            editType = DataEditType.Object,
            dataSetType = DataSetType.City,
        };

        public static SortTitle SortByCurrentCity = new SortTitle()
        {
            name = "所在",
            width = 3.40f,
            valueStrGetCall = (x) =>
            {

                if (x.mBelongTroop != null)
                    return x.mBelongTroop.Name;
                else
                    return x.CurrentCity?.Name ?? "";
            },
            valueSortFunc = (a, b) => SangoObject.Compare(a.CurrentCity, b.CurrentCity),
            valueObjGet = x => x.CurrentCity,
            valueObjSet = null,
        };

        public static SortTitle SortByDescription = new SortTitle()
        {
            name = "身平",
            width = 2.00f,
            valueStrGetCall = x => x.GetDescription(),
            valueSortFunc = (a, b) => a.Id.CompareTo(b.Id),
            valueObjGet = null,
            valueObjSet = null,
        };

        public static SortTitle SortByFamilyName = new SortTitle()
        {
            isNameColumn = true,        // 名字列：姓，宽度按剧本参数"名字最大支持字数"计算(1.05×字数)
            name = "姓",
            width = 2.00f,
            valueStrGetCall = x => x.familyName,
            valueSortFunc = (a, b) => a.familyName.CompareTo(b.familyName),
            valueObjGet = x => x.familyName,
            valueObjSet = (x, v) => x.familyName = (string)v,
            editType = DataEditType.Text,
        };

        public static SortTitle SortByGiveName = new SortTitle()
        {
            isNameColumn = true,        // 名字列：名，宽度按剧本参数"名字最大支持字数"计算(1.05×字数)
            name = "名",
            width = 2.00f,
            valueStrGetCall = x => x.giveName,
            valueSortFunc = (a, b) => a.giveName.CompareTo(b.giveName),
            valueObjGet = x => x.giveName,
            valueObjSet = (x, v) => x.giveName = (string)v,
            editType = DataEditType.Text,
        };

        public static SortTitle SortByNickName = new SortTitle()
        {
            isNameColumn = true,        // 名字列：字，宽度按剧本参数"名字最大支持字数"计算(1.05×字数)
            name = "字",
            width = 2.00f,
            valueStrGetCall = x => x.nickName,
            valueSortFunc = (a, b) => a.nickName.CompareTo(b.nickName),
            valueObjGet = x => x.nickName,
            valueObjSet = (x, v) => x.nickName = (string)v,
            editType = DataEditType.Text,
        };

        public static SortTitle SortByYearAvailable = new SortTitle()
        {
            name = "登场年",
            width = 2.00f,
            valueStrGetCall = x => x.appearance.ToString(),
            valueSortFunc = (a, b) => a.appearance.CompareTo(b.appearance),
            valueObjGet = x => x.appearance,
            valueObjSet = (x, v) => x.appearance = (int)v,
            editType = DataEditType.IntCalculator,
            minValue = 0,
        };

        public static SortTitle SortByIsValid = new SortTitle()
        {
            name = "登场",
            width = 2.00f,
            valueStrGetCall = x => x.IsValid ? "○" : "✕",
            valueSortFunc = (a, b) => a.IsValid.CompareTo(b.IsValid),
            valueObjGet = x => x.IsValid,
            valueObjSet = null,
        };

        public static SortTitle SortByBeFinded = new SortTitle()
        {
            name = "已发现",
            width = 2.00f,
            valueStrGetCall = x => x.beFinded ? "○" : "✕",
            valueSortFunc = (a, b) => a.beFinded.CompareTo(b.beFinded),
            valueObjGet = x => x.beFinded,
            valueObjSet = null,
        };

        public static SortTitle SortByYearBorn = new SortTitle()
        {
            name = "出生年",
            width = 2.00f,
            valueStrGetCall = x => x.yearBorn.ToString(),
            valueSortFunc = (a, b) => a.yearBorn.CompareTo(b.yearBorn),
            valueObjGet = x => x.yearBorn,
            valueObjSet = (x, v) => x.yearBorn = (int)v,
            editType = DataEditType.IntCalculator,
            minValue = 0,
        };

        public static SortTitle SortByYearDead = new SortTitle()
        {
            name = "死亡年",
            width = 2.00f,
            valueStrGetCall = x => x.yearDead.ToString(),
            valueSortFunc = (a, b) => a.yearDead.CompareTo(b.yearDead),
            valueObjGet = x => x.yearDead,
            valueObjSet = (x, v) => x.yearDead = (int)v,
            editType = DataEditType.IntCalculator,
            minValue = 0,
        };

        public static SortTitle SortByCompatibility = new SortTitle()
        {
            name = "相性",
            width = 2.00f,
            valueStrGetCall = x => x.compatibility.ToString(),
            valueSortFunc = (a, b) => a.compatibility.CompareTo(b.compatibility),
            valueObjGet = x => x.compatibility,
            valueObjSet = (x, v) => x.compatibility = (int)v,
            editType = DataEditType.IntCalculator,
            minValue = 0,
            maxValue = 255,
        };

        public static SortTitle SortByState = new SortTitle()
        {
            name = "身份",
            width = 2.80f,
            valueStrGetCall = x =>
            {
                if (x == null) return "未知";
                switch (x.state)
                {
                    case 1: return "君主";
                    case 2: return "都督";
                    case 3: return "太守";
                    case 4: return "一般";
                    case 5: return "在野";
                    case 6: return "俘虏";
                    case 7: return "未登场";
                    case 8: return "未发现";
                    case 9: return "死亡";
                    default: return x.state.ToString();
                }
            },
            valueSortFunc = (a, b) => a.state.CompareTo(b.state),
            valueObjGet = x => x.state,
            // 主公（君主）身份不允许直接修改，需先在势力编辑中删除对应势力
            valueObjSet = (x, v) =>
            {
                if (x.IsGovernor)
                {
                    Sango.Log.Warning("君主身份不可修改,需先在势力页删除其势力");
                    return;
                }
                x.state = (int)v;
            },
            // 编辑前拦截：君主不允许修改身份
            canSetCall = x => x != null && !x.IsGovernor,
            editType = DataEditType.IntDropdown,
            dataSetType = DataSetType.Custom,
            customData = DataEditPresetOptions.PersonStateOptions,
        };

        public static SortTitle SortByIsCityLeader = new SortTitle()
        {
            name = "太守",
            width = 2.00f,
            valueStrGetCall = x =>
            {
                if (x.BelongCity == null)
                    return "✕";
                return x == x.BelongCity.Leader ? "○" : "✕";
            },
            valueSortFunc = (a, b) =>
            {
                bool aIsLeader = a.BelongCity != null && a == a.BelongCity.Leader;
                bool bIsLeader = b.BelongCity != null && b == b.BelongCity.Leader;
                return bIsLeader.CompareTo(aIsLeader);
            },
            valueObjGet = null,
            valueObjSet = null,
        };

        public static SortTitle SortByIsCounsellor = new SortTitle()
        {
            name = "军师",
            width = 2.00f,
            valueStrGetCall = x =>
            {
                if (x.BelongForce == null)
                    return "✕";
                return x == x.BelongForce.mCounsellor ? "○" : "✕";
            },
            valueSortFunc = (a, b) =>
            {
                bool aIsCounsellor = a.BelongForce != null && a == a.BelongForce.mCounsellor;
                bool bIsCounsellor = b.BelongForce != null && b == b.BelongForce.mCounsellor;
                return bIsCounsellor.CompareTo(aIsCounsellor);
            },
            valueObjGet = null,
            valueObjSet = null,
        };

        public static SortTitle SortByStamina = new SortTitle()
        {
            name = "体力",
            width = 2.00f,
            valueStrGetCall = x => x.stamina.ToString(),
            valueSortFunc = (a, b) => a.stamina.CompareTo(b.stamina),
            valueObjGet = x => x.stamina,
            valueObjSet = (x, v) => x.stamina = (int)v,
        };

        /// <summary>伤病等级名称（0=健康 / 1=轻伤 / 2=中伤 / 3=重伤）</summary>
        private static readonly string[] s_injuryLevelNames = { "健康", "轻伤", "中伤", "重伤" };

        /// <summary>伤病等级的显示名；越界一律按"健康"处理</summary>
        public static string GetInjuryLevelName(int injuryLevel)
        {
            if (injuryLevel < 0 || injuryLevel >= s_injuryLevelNames.Length) return s_injuryLevelNames[0];
            return s_injuryLevelNames[injuryLevel];
        }

        /// <summary>受伤时文字统一用的红色（单挑武将条 / 武将情报面板共用，避免两处色值走样）</summary>
        public static readonly Color InjuredTint = new Color(1f, 0.25f, 0.25f, 1f);

        /// <summary>伤病（健康 / 轻伤 / 中伤 / 重伤）。单挑与舌战都会往 person.injury 写值</summary>
        public static SortTitle SortByInjury = new SortTitle()
        {
            name = "伤病",
            width = 2.00f,
            valueStrGetCall = x => GetInjuryLevelName(x != null ? x.injury : 0),
            valueSortFunc = (a, b) => a.injury.CompareTo(b.injury),
            valueObjGet = x => x.injury,
            valueObjSet = (x, v) => x.injury = (int)v,
        };

        // 性格（小写！！！）
        public static SortTitle SortByPersonality = new SortTitle()
        {
            name = "性格",
            width = 2.00f,
            valueStrGetCall = x => x == null || x.mPersonality == null ? "—" : x.mPersonality.Name,
            valueSortFunc = (a, b) =>
            {
                string aName = a?.mPersonality?.Name ?? "";
                string bName = b?.mPersonality?.Name ?? "";
                return aName.CompareTo(bName);
            },
            valueObjGet = x => x.mPersonality,
            valueObjSet = (x, v) => x.mPersonality = (Personality)v,
            editType = DataEditType.IntDropdown,
            dataSetType = DataSetType.Personality,
        };

        public static SortTitle SortByOfficial = new SortTitle()
        {
            name = "官职",
            width = 3.20f,
            valueStrGetCall = x => x.Official?.Name,
            valueSortFunc = (a, b) => SangoObject.Compare(a.Official, b.Official),
            valueObjGet = x => x.Official,
            valueObjSet = (x, v) => x.Official = (Official)v,
            editType = DataEditType.IntDropdown,
            dataSetType = DataSetType.Official,
        };

        public static SortTitle SortByCost = new SortTitle()
        {
            name = "俸禄",
            width = 3.20f,
            valueStrGetCall = x => (x.Official?.cost ?? 5).ToString(),
            valueSortFunc = (a, b) => SangoObject.Compare(a.Official, b.Official),
            valueObjGet = x => x.Official?.cost ?? 5,
            valueObjSet = null,
        };

        public static SortTitle SortByFather = new SortTitle()
        {
            isNameColumn = true,        // 名字列：显示父亲名，宽度按剧本参数"名字最大支持字数"计算(1.05×字数)
            name = "父亲",
            width = 2.40f,
            valueStrGetCall = x => x == null || x.Father == null ? " " : x.Father.Name,
            valueSortFunc = (a, b) => SangoObject.Compare(a?.Father, b?.Father),
            valueObjGet = x => x.Father,
            valueObjSet = (x, v) => x.Father = (Person)v,
            editType = DataEditType.Object,
            dataSetType = DataSetType.Person,
        };

        public static SortTitle SortByMother = new SortTitle()
        {
            isNameColumn = true,        // 名字列：显示母亲名，宽度按剧本参数"名字最大支持字数"计算(1.05×字数)
            name = "母亲",
            width = 2.40f,
            valueStrGetCall = x => x == null || x.Mother == null ? " " : x.Mother.Name,
            valueSortFunc = (a, b) => SangoObject.Compare(a?.Mother, b?.Mother),
            valueObjGet = x => x.Mother,
            valueObjSet = (x, v) => x.Mother = (Person)v,
            editType = DataEditType.Object,
            dataSetType = DataSetType.Person,
        };

        public static SortTitle SortByBrother = new SortTitle()
        {
            name = "兄弟",
            width = 7.20f,
            valueStrGetCall = x =>
            {
                if (x == null) return " ";
                if (x.BrotherList == null || x.BrotherList.Count == 0) return " ";

                var names = new System.Collections.Generic.List<string>();
                foreach (Person brother in x.BrotherList)
                {
                    if (brother != null) names.Add(brother.Name);
                }
                return names.Count == 0 ? " " : string.Join("，", names);
            },
            valueSortFunc = (a, b) =>
            {
                if (a.BrotherList != null && b.BrotherList != null)
                {
                    return a.BrotherList.Count.CompareTo(b.BrotherList.Count);
                }

                if (a.BrotherList != null)
                    return 1;

                if (b.BrotherList != null)
                    return -1;

                return 0;
            },
            valueObjGet = null,
            valueObjSet = null,
        };

        public static SortTitle SortBySpouse = new SortTitle()
        {
            name = "配偶",
            width = 7.20f,
            valueStrGetCall = x =>
            {
                if (x == null) return " ";
                if (x.SpouseList == null || x.SpouseList.Count == 0) return " ";

                var names = new System.Collections.Generic.List<string>();
                foreach (Person spouse in x.SpouseList)
                {
                    if (spouse != null) names.Add(spouse.Name);
                }
                return names.Count == 0 ? " " : string.Join("，", names);
            },
            valueSortFunc = (a, b) =>
            {
                if (a.SpouseList != null && b.SpouseList != null)
                {
                    return a.SpouseList.Count.CompareTo(b.SpouseList.Count);
                }

                if (a.SpouseList != null)
                    return 1;

                if (b.SpouseList != null)
                    return -1;

                return 0;
            },
            valueObjGet = x => x.SpouseList,
            // 配偶修改走特殊接口：先解除原配偶关系，再建立新关系（维持一人最多被一人登记的约束）
            valueObjSet = (x, v) => SetPersonSpouseList(x, v),
            editType = DataEditType.SpouseListId,
            dataSetType = DataSetType.Person,
        };

        public static SortTitle SortByWork = new SortTitle()
        {
            name = "工作",
            width = 4.50f,
            valueStrGetCall = x => x.workingBuilding?.Name ?? "-",
            valueSortFunc = (a, b) => Building.Compare(a.workingBuilding, b.workingBuilding),
            valueObjGet = x => x.workingBuilding,
            valueObjSet = null,
        };

        public static SortTitle SortByUpgradeOffical = new SortTitle()
        {
            name = "可晋升",
            width = 2.00f,
            valueStrGetCall = x =>
            {
                return x.CanUpgradeOfficial ? "○" : "✕";
            },
            valueSortFunc = (a, b) =>
            {
                return a.CanUpgradeOfficial.CompareTo(b.CanUpgradeOfficial);
            },
            valueObjGet = x => x.CanUpgradeOfficial,
            valueObjSet = null,
        };


        public static List<ObjectSortTitle> DefaultSortList = new List<ObjectSortTitle>
        {
            SortByName,
            SortByBelongCity,
            SortByState,
            SortByLoyalty,
            SortByMerit,
            SortByLevel,
        };

        /// <summary>
        /// 义理排序标题（按武将的义理对象显示与排序，下拉从剧本义理集合中选值修改）
        /// </summary>
        public static SortTitle SortByArgumentation = new SortTitle()
        {
            name = "义理",
            width = 2.00f,
            valueStrGetCall = x => x == null || x.mArgumentation == null ? "—" : x.mArgumentation.Name,
            valueSortFunc = (a, b) => SangoObject.Compare(a == null ? null : a.mArgumentation, b == null ? null : b.mArgumentation),
            valueObjGet = x => x == null ? null : x.mArgumentation,
            valueObjSet = (x, v) => x.mArgumentation = v as Argumentation,
            editType = DataEditType.IntDropdown,
            dataSetType = DataSetType.Argumentation,
        };

        /// <summary>
        /// 出生州排序标题（出生州保存州Id，显示与下拉均通过当前剧本的州集合解析）
        /// </summary>
        public static SortTitle SortByBirthplace = new SortTitle()
        {
            name = "出生州",
            width = 3.00f,
            valueStrGetCall = x => GetBirthplaceProvinceName(x),
            valueSortFunc = (a, b) =>
            {
                int aId = a == null ? 0 : a.birthplace;
                int bId = b == null ? 0 : b.birthplace;
                return aId.CompareTo(bId);
            },
            valueObjGet = x => GetBirthplaceProvince(x),
            valueObjSet = (x, v) => x.birthplace = v is Province ? ((Province)v).Id : 0,
            editType = DataEditType.IntDropdown,
            dataSetType = DataSetType.Province,
        };

        /// <summary>
        /// 厌恶武将排序标题（列表显示姓名，修改方式未定，暂不支持编辑）
        /// </summary>
        public static SortTitle SortBymHatePerson = new SortTitle()
        {
            name = "厌恶武将",
            width = 8.00f,
            alignment = (int)TextAnchor.MiddleLeft,
            valueStrGetCall = x => GetPersonListText(x == null ? null : x.HatePersonList),
            valueSortFunc = (a, b) => CompareListCount(a == null ? null : a.HatePersonList, b == null ? null : b.HatePersonList),
            valueObjGet = null,
            valueObjSet = null,
        };

        /// <summary>
        /// 喜爱武将排序标题（列表显示姓名，修改方式未定，暂不支持编辑）
        /// </summary>
        public static SortTitle SortByLikePerson = new SortTitle()
        {
            name = "喜爱武将",
            width = 8.00f,
            alignment = (int)TextAnchor.MiddleLeft,
            valueStrGetCall = x => GetPersonListText(x == null ? null : x.LikePersonList),
            valueSortFunc = (a, b) => CompareListCount(a == null ? null : a.LikePersonList, b == null ? null : b.LikePersonList),
            valueObjGet = null,
            valueObjSet = null,
        };

        /// <summary>
        /// 道具排序标题（按道具栏总数量排序，显示每类道具名x数量，修改方式未定，暂不支持编辑）
        /// </summary>
        public static SortTitle SortByItem = new SortTitle()
        {
            name = "道具",
            width = 8.00f,
            alignment = (int)TextAnchor.MiddleLeft,
            valueStrGetCall = x => x == null ? "—" : GetItemStoreText(x.itemStore),
            valueSortFunc = (a, b) =>
            {
                int aCount = a == null || a.itemStore == null ? 0 : a.itemStore.TotalNumber;
                int bCount = b == null || b.itemStore == null ? 0 : b.itemStore.TotalNumber;
                return aCount.CompareTo(bCount);
            },
            valueObjGet = null,
            valueObjSet = null,
        };

        /// <summary>
        /// 武器排序标题（显示装备的武器名，装备修改方式未定，暂不支持编辑）
        /// </summary>
        public static SortTitle SortByEquippedWeapon = new SortTitle()
        {
            name = "武器",
            width = 6.60f,
            valueStrGetCall = x => x == null || x.EquippedWeapon == null ? "—" : x.EquippedWeapon.Name,
            valueSortFunc = (a, b) => SangoObject.Compare(a == null ? null : a.EquippedWeapon, b == null ? null : b.EquippedWeapon),
            valueObjGet = x => x == null ? null : x.EquippedWeapon,
            valueObjSet = null,
        };

        /// <summary>
        /// 马匹排序标题（显示装备的马名，装备修改方式未定，暂不支持编辑）
        /// </summary>
        public static SortTitle SortByEquippedHorse = new SortTitle()
        {
            name = "马匹",
            width = 6.60f,
            valueStrGetCall = x => x == null || x.EquippedHorse == null ? "—" : x.EquippedHorse.Name,
            valueSortFunc = (a, b) => SangoObject.Compare(a == null ? null : a.EquippedHorse, b == null ? null : b.EquippedHorse),
            valueObjGet = x => x == null ? null : x.EquippedHorse,
            valueObjSet = null,
        };

        /// <summary>
        /// 铠甲排序标题（显示装备的铠甲名，装备修改方式未定，暂不支持编辑）
        /// </summary>
        public static SortTitle SortByEquippedArmor = new SortTitle()
        {
            name = "铠甲",
            width = 6.60f,
            valueStrGetCall = x => x == null || x.EquippedArmor == null ? "—" : x.EquippedArmor.Name,
            valueSortFunc = (a, b) => SangoObject.Compare(a == null ? null : a.EquippedArmor, b == null ? null : b.EquippedArmor),
            valueObjGet = x => x == null ? null : x.EquippedArmor,
            valueObjSet = null,
        };

        /// <summary>
        /// 宝物排序标题（显示装备的宝物名，装备修改方式未定，暂不支持编辑）。
        /// 与武器 / 铠甲 / 马匹列同一套口径，只读展示，不参与编辑。
        /// </summary>
        public static SortTitle SortByEquippedTreasure = new SortTitle()
        {
            name = "宝物",
            width = 6.60f,
            valueStrGetCall = x => x == null || x.EquippedTreasure == null ? "—" : x.EquippedTreasure.Name,
            valueSortFunc = (a, b) => SangoObject.Compare(a == null ? null : a.EquippedTreasure, b == null ? null : b.EquippedTreasure),
            valueObjGet = x => x == null ? null : x.EquippedTreasure,
            valueObjSet = null,
        };

        /// <summary>
        /// 理想排序标题（按理想值显示数字并排序，选项文本映射未定，暂不支持编辑）
        /// </summary>
        public static SortTitle SortByIdeal = new SortTitle()
        {
            name = "理想",
            width = 2.00f,
            valueStrGetCall = x => x == null ? "—" : x.ideal.ToString(),
            valueSortFunc = (a, b) => (a == null ? 0 : a.ideal).CompareTo(b == null ? 0 : b.ideal),
            valueObjGet = x => x == null ? 0 : x.ideal,
            valueObjSet = null,
        };

        /// <summary>
        /// 才干排序标题（按才干值显示数字并排序，选项文本映射未定，暂不支持编辑）
        /// </summary>
        public static SortTitle SortByTalent = new SortTitle()
        {
            name = "才干",
            width = 2.00f,
            valueStrGetCall = x => x == null ? "—" : x.talent.ToString(),
            valueSortFunc = (a, b) => (a == null ? 0 : a.talent).CompareTo(b == null ? 0 : b.talent),
            valueObjGet = x => x == null ? 0 : x.talent,
            valueObjSet = null,
        };

        /// <summary>
        /// 语气排序标题（按语气值显示数字并排序，选项文本映射未定，暂不支持编辑）
        /// </summary>
        public static SortTitle SortByTone = new SortTitle()
        {
            name = "语气",
            width = 2.00f,
            valueStrGetCall = x => x == null ? "—" : x.tone.ToString(),
            valueSortFunc = (a, b) => (a == null ? 0 : a.tone).CompareTo(b == null ? 0 : b.tone),
            valueObjGet = x => x == null ? 0 : x.tone,
            valueObjSet = null,
        };

        /// <summary>
        /// 声音排序标题（按音声值显示对应语音名，下拉按音声选项修改）
        /// </summary>
        public static SortTitle SortByVoice = new SortTitle()
        {
            name = "声音",
            width = 3.00f,
            valueStrGetCall = x => x == null ? "—" : GetVoiceName(x.voice),
            valueSortFunc = (a, b) => (a == null ? 0 : a.voice).CompareTo(b == null ? 0 : b.voice),
            valueObjGet = x => x == null ? 0 : x.voice,
            valueObjSet = (x, v) => x.voice = (int)v,
            editType = DataEditType.IntDropdown,
            dataSetType = DataSetType.Custom,
            customData = DataEditPresetOptions.VoiceOptions,
        };

        /// <summary>
        /// 立绘排序标题（显示立绘id字符串，修改方式未定，暂不支持编辑）
        /// </summary>
        public static SortTitle SortByImage = new SortTitle()
        {
            name = "立绘",
            width = 8.00f,
            alignment = (int)TextAnchor.MiddleLeft,
            valueStrGetCall = x => x == null || string.IsNullOrEmpty(x.image) ? "—" : x.image,
            valueSortFunc = (a, b) =>
            {
                string aStr = a == null ? string.Empty : (a.image ?? string.Empty);
                string bStr = b == null ? string.Empty : (b.image ?? string.Empty);
                return aStr.CompareTo(bStr);
            },
            valueObjGet = x => x == null ? null : x.image,
            valueObjSet = (x, v) => x.image = (string)v,
            editType = DataEditType.Text,
        };

        /// <summary>
        /// 老年立绘排序标题（显示老年立绘id字符串，修改方式未定，暂不支持编辑）
        /// </summary>
        public static SortTitle SortByImageOld = new SortTitle()
        {
            name = "老年立绘",
            width = 8.00f,
            alignment = (int)TextAnchor.MiddleLeft,
            valueStrGetCall = x => x == null || string.IsNullOrEmpty(x.image_old) ? "—" : x.image_old,
            valueSortFunc = (a, b) =>
            {
                string aStr = a == null ? string.Empty : (a.image_old ?? string.Empty);
                string bStr = b == null ? string.Empty : (b.image_old ?? string.Empty);
                return aStr.CompareTo(bStr);
            },
            valueObjGet = x => x == null ? null : x.image_old,
            valueObjSet = (x, v) => x.image_old = (string)v,
            editType = DataEditType.Text,
        };

        /// <summary>
        /// 头像排序标题（按头像id显示并排序，点击后通过头像选择窗口修改）
        /// </summary>
        public static SortTitle SortByHeadIconID = new SortTitle()
        {
            name = "头像",
            width = 2.00f,
            valueStrGetCall = x => x == null ? "—" : x.headIconID.ToString(),
            valueSortFunc = (a, b) => (a == null ? 0 : a.headIconID).CompareTo(b == null ? 0 : b.headIconID),
            valueObjGet = x => x == null ? 0 : x.headIconID,
            valueObjSet = (x, v) => x.headIconID = (int)v,
            editType = DataEditType.HeadIcon,
        };

        // ==================== 排序标题辅助方法 ====================

        /// <summary>
        /// 获取武将出生州（州）对象
        /// 出生州字段保存州Id，读取时从当前剧本CommonData的州集合按Id获取
        /// </summary>
        /// <param name="person">武将对象</param>
        /// <returns>州对象，未设置或获取失败时为null</returns>
        private static Province GetBirthplaceProvince(Person person)
        {
            if (person == null || person.birthplace <= 0) return null;
            Scenario scenario = Scenario.Cur;
            if (scenario == null || scenario.CommonData == null) return null;
            return scenario.CommonData.Provinces.Get(person.birthplace);
        }

        /// <summary>
        /// 获取武将出生州的显示名称
        /// </summary>
        /// <param name="person">武将对象</param>
        /// <returns>州名；未设置时返回—，解析失败时返回州Id数字</returns>
        private static string GetBirthplaceProvinceName(Person person)
        {
            if (person == null || person.birthplace <= 0) return "—";
            Province province = GetBirthplaceProvince(person);
            if (province != null) return province.Name;
            return person.birthplace.ToString();
        }

        /// <summary>
        /// 生成人物列表（喜爱/厌恶武将等）的显示文本，名称以顿号分隔
        /// </summary>
        /// <param name="list">人物对象列表</param>
        /// <returns>显示文本，空列表返回—</returns>
        private static string GetPersonListText(SangoObjectList<Person> list)
        {
            if (list == null || list.Count == 0) return "—";
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < list.Count; i++)
            {
                Person p = list[i];
                if (p == null) continue;
                if (sb.Length > 0) sb.Append("，");
                sb.Append(p.Name);
            }
            return sb.Length == 0 ? "—" : sb.ToString();
        }

        /// <summary>
        /// 比较两个人物列表的长度（用于列表列排序）
        /// </summary>
        /// <param name="a">列表a</param>
        /// <param name="b">列表b</param>
        /// <returns>比较结果</returns>
        private static int CompareListCount(SangoObjectList<Person> a, SangoObjectList<Person> b)
        {
            int aCount = a == null ? 0 : a.Count;
            int bCount = b == null ? 0 : b.Count;
            return aCount.CompareTo(bCount);
        }

        /// <summary>
        /// 生成道具栏显示文本（每类道具名x数量，顿号分隔）
        /// 道具栏按道具类型的storeKind存储数量，名称需到当前剧本CommonData的道具类型集中按storeKind匹配
        /// </summary>
        /// <param name="itemStore">道具栏</param>
        /// <returns>显示文本，空道具栏返回—</returns>
        private static string GetItemStoreText(ItemStore itemStore)
        {
            if (itemStore == null || itemStore.Items == null || itemStore.Items.Count == 0)
                return "—";
            Scenario scenario = Scenario.Cur;
            StringBuilder sb = new StringBuilder();
            foreach (KeyValuePair<int, int> kv in itemStore.Items)
            {
                int number = kv.Value;
                if (number <= 0) continue;
                string itemName = null;
                if (scenario != null && scenario.CommonData != null)
                {
                    ItemType itemType = scenario.CommonData.ItemTypes.Find(t => t != null && t.storeKind == kv.Key);
                    if (itemType != null) itemName = itemType.Name;
                }
                if (string.IsNullOrEmpty(itemName)) itemName = kv.Key.ToString();
                if (sb.Length > 0) sb.Append("，");
                sb.Append(itemName);
                if (number > 1) sb.Append("x").Append(number);
            }
            return sb.Length == 0 ? "—" : sb.ToString();
        }

        /// <summary>
        /// 获取音声值对应的显示名称
        /// 取值与GameMedia.PlayPersonSay中的语音映射保持一致：
        /// 0男鲁莽、1男刚胆、2男冷静、3男小心、4女刚胆、5女冷静、6吕布、7诸葛亮
        /// </summary>
        /// <param name="voice">音声值</param>
        /// <returns>音声显示名称，未知值直接返回数字</returns>
        private static string GetVoiceName(int voice)
        {
            switch (voice)
            {
                case 0: return "男鲁莽";
                case 1: return "男刚胆";
                case 2: return "男冷静";
                case 3: return "男小心";
                case 4: return "女刚胆";
                case 5: return "女冷静";
                case 6: return "吕布";
                case 7: return "诸葛亮";
                default: return voice.ToString();
            }
        }


    }

}
