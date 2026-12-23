using System.Collections.Generic;
using System.Numerics;
using UnityEngine;

namespace Sango.Core.Player
{
    /// <summary>
    /// 玩家消息系统
    /// 负责管理和处理游戏中的消息，包括文本消息和人物消息
    /// </summary>
    [GameSystem]
    public class PlayerMessage : GameSystem
    {
        /// <summary>
        /// 文本消息回调委托
        /// </summary>
        /// <param name="msg">文本消息对象</param>
        /// <param name="message">消息系统实例</param>
        public delegate void PlayerTextMessageCallback(TextMessage msg, PlayerMessage message);

        /// <summary>
        /// 人物消息回调委托
        /// </summary>
        /// <param name="msg">人物消息对象</param>
        /// <param name="message">消息系统实例</param>
        public delegate void PlayerPersonMessageCallback(PersonMessage msg, PlayerMessage message);

        /// <summary>
        /// 最大消息保存数量
        /// </summary>
        private int maxSaveCount = 100;

        /// <summary>
        /// 消息窗口名称
        /// </summary>
        private string windowName = "window_player_message";

        /// <summary>
        /// 是否是新的一天
        /// 用于标记是否需要在消息中添加日期信息
        /// </summary>
        private bool newDay = true;

        /// <summary>
        /// 消息系统单例实例
        /// </summary>
        private static PlayerMessage Instance;

        /// <summary>
        /// 窗口可见性变化回调
        /// </summary>
        public System.Action<bool> onVisibleChange;

        /// <summary>
        /// 文本消息类
        /// 用于存储游戏中的文本消息，包含消息内容、关联势力、坐标位置和日期信息
        /// </summary>
        public class TextMessage
        {
            /// <summary>
            /// 消息文本内容
            /// </summary>
            public string text;

            /// <summary>
            /// 关联的势力
            /// </summary>
            public Force force;

            /// <summary>
            /// 消息关联的X坐标
            /// </summary>
            public int x;

            /// <summary>
            /// 消息关联的Y坐标
            /// </summary>
            public int y;

            /// <summary>
            /// 消息发生的年份
            /// </summary>
            public int year;

            /// <summary>
            /// 消息发生的月份
            /// </summary>
            public int month;

            /// <summary>
            /// 消息发生的日期
            /// </summary>
            public int day;
        }

        /// <summary>
        /// 人物消息类
        /// 用于存储游戏中与人物相关的消息，包含消息内容和关联人物
        /// </summary>
        public class PersonMessage
        {
            /// <summary>
            /// 关联的人物
            /// </summary>
            public Person person;

            /// <summary>
            /// 消息文本内容
            /// </summary>
            public string text;
        }

        /// <summary>
        /// 文本消息列表
        /// </summary>
        public List<TextMessage> textMessages = new List<TextMessage>();

        /// <summary>
        /// 人物消息列表
        /// </summary>
        public List<PersonMessage> personMessages = new List<PersonMessage>();

        /// <summary>
        /// 游戏场景实例
        /// </summary>
        private Scenario scenario;

        /// <summary>
        /// 文本消息添加回调
        /// 当添加新的文本消息时触发
        /// </summary>
        public PlayerTextMessageCallback onTextMessageAdd;

        /// <summary>
        /// 人物消息添加回调
        /// 当添加新的人物消息时触发
        /// </summary>
        public PlayerPersonMessageCallback onPersonMessageAdd;

        /// <summary>
        /// 清空消息数据（读档 / 回主菜单时调用）。
        ///
        /// 只清数据、不管退订——退订交给本系统自身的生命周期
        /// （GameSystemManager.Done → OnDestroy），避免两处都退订互相干扰。
        /// </summary>
        public void ClearMessages()
        {
            textMessages.Clear();
            personMessages.Clear();
            newDay = true;
            scenario = null;
        }

        /// <summary>
        /// 系统初始化方法
        /// 注册游戏事件监听
        /// </summary>
        public override void Init()
        {
            GameEvent.OnScenarioInit += OnScenarioInit;
            GameEvent.OnDayUpdate += OnDayUpdate;
            GameEvent.OnScenarioStart += OnScenarioStart;
            GameEvent.OnScenarioEnd += OnScenarioEnd;
            GameEvent.OnDiscoverEnemyTroop += OnDiscoverEnemyTroop;
            GameEvent.OnBuildingComplete += OnBuildingComplete;
            GameEvent.OnBuildingUpgradeComplete += OnBuildingUpgradeComplete;
            GameEvent.OnPersonChangeBelongCity += OnPersonChangeCityComplete;
            GameEvent.OnCityFall += OnCityFall;
            GameEvent.OnPersonEscape += OnPersonEscape;
            GameEvent.OnPersonRelease += OnPersonRelease;
            GameEvent.OnPersonExecute += OnPersonExecute;
            GameEvent.OnPersonLevelUp += OnPersonLevelUp;
            GameEvent.OnPersonInjury += OnPersonInjury;
            GameEvent.OnPersonUpgradeOfficial += OnPersonUpgradeOfficial;
            GameEvent.OnPersonDied += OnPersonDied;
            GameEvent.OnForceFall += OnForceFall;
            GameEvent.OnPersonSeekOfficeAccepted += OnPersonSeekOfficeAccepted;
        }

        /// <summary>
        /// 系统清理方法
        /// 移除游戏事件监听
        /// </summary>
        public override void Clear()
        {
            GameEvent.OnScenarioInit -= OnScenarioInit;
            GameEvent.OnDayUpdate -= OnDayUpdate;
            GameEvent.OnScenarioStart -= OnScenarioStart;
            GameEvent.OnScenarioEnd -= OnScenarioEnd;
            GameEvent.OnDiscoverEnemyTroop -= OnDiscoverEnemyTroop;
            GameEvent.OnBuildingComplete -= OnBuildingComplete;
            GameEvent.OnBuildingUpgradeComplete -= OnBuildingUpgradeComplete;
            GameEvent.OnPersonChangeBelongCity -= OnPersonChangeCityComplete;
            GameEvent.OnCityFall -= OnCityFall;
            GameEvent.OnPersonEscape -= OnPersonEscape;
            GameEvent.OnPersonRelease -= OnPersonRelease;
            GameEvent.OnPersonExecute -= OnPersonExecute;
            GameEvent.OnPersonLevelUp -= OnPersonLevelUp;
            GameEvent.OnPersonInjury -= OnPersonInjury;
            GameEvent.OnPersonUpgradeOfficial -= OnPersonUpgradeOfficial;
            GameEvent.OnPersonDied -= OnPersonDied;
            GameEvent.OnForceFall -= OnForceFall;
            GameEvent.OnPersonSeekOfficeAccepted -= OnPersonSeekOfficeAccepted;
        }

        /// <summary>
        /// 场景开始时的回调
        /// 打开消息窗口
        /// </summary>
        /// <param name="scenario">游戏场景实例</param>
        private void OnScenarioStart(Scenario scenario)
        {
            Window.Instance.Open(windowName);
        }

        /// <summary>
        /// 场景结束时的回调
        /// 关闭消息窗口
        /// </summary>
        /// <param name="scenario">游戏场景实例</param>
        private void OnScenarioEnd(Scenario scenario)
        {

            Window.Instance.Close(windowName);
        }

        /// <summary>
        /// 设置消息窗口的可见性
        /// </summary>
        /// <param name="b">是否可见</param>
        public void SetVisible(bool b)
        {
            Window.Instance.SetVisible(windowName, b);
        }

        /// <summary>
        /// 日期更新时的回调
        /// 标记为新的一天，以便在消息中添加日期信息
        /// </summary>
        /// <param name="scenario">游戏场景实例</param>
        private void OnDayUpdate(Scenario scenario)
        {
            newDay = true;
        }

        /// <summary>
        /// 场景初始化时的回调
        /// 清空消息列表，更新场景引用和单例实例
        /// </summary>
        /// <param name="scenario">游戏场景实例</param>
        private void OnScenarioInit(Scenario scenario)
        {
            textMessages.Clear();
            personMessages.Clear();
            this.scenario = scenario;
            // 更新实例
            Instance = GameSystem.GetSystem<PlayerMessage>();
        }

        /// <summary>
        /// 添加文本消息的内部方法
        /// 处理消息的创建、存储和回调触发
        /// </summary>
        /// <param name="text">消息文本内容</param>
        /// <param name="force">关联的势力</param>
        /// <param name="x">消息关联的X坐标</param>
        /// <param name="y">消息关联的Y坐标</param>
        private void _AddTextMessage(string text, Force force, int x, int y)
        {
            TextMessage message;
            if (textMessages == null)
            {
                return;
            }

            // 没有可用的剧本上下文时直接丢弃这条消息。
            //
            // 为什么会走到这里：读档 / 回主菜单的收尾流程（ScenarioLifecycle.BeginShutdown）
            // 会先执行 ClearMessages()（消息数据清空 + scenario 置空），随后才收剧本自身；
            // 而剧本收场时清场（部队释放俘虏等）仍会派发 OnPersonEscape 之类的事件回到本系统，
            // 此时既没有日期可记、也不该播消息音效。此处若继续访问 scenario.Info 就会抛空引用。
            // 另外开局前（OnScenarioInit 之前）事件也可能早于剧本就绪到达，同样需要拦住。
            if (scenario == null || scenario.Info == null)
            {
                return;
            }

            // 检查消息数量是否超过上限
            if (textMessages.Count >= maxSaveCount)
            {
                // 移除最旧的消息，重用消息对象
                message = textMessages[0];
                textMessages.RemoveAt(0);
                message.text = text;
                message.force = force;
                message.x = x; message.y = y;
            }
            else
            {
                // 创建新的消息对象
                message = new TextMessage()
                {
                    text = text,
                    force = force,
                    x = x,
                    y = y
                };
            }

            // 如果是新的一天，添加日期信息
            if (newDay)
            {
                message.year = scenario.Info.year;
                message.month = scenario.Info.month;
                message.day = scenario.Info.day;
                newDay = false;
            }
            else
            {
                message.year = 0;
            }
            GameMedia.Instance.PlaySfx(38);
            // 添加消息到列表并触发回调
            textMessages.Add(message);
            onTextMessageAdd?.Invoke(message, this);
        }

        /// <summary>
        /// 添加文本消息的静态方法
        /// 外部调用的入口点
        /// </summary>
        /// <param name="text">消息文本内容</param>
        /// <param name="force">关联的势力</param>
        /// <param name="x">消息关联的X坐标</param>
        /// <param name="y">消息关联的Y坐标</param>
        public static void AddTextMessage(string text, Force force, int x, int y)
        {
            // 消息系统尚未初始化（开局前 / 读档收场阶段）时静默丢弃，
            // 避免 _AddTextMessage 是实例方法而在 Instance 为空时抛空引用。
            if (Instance == null)
                return;

            Instance._AddTextMessage(text, force, x, y);
        }

        /// <summary>
        /// 添加人物消息的内部方法
        /// 处理消息的创建、存储和回调触发
        /// </summary>
        /// <param name="text">消息文本内容</param>
        /// <param name="person">关联的人物</param>
        private void _AddPersonMessage(string text, Person person)
        {
            PersonMessage message;
            // 检查消息数量是否超过上限
            if (personMessages.Count >= maxSaveCount)
            {
                // 移除最旧的消息，重用消息对象
                message = personMessages[0];
                personMessages.RemoveAt(0);
                message.text = text;
                message.person = person;
            }
            else
            {
                // 创建新的消息对象
                message = new PersonMessage()
                {
                    text = text,
                    person = person,
                };
            }
            // 添加消息到列表并触发回调
            personMessages.Add(message);
            onPersonMessageAdd?.Invoke(message, this);
        }

        /// <summary>
        /// 添加人物消息的静态方法
        /// 外部调用的入口点
        /// </summary>
        /// <param name="text">消息文本内容</param>
        /// <param name="person">关联的人物</param>
        public static void AddPersonMessage(string text, Person person)
        {
            // 与 AddTextMessage 保持同一口径：消息系统未初始化（开局前 / 读档收场）时静默丢弃，
            // 避免月结算等自动流程在 Instance 为空时抛空引用。
            if (Instance == null || person == null)
                return;

            Instance._AddPersonMessage(text, person);
        }

        /// <summary>
        /// 【求仕】在野武将入仕成功后的播报。
        ///
        /// 口径（设计稿 §5.2 / §5.3）：
        ///   · 玩家势力：必报「慕名来投」；
        ///   · 其它势力：普通武将只写日志（由 PersonSeekOffice 负责），仅名士播报一行，避免刷屏。
        /// </summary>
        /// <param name="person">入仕武将</param>
        /// <param name="force">目标势力</param>
        /// <param name="city">接收城</param>
        void OnPersonSeekOfficeAccepted(Person person, Force force, City city)
        {
            if (person == null || force == null || city == null)
                return;

            if (FogIntel.IsActive && !FogIntel.IsEditorBypass
                && !FogIntel.IsPlayerOrAlly(city.BelongForce) && !FogIntel.CanSeeCityDetail(city))
                return;

            if (force.IsPlayer)
            {
                AddTextMessage($"【求仕】{person.ColorName}慕名来投，已加入{force.ColorName}。",
                    force, city.x, city.y);
                return;
            }

            ScenarioVariables variables = scenario != null ? scenario.Variables : null;
            int threshold = variables != null ? variables.seekOfficeFamousThreshold : 80;
            if (PersonSeekOfficeRules.IsFamous(person, threshold))
            {
                AddTextMessage($"【求仕】{person.ColorName}投奔了{force.ColorName}。",
                    force, city.x, city.y);
            }
        }

        /// <summary>
        /// 发现敌方部队事件处理方法
        /// </summary>
        /// <param name="force">发现方势力</param>
        /// <param name="targetCity">目标城池</param>
        /// <param name="troop">敌方部队</param>
        /// <param name="counsellor">军师</param>
        private void OnDiscoverEnemyTroop(Force force, City targetCity, Troop troop, Person counsellor)
        {
            if (counsellor != null && force.IsCurPlayer)
            {
                string message = $"敌军正在向我方{targetCity.ColorName}进军，还请主公早做准备！";
                _AddPersonMessage(message, counsellor);
            }
        }

        /// <summary>
        /// 建筑建造完成事件处理方法
        /// </summary>
        /// <param name="building">完成的建筑</param>
        /// <param name="builders">建造者</param>
        private void OnBuildingComplete(Building building, SangoObjectList<Person> builders)
        {
            if (building.IsCurPlayer)
            {
                string message = $"我军在{building.BelongCity.ColorName}成功建造了{building.Name}！";
                _AddTextMessage(message, building.BelongForce, building.x, building.y);
            }
        }

        /// <summary>
        /// 建筑升级完成事件处理方法
        /// </summary>
        /// <param name="building">升级的建筑</param>
        /// <param name="builders">升级者</param>
        private void OnBuildingUpgradeComplete(Building building, SangoObjectList<Person> builders)
        {
            if (building.IsCurPlayer)
            {
                string message = $"我军在{building.BelongCity.ColorName}成功将{building.Name}升级完成！";
                _AddTextMessage(message, building.BelongForce, building.x, building.y);
            }
        }

        /// <summary>
        /// 武将转移成功事件处理方法
        /// </summary>
        /// <param name="person">转移的武将</param>
        /// <param name="fromBelongCity">来源城池</param>
        /// <param name="toCity">目标城池</param>
        private void OnPersonChangeCityComplete(Person person, City fromBelongCity, City toCity)
        {
            if (person.IsCurPlayer)
            {
                if (fromBelongCity == toCity)
                {
                    string message = $"{person?.ColorName}已经回到{toCity?.ColorName}！";
                    _AddTextMessage(message, person.BelongForce, toCity.x, toCity.y);
                }
                else
                {
                    string message = $"{person.ColorName}已成功从{fromBelongCity?.ColorName}转移到{toCity?.ColorName}！";
                    _AddTextMessage(message, person.BelongForce, toCity.x, toCity.y);
                }
            }
        }

        /// <summary>
        /// 城池攻陷事件处理方法
        /// </summary>
        /// <param name="city">被攻陷的城池</param>
        /// <param name="lastForce">原所属势力</param>
        /// <param name="troop">进攻部队</param>
        private void OnCityFall(City city, Force lastForce, Troop troop)
        {
            // 【修复】攻方部队主将脱编 / 缓存为空时 BelongForce 为 null，
            // 直接解引用 IsCurPlayer / ColorName 会空引用崩溃，这里跳过该条消息。
            Force attackForce = troop != null ? troop.BelongForce : null;
            if (attackForce == null)
                return;

            if (FogIntel.IsActive && !FogIntel.IsEditorBypass
                && !FogIntel.IsPlayerOrAlly(attackForce) && !FogIntel.IsPlayerOrAlly(lastForce)
                && FogIntel.GetCityVisibility(city) < FogVisibility.Visible)
                return;

            if (attackForce.IsPlayer || lastForce?.IsPlayer == true || city.Render?.IsEffectVisible() == true)
            {
                San11.San11Sound.Play(124); // 4ADEE8
                San11.San11Sound.Play(attackForce.IsPlayer ? 2 : lastForce?.IsPlayer == true ? 3 : -1);
            }

            bool isAttackCurPlayer = attackForce.IsCurPlayer;
            bool isDefendCurPlayer = lastForce?.IsCurPlayer ?? false;

            string message;
            if (isAttackCurPlayer)
            {
                message = $"我军成功攻陷了{city.ColorName}！";
                _AddTextMessage(message, attackForce, city.x, city.y);
            }
            else if (isDefendCurPlayer)
            {
                message = $"我方{city.ColorName}被{attackForce.ColorName}攻陷了！";
                _AddTextMessage(message, lastForce, city.x, city.y);
            }
            else
            {
                message = $"{city.ColorName}被{attackForce.ColorName}攻陷了！";
                _AddTextMessage(message, attackForce, city.x, city.y);
            }
        }

        /// <summary>
        /// 武将逃跑事件处理方法
        /// </summary>
        /// <param name="person">逃跑的武将</param>
        /// <param name="location">逃跑的位置</param>
        private void OnPersonEscape(Person person, SangoObject location)
        {
            // 检查俘虏是否为当前玩家势力
            bool isCaptiveCurPlayer = person.IsCurPlayer;

            // 检查执行方（关押方）是否为当前玩家势力
            bool isCaptorCurPlayer = false;
            if (location is City city)
            {
                isCaptorCurPlayer = city.IsCurPlayer;
            }
            else if (location is Troop troop)
            {
                isCaptorCurPlayer = troop.IsCurPlayer;
            }

            string message;
            if (isCaptiveCurPlayer)
            {
                message = $"{person.ColorName}成功逃脱了！";
                _AddTextMessage(message, person.BelongForce, 0, 0);
            }
            else if (isCaptorCurPlayer)
            {
                message = $"我方关押的{person.ColorName}逃跑了！";
                Force captorForce = location is City ? (location as City).BelongForce : (location as Troop).BelongForce;
                _AddTextMessage(message, captorForce, 0, 0);
            }
        }

        /// <summary>
        /// 俘虏被释放事件处理方法
        /// </summary>
        /// <param name="person">被释放的俘虏</param>
        /// <param name="releaseForce">释放方势力</param>
        private void OnPersonRelease(Person person, Force releaseForce)
        {
            // 【必须判空 —— 线上月度结算崩溃点】
            // Person.Escape 的第二个参数是宽类型 SangoObject，内部用 `sangoObject as Force`
            // 转成释放方再派发（Person.cs:3771）。调用方漏传、或传进来的不是 Force 时，
            // 这里拿到的就是 null，直接解引用会在 City.SettleCaptiveFood → City.OnMonthStart
            // → Scenario.OnMonthStart 这条链上抛 NullReferenceException，导致当月俸禄 / 兵粮
            // 结算整体中断（本方法行号 537 即截图的报错位置）。
            // 拿不到释放方就无法判断"是不是我方释放的"，这条播报只能跳过。
            if (person == null || releaseForce == null)
                return;

            // 检查俘虏是否为当前玩家势力
            bool isCaptiveCurPlayer = person.IsCurPlayer;
            // 检查释放方是否为当前玩家势力
            bool isReleaseCurPlayer = releaseForce.IsCurPlayer;

            string message;
            if (isCaptiveCurPlayer)
            {
                message = $"{person.ColorName}被{releaseForce.ColorName}释放了！";
                _AddTextMessage(message, person.BelongForce, 0, 0);
            }
            else if (isReleaseCurPlayer)
            {
                message = $"我方释放了{person.ColorName}！";
                _AddTextMessage(message, releaseForce, 0, 0);
            }
        }

        /// <summary>
        /// 俘虏被斩杀事件处理方法
        /// </summary>
        /// <param name="person">被斩杀的俘虏</param>
        /// <param name="executeForce">斩杀方势力</param>
        private void OnPersonExecute(Person person, Force executeForce)
        {
            // 同 OnPersonRelease：斩杀方可能为空（调用方未传或传的不是 Force），
            // 直接解引用会在结算链路上抛 NRE 并中断整段流程。
            if (person == null || executeForce == null)
                return;

            // 检查俘虏是否为当前玩家势力
            bool isCaptiveCurPlayer = person.IsCurPlayer;
            // 检查斩杀方是否为当前玩家势力
            bool isExecuteCurPlayer = executeForce.IsCurPlayer;
            if (isCaptiveCurPlayer || isExecuteCurPlayer) San11.San11Sound.Play(5);

            string message;
            if (isCaptiveCurPlayer)
            {
                message = $"{person.ColorName}被{executeForce.ColorName}斩杀了！";
                _AddTextMessage(message, person.BelongForce, 0, 0);
            }
            else if (isExecuteCurPlayer)
            {
                message = $"我方斩杀了{person.ColorName}！";
                _AddTextMessage(message, executeForce, 0, 0);
            }
        }

        /// <summary>
        /// 俘虏被斩杀事件处理方法
        /// </summary>
        /// <param name="person">被斩杀的俘虏</param>
        /// <param name="executeForce">斩杀方势力</param>
        private void OnPersonLevelUp(Person person)
        {
            // 检查是否为当前玩家势力
            string message;
            if (person.IsCurPlayer)
            {
                message = $"{person.ColorName}升级到{person.Level.Id}级！";
                // 【空引用修复】升级提示要落在地图坐标上，但"既不在部队、也没有所在城"
                // 的武将是合法状态：在野（LeaveToWild 只清军团不清 BelongCity）、
                // 刚死亡、读档时尚未解析出所在地。原写法直接读 CurrentCity.x → NRE，
                // 而升级又是在内政结算里批量触发的，一旦命中就刷满整屏。
                int x = 0, y = 0;
                if (person.mBelongTroop != null)
                {
                    x = person.mBelongTroop.x;
                    y = person.mBelongTroop.y;
                }
                else if (person.CurrentCity != null)
                {
                    x = person.CurrentCity.x;
                    y = person.CurrentCity.y;
                }

                _AddTextMessage(message, person.BelongForce, x, y);
            }
        }

        /// <summary>
        /// 俘虏被斩杀事件处理方法
        /// </summary>
        /// <param name="person">被斩杀的俘虏</param>
        /// <param name="executeForce">斩杀方势力</param>
        private void OnPersonUpgradeOfficial(Person person, Official official)
        {
            // 检查是否为当前玩家势力
            string message;
            if (person.IsCurPlayer && official.Id > 0)
            {
                message = $"{person.ColorName}官职升到[{person.Official.Name}]";
                _AddTextMessage(message, person.BelongForce, 0, 0);
            }
        }

        /// <summary>
        /// 武将负伤事件处理方法
        /// </summary>
        /// <param name="person">负伤的武将</param>
        /// <param name="fromTroop">造成伤害的部队（如特技"猛者"推送敌军的部队），可能为空</param>
        private void OnPersonInjury(Person person, Troop fromTroop)
        {
            if (person == null) return;

            // 播报位置：优先随军部队，其次所在城市（与其它人物消息的口径一致）
            int x = 0, y = 0;
            if (person.mBelongTroop != null)
            {
                x = person.mBelongTroop.x;
                y = person.mBelongTroop.y;
            }
            else if (person.CurrentCity != null)
            {
                x = person.CurrentCity.x;
                y = person.CurrentCity.y;
            }

            if (person.IsCurPlayer)
            {
                _AddTextMessage($"{person.ColorName}负伤了！", person.BelongForce, x, y);
            }
            else if (fromTroop != null && fromTroop.IsCurPlayer)
            {
                _AddTextMessage($"我军战法击伤了{person.ColorName}！", fromTroop.BelongForce, x, y);
            }
        }

        /// <summary>
        /// 武将死亡事件处理方法（战死 / 病逝 / 自刎 / 遇刺）。
        ///
        /// 【播报范围】只播报我方（玩家势力）武将：AI 之间的寿终 / 战死每次换季都可能出现
        /// 几十条，全播会把消息栏刷满，而玩家对"别家死了谁"没有操作空间。
        ///
        /// 【处决不在这里播】处决流程是"先 Dead(Execute) 再派发 OnPersonExecute"，
        /// 后者已有"我方斩杀了 XXX"的专属文案；这里跳过 Execute，
        /// 否则同一次斩首会出现"XX 病逝了"+"我方斩杀了 XX"两条消息。
        ///
        /// 【死因文案】Natural 与存量事件配置里的 Illness 都按"病逝"；
        /// 其它未知取值同样按病逝兜底 —— 宁可说得含糊，也不能因为配置写错就不播。
        /// </summary>
        /// <param name="person">死亡武将</param>
        /// <param name="deadForce">死亡时的所属势力（可能为空：在野 / 已脱离势力）</param>
        /// <param name="cause">死因，取值见 <see cref="PersonDeathCause"/></param>
        private void OnPersonDied(Person person, Force deadForce, string cause)
        {
            if (person == null)
                return;

            // 处决已有 OnPersonExecute 的专属播报，这里不再重复。
            // 比较忽略大小写：死因可能来自剧本事件 JSON 的手写配置（Battle / battle 都有人写）。
            if (string.Equals(cause, PersonDeathCause.Execute, System.StringComparison.OrdinalIgnoreCase))
                return;

            // 【口径必须是 IsPlayer，不能是 IsCurPlayer】
            // IsCurPlayer = "玩家势力 且 当前正在行动"，寿终与战死大量发生在 AI 回合的结算里，
            // 用 IsCurPlayer 会漏播玩家武将的死亡（换季寿终正好在势力回合结算）。
            // 只播报我方武将：AI 之间的死亡不打扰玩家。
            if (deadForce == null || !deadForce.IsPlayer)
                return;

            // Person.Dead has cleared the state, but succession runs after this notification.
            San11.San11Sound.Play(deadForce.Governor == person.Id ? 24 : 4);

            string verb;
            if (string.Equals(cause, PersonDeathCause.Battle, System.StringComparison.OrdinalIgnoreCase))
                verb = "阵亡了";
            else if (string.Equals(cause, PersonDeathCause.Suicide, System.StringComparison.OrdinalIgnoreCase))
                verb = "自刎殉国";
            else if (string.Equals(cause, PersonDeathCause.Assassinate, System.StringComparison.OrdinalIgnoreCase))
                verb = "遇刺身亡";
            else
                verb = "病逝了";

            // 播报位置：死亡后 mBelongTroop 已清空，取所在城
            //（城陷撤离途中 CurrentCity / BelongCity 都可能为空，退化为 0,0 只影响跳转定位）
            int x = 0, y = 0;
            City city = person.CurrentCity != null ? person.CurrentCity : person.BelongCity;
            if (city != null)
            {
                x = city.x;
                y = city.y;
            }

            _AddTextMessage($"{person.ColorName}{verb}！", deadForce, x, y);
        }

        /// <summary>
        /// 俘虏被斩杀事件处理方法
        /// </summary>
        /// <param name="person">被斩杀的俘虏</param>
        /// <param name="executeForce">斩杀方势力</param>
        private void OnForceFall(Force force, City city, Troop troop)
        {
            // 检查是否为当前玩家势力
            string message = $"{force.ColorName}势力灭亡!!!!";
            _AddTextMessage(message, force, 0, 0);
        }
    }
}
