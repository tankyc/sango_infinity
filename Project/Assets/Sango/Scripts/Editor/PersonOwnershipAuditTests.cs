/*
 * 文件名：PersonOwnershipAuditTests.cs
 * 描述：武将归属转换审计专项 NUnit 单元测试套件。
 *
 * 覆盖核心不变量与已审计语义：
 *   1. #11 战场主将登用：遣返副将、解救同势力俘虏、主将带队换旗倒戈（保留部队编制）；
 *   2. #10 俘虏释放：保留关押城作为出发点按路程走回，灭亡势力则原地下野；
 *   3. #12 跨势力迁城拦截：销毁所在部队，按 原所属城市 -> 主公城市 -> 原地下野 遣返；
 *   4. 旧职务/任务/状态清理：军师、都督、太守、在途任务表、禁用与俸禄标记一致性；
 *   5. 在位君主保护：禁止跨势力 Recruit / ToCaptive / 倒戈；
 *   6. 外交交换（DiplomacyActionExchange）与劝降吞并（DiplomacyActionAnnex）俘虏与第三方监牢隔离。
 */

using System;
using System.Collections.Generic;
using System.Reflection;
using Newtonsoft.Json;
using NUnit.Framework;
using Sango.Core;
using Sango.Core.Player;
using Sango.UI;
using UnityEditor;

namespace Sango.Tests.EditMode
{
    /// <summary>
    /// 武将归属转换审计专项测试集。
    /// 每个用例在关键路径后均会以 <see cref="GovernanceValidator.ValidateAll"/>（repair = false）校验全局不变式。
    /// </summary>
    [TestFixture]
    public class PersonOwnershipAuditTests
    {
        /// <summary>测试前保存的全局场景引用，便于测试后恢复。</summary>
        private Scenario prevScenario;
        /// <summary>测试前日志 Error 强制输出开关备份。</summary>
        private bool prevErrorAlwaysOn;

        /// <summary>测试初始化：关闭需要 Unity 运行时的调试日志输出，准备空白上下文。</summary>
        [SetUp]
        public void SetUp()
        {
            prevScenario = Scenario.Cur;
            prevErrorAlwaysOn = Sango.Log.ErrorAlwaysOn;
            Sango.Log.DisableAll();
            Sango.Log.ErrorAlwaysOn = false;
        }

        /// <summary>测试清理：恢复原始场景引用与日志设置。</summary>
        [TearDown]
        public void TearDown()
        {
            SetStaticScenarioCur(prevScenario);
            Sango.Log.ErrorAlwaysOn = prevErrorAlwaysOn;
        }

        /// <summary>通过反射写入 <see cref="Scenario.Cur"/>（测试构造专用）。</summary>
        private static void SetStaticScenarioCur(Scenario scenario)
        {
            PropertyInfo prop = typeof(Scenario).GetProperty("Cur", BindingFlags.Public | BindingFlags.Static);
            prop?.SetValue(null, scenario);
        }

        /// <summary>通过反射设置 <see cref="Cell.BelongCity"/>（测试地形格归属专用）。</summary>
        private static void SetCellBelongCity(Cell cell, City city)
        {
            PropertyInfo prop = typeof(Cell).GetProperty("BelongCity", BindingFlags.Public | BindingFlags.Instance);
            prop?.SetValue(cell, city);
        }

        /// <summary>构建带基础配置、路网和普通官职表的测试场景。</summary>
        private static Scenario CreateTestScenario()
        {
            Scenario scenario = new Scenario();
            ScenarioCommonData commonData = new ScenarioCommonData();
            commonData.BuildingTypes.Add(new BuildingType { Id = 1, kind = (int)BuildingKindType.City });
            commonData.Officials.Add(new Official { Id = 0, Name = "无官", level = 0 });
            commonData.Officials.Add(new Official { Id = 1, Name = "司徒", level = 10 });

            typeof(Scenario).GetProperty("CommonData", BindingFlags.Public | BindingFlags.Instance)?.SetValue(scenario, commonData);
            typeof(Scenario).GetProperty("Variables", BindingFlags.Public | BindingFlags.Instance)?.SetValue(scenario, new ScenarioVariables());
            typeof(Scenario).GetProperty("Info", BindingFlags.Public | BindingFlags.Instance)?.SetValue(scenario, new ScenarioInfo { year = 200, month = 1, day = 1 });
            scenario.IsAlive = true;

            SetStaticScenarioCur(scenario);
            return scenario;
        }

        /// <summary>创建并注册一个基础势力与其第一军团。</summary>
        private static void CreateForceAndCorps(Scenario scenario, int forceId, string forceName, int corpsId, out Force force, out Corps corps)
        {
            force = new Force
            {
                Id = forceId,
                Name = forceName,
                IsAlive = true
            };
            corps = new Corps
            {
                Id = corpsId,
                Name = forceName + "第一军团",
                number = 1,
                IsAlive = true,
                BelongForce = force
            };
            scenario.Add(force);
            scenario.Add(corps);
        }

        /// <summary>创建并注册一座都市（类型标记为标准城池）。</summary>
        private static City CreateCity(Scenario scenario, int cityId, string name, Force force, Corps corps)
        {
            BuildingType cityType = scenario.CommonData.BuildingTypes.Get(1);
            City city = new City
            {
                Id = cityId,
                Name = name,
                IsAlive = true,
                BuildingType = cityType,
                BelongForce = force,
                BelongCorps = corps,
                troops = 5000,
                gold = 5000,
                food = 10000
            };
            scenario.Add(city);
            if (force != null && !force.CityList.Contains(city))
                force.CityList.Add(city);
            return city;
        }

        /// <summary>建立两座城市之间的双向邻接路网。</summary>
        private static void ConnectCities(City a, City b)
        {
            if (a != null && b != null)
            {
                if (!a.NeighborList.Contains(b)) a.NeighborList.Add(b);
                if (!b.NeighborList.Contains(a)) b.NeighborList.Add(a);
            }
        }

        /// <summary>创建并注册一名在籍武将（可作为君主 / 太守 / 都督 / 一般武将）。</summary>
        private static Person CreateServicePerson(Scenario scenario, int id, string name, City city, Corps corps, PersonStateType state = PersonStateType.Normal)
        {
            Person p = new Person
            {
                Id = id,
                Name = name,
                IsAlive = true,
                BelongCity = city,
                BelongCorps = corps,
                CurrentCity = city,
                state = (int)state,
                loyalty = 90
            };
            p.FeatureList = new SangoObjectList<Feature>();
            scenario.Add(p);
            if (city != null && !city.allPersons.Contains(p))
                city.AddPerson(p);
            return p;
        }

        /// <summary>创建一支部队并挂入所属城与场景集合。</summary>
        private static Troop CreateTroop(Scenario scenario, int id, string name, Person leader, City fieldCity, Person member1 = null, Person member2 = null)
        {
            Cell cell = new Cell(10, 10);
            SetCellBelongCity(cell, fieldCity);
            Troop troop = new Troop
            {
                Id = id,
                Name = name,
                IsAlive = true,
                Leader = leader,
                Member1 = member1,
                Member2 = member2,
                cell = cell,
                troops = 3000,
                food = 3000,
                morale = 100
            };
            if (leader != null) leader.mBelongTroop = troop;
            if (member1 != null) member1.mBelongTroop = troop;
            if (member2 != null) member2.mBelongTroop = troop;
            scenario.Add(troop);
            City belongCity = troop.BelongCity;
            if (belongCity != null && !belongCity.allTroops.Contains(troop))
                belongCity.allTroops.Add(troop);
            return troop;
        }

        private static Person PrepareCustomPerson(Scenario scenario, int appearance, City assignedCity = null)
        {
            return PrepareCustomPerson(scenario, new PersonLib { Id = 20001, yearBorn = 180, appearance = appearance }, assignedCity);
        }

        private static Person PrepareCustomPerson(Scenario scenario, PersonLib template, City assignedCity = null)
        {
            scenario.Variables.EnableAgeAbilityFactor = false;
            var addon = ShortScenario.FromInfo(scenario.Info, null);
            var entry = ShortPerson.FormLib(template, addon);
            if (assignedCity != null)
            {
                entry.BelongCityId = assignedCity.Id;
                entry.BelongForceId = assignedCity.BelongForce?.Id ?? 0;
                entry.state = (int)(entry.BelongForceId == 0 ? PersonStateType.Unemployed : PersonStateType.Normal);
                addon.citySet.Add(new ShortCity { Id = assignedCity.Id, BelongCorpsId = assignedCity.BelongCorps?.Id ?? 0 });
            }
            addon.personSet.Add(entry);
            typeof(Scenario).GetMethod("ApplyShortScenario", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, new object[] { scenario, addon });
            Person person = scenario.personSet.Get(entry.Id);
            person.OnScenarioPrepare(scenario);
            PersonLifeCycle.EnsureSpawned(scenario);
            return person;
        }

        [TestCase(LifeMode.Fictional, 210, 226)]
        [TestCase(LifeMode.Virtual, 150, 166)]
        public void TestCustomAppearance_UnrestrictedStartsAtSixteenAndAgesAfterReload(LifeMode mode, int birth, int appearance)
        {
            Scenario scenario = CreateTestScenario();
            scenario.Info.lifeMode = (int)mode;
            CreateCity(scenario, 1, "许昌", null, null);
            var template = new PersonLib { Id = 20001, yearBorn = birth, appearance = appearance };
            Person person = PrepareCustomPerson(scenario, template);
            Assert.AreEqual(16, person.Age);
            Assert.AreEqual(0, person.yearDead);
            Assert.AreEqual(birth, template.yearBorn);
            Assert.AreEqual(appearance, person.appearance);

            scenario.Info.year++;
            person.OnYearStart(scenario);
            Assert.AreEqual(17, person.Age);
            // 序列化五维会读取成长类型，测试场景没有加载全局武将库。
            var growth = new AttributeChangeType { Id = 5 };
            foreach (var stat in new[] { person.command, person.strength, person.intelligence, person.politics, person.glamour })
                stat.changeType = growth;
            person.OnScenarioSave(scenario);
            var restored = JsonConvert.DeserializeObject<Person>(JsonConvert.SerializeObject(person));
            restored.OnScenarioPrepare(scenario);
            Assert.AreEqual(17, restored.Age);
        }

        [TestCase(LifeMode.Historical, 201, PersonStateType.Invalid)]
        [TestCase(LifeMode.Longevity, 201, PersonStateType.Invalid)]
        [TestCase(LifeMode.Historical, 200, PersonStateType.Invisible)]
        [TestCase(LifeMode.Historical, 199, PersonStateType.Invisible)]
        [TestCase(LifeMode.Historical, 0, PersonStateType.Invisible)]
        [TestCase(LifeMode.Fictional, 201, PersonStateType.Invisible)]
        [TestCase(LifeMode.Virtual, 201, PersonStateType.Invisible)]
        public void TestCustomAppearance_Unassigned(LifeMode mode, int appearance, PersonStateType expected)
        {
            Scenario scenario = CreateTestScenario();
            scenario.Info.lifeMode = (int)mode;
            City city = CreateCity(scenario, 1, "许昌", null, null);
            Person person = PrepareCustomPerson(scenario, appearance);

            Assert.AreEqual(expected, (PersonStateType)person.state);
            if (mode == LifeMode.Historical || mode == LifeMode.Longevity)
                Assert.AreEqual(20, person.Age);
            Assert.IsFalse(city.wildPersons.Contains(person));
            if (expected == PersonStateType.Invalid)
            {
                Assert.IsNull(person.CurrentCity);
                Assert.IsFalse(city.invisiblePersons.Contains(person));
                scenario.Info.year = appearance;
                person.OnYearStart(scenario);
            }
            Assert.AreEqual(PersonStateType.Invisible, (PersonStateType)person.state);
            Assert.AreSame(city, person.CurrentCity);
            Assert.IsTrue(city.invisiblePersons.Contains(person));
        }

        [Test]
        public void TestCustomAppearance_AssignedToEmptyCityRemainsWild()
        {
            Scenario scenario = CreateTestScenario();
            scenario.Info.lifeMode = (int)LifeMode.Historical;
            City city = CreateCity(scenario, 1, "许昌", null, null);
            Person person = PrepareCustomPerson(scenario, 201, city);

            Assert.IsTrue(person.IsWild);
            Assert.AreEqual(16, person.Age);
            Assert.AreSame(city, person.CurrentCity);
            Assert.IsTrue(city.wildPersons.Contains(person));
        }

        [TestCase(LifeMode.Historical, 201)]
        [TestCase(LifeMode.Longevity, 190)]
        public void TestCustomAppearance_AssignedToForceRemainsInService(LifeMode mode, int appearance)
        {
            Scenario scenario = CreateTestScenario();
            scenario.Info.lifeMode = (int)mode;
            CreateForceAndCorps(scenario, 1, "魏", 1, out Force force, out Corps corps);
            City city = CreateCity(scenario, 1, "许昌", force, corps);
            var template = new PersonLib { Id = 20001, yearBorn = 170, yearDead = 230, appearance = appearance };
            Person person = PrepareCustomPerson(scenario, template, city);

            Assert.AreEqual(PersonStateType.Normal, (PersonStateType)person.state);
            Assert.AreEqual(16, person.Age);
            Assert.AreEqual(60, person.yearDead - person.yearBorn);
            Assert.AreEqual(230, template.yearDead);
            Assert.AreSame(force, person.BelongForce);
            Assert.IsTrue(city.allPersons.Contains(person));
        }

        [Test]
        public void TestCustomAppearance_ParentsCannotBringAdultChildInEarly()
        {
            Scenario scenario = CreateTestScenario();
            scenario.Variables.lifeMode = (int)LifeMode.Historical;
            CreateForceAndCorps(scenario, 1, "魏", 1, out Force force, out Corps corps);
            City city = CreateCity(scenario, 1, "许昌", force, corps);
            Person child = PrepareCustomPerson(scenario, 201);
            Assert.GreaterOrEqual(child.Age, 16);
            Person wild = new Person { state = (int)PersonStateType.Unemployed, CurrentCity = city };
            Person serving = CreateServicePerson(scenario, 2, "父", city, corps);
            wild.sonList.Add(child);
            serving.sonList.Add(child);

            wild.OnYearStart(scenario);
            serving.OnForceTurnStart(scenario);
            Assert.AreEqual(PersonStateType.Invalid, (PersonStateType)child.state);
            Assert.IsNull(child.CurrentCity);
        }

        /// <summary>
        /// #11 测试：战场部队主将被登用时，副将按路程遣返、新势力友军俘虏当场解救、第三方俘虏保留，主将保留部队并整支换旗倒戈。
        /// </summary>
        [Test]
        public void Test11_FieldLeaderRecruitment_RepatriatesDeputiesRescuesFriendlyCaptivesAndFlipsTroop()
        {
            Scenario scenario = CreateTestScenario();

            CreateForceAndCorps(scenario, 1, "曹魏", 1, out Force forceA, out Corps corpsA);
            CreateForceAndCorps(scenario, 2, "蜀汉", 2, out Force forceB, out Corps corpsB);
            CreateForceAndCorps(scenario, 3, "东吴", 3, out Force forceC, out Corps corpsC);

            City cityA1 = CreateCity(scenario, 1, "许昌", forceA, corpsA);
            City cityB1 = CreateCity(scenario, 2, "成都", forceB, corpsB);
            City fieldCity = CreateCity(scenario, 3, "宛城", forceA, corpsA);
            City cityC1 = CreateCity(scenario, 4, "建业", forceC, corpsC);
            ConnectCities(cityA1, fieldCity);
            ConnectCities(fieldCity, cityB1);

            Person govA = CreateServicePerson(scenario, 1, "曹操", cityA1, corpsA, PersonStateType.Governor);
            forceA.mGovernor = govA;
            cityA1.Leader = govA;

            Person govB = CreateServicePerson(scenario, 2, "刘备", cityB1, corpsB, PersonStateType.Governor);
            forceB.mGovernor = govB;
            cityB1.Leader = govB;

            Person govC = CreateServicePerson(scenario, 3, "孙权", cityC1, corpsC, PersonStateType.Governor);
            forceC.mGovernor = govC;
            cityC1.Leader = govC;

            // 宛城常驻太守，保证城内一直有可用太守
            Person defenderA = CreateServicePerson(scenario, 4, "夏侯惇", fieldCity, corpsA, PersonStateType.Leader);
            fieldCity.Leader = defenderA;

            // 蜀汉出征部队（停在宛城格）：主将关羽 + 副将张飞、赵云
            Person leaderB = CreateServicePerson(scenario, 5, "关羽", cityB1, corpsB, PersonStateType.Normal);
            Person dep1 = CreateServicePerson(scenario, 6, "张飞", cityB1, corpsB, PersonStateType.Normal);
            Person dep2 = CreateServicePerson(scenario, 7, "赵云", cityB1, corpsB, PersonStateType.Normal);
            Troop troopB = CreateTroop(scenario, 10, "关羽队", leaderB, fieldCity, dep1, dep2);

            // 部队内随军俘虏：1 名曹魏己方将领应被解救；1 名东吴将领继续随军押送
            Person friendlyCap = CreateServicePerson(scenario, 8, "于禁", cityA1, corpsA, PersonStateType.Normal);
            PersonStateSystem.ToCaptive(friendlyCap, null, PersonChangeReason.Captured, troopB);
            Person thirdPartyCap = CreateServicePerson(scenario, 9, "周泰", cityC1, corpsC, PersonStateType.Normal);
            PersonStateSystem.ToCaptive(thirdPartyCap, null, PersonChangeReason.Captured, troopB);

            bool flipped = troopB.JoinToForce(cityA1);

            Assert.IsTrue(flipped, "主将倒戈换旗应当返回 true");
            Assert.IsTrue(troopB.IsAlive, "#11 倒戈后部队应当保留存活");
            Assert.AreSame(leaderB, troopB.Leader, "主将应当留在部队 Leader 位");
            Assert.AreSame(troopB, leaderB.mBelongTroop, "主将 mBelongTroop 应继续指向原部队");
            Assert.AreSame(forceA, troopB.BelongForce, "部队势力应当切换为曹魏");
            Assert.AreSame(cityA1, leaderB.BelongCity, "主将所属城应迁往登用城许昌");
            Assert.IsNull(troopB.Member1, "倒戈后副将 1 应当摘离部队");
            Assert.IsNull(troopB.Member2, "倒戈后副将 2 应当摘离部队");

            // 两位副将已从宛城起程按路程遣返成都
            Assert.IsNull(dep1.mBelongTroop);
            Assert.AreSame(forceB, dep1.BelongForce);
            Assert.AreSame(fieldCity, dep1.CurrentCity);
            Assert.AreEqual((int)MissionType.PersonReturn, dep1.missionType);
            Assert.AreEqual(cityB1.Id, dep1.missionTarget);

            Assert.IsNull(dep2.mBelongTroop);
            Assert.AreSame(forceB, dep2.BelongForce);
            Assert.AreSame(fieldCity, dep2.CurrentCity);
            Assert.AreEqual((int)MissionType.PersonReturn, dep2.missionType);
            Assert.AreEqual(cityB1.Id, dep2.missionTarget);

            // 曹魏俘虏已被当场解救（不再是俘虏、脱队走回许昌），东吴俘虏继续留在部队俘虏名单
            Assert.IsFalse(friendlyCap.IsPrisoner, "新势力同袍俘虏应当被当场解救");
            Assert.IsNull(friendlyCap.mBelongTroop);
            Assert.AreSame(cityA1, friendlyCap.BelongCity);
            Assert.IsFalse(troopB.captiveList.Contains(friendlyCap));
            Assert.IsTrue(troopB.captiveList.Contains(thirdPartyCap));

            Assert.IsFalse(cityB1.allTroops.Contains(troopB), "旧所属城不应再挂有倒戈部队");
            Assert.IsTrue(cityA1.allTroops.Contains(troopB), "新所属城应当录入倒戈部队");
            Assert.AreEqual(0, GovernanceValidator.ValidateAll(scenario, repair: false), "换旗倒戈后巡检应零告警");
        }

        /// <summary>
        /// #10 测试：俘虏被释放时保留关押城位置不瞬移，挂 PersonReturn 逐跳走回主城；势力已灭则原地下野。
        /// </summary>
        [Test]
        public void Test10_CaptiveRelease_WalksFromHoldingCityOrLeavesWildIfForceRuined()
        {
            Scenario scenario = CreateTestScenario();
            CreateForceAndCorps(scenario, 1, "曹魏", 1, out Force forceA, out Corps corpsA);
            CreateForceAndCorps(scenario, 2, "蜀汉", 2, out Force forceB, out Corps corpsB);

            City cityA1 = CreateCity(scenario, 1, "洛阳", forceA, corpsA);
            City midCity = CreateCity(scenario, 2, "长安", forceA, corpsA);
            City cityB1 = CreateCity(scenario, 3, "汉中", forceB, corpsB);
            ConnectCities(cityA1, midCity);
            ConnectCities(midCity, cityB1);

            Person govA = CreateServicePerson(scenario, 1, "曹操", cityA1, corpsA, PersonStateType.Governor);
            forceA.mGovernor = govA;
            cityA1.Leader = govA;
            Person leaderMid = CreateServicePerson(scenario, 2, "张辽", midCity, corpsA, PersonStateType.Leader);
            midCity.Leader = leaderMid;

            Person govB = CreateServicePerson(scenario, 3, "刘备", cityB1, corpsB, PersonStateType.Governor);
            forceB.mGovernor = govB;
            cityB1.Leader = govB;

            // 让张飞在洛阳被收押（2 跳外关押），并累积关押回合
            Person capAlive = CreateServicePerson(scenario, 4, "张飞", cityB1, corpsB, PersonStateType.Normal);
            PersonStateSystem.ToCaptive(capAlive, cityA1, PersonChangeReason.Captured);
            capAlive.prisonTimer = 5;

            PersonStateSystem.Release(capAlive, cityA1, PersonChangeReason.Released);

            Assert.IsFalse(capAlive.IsPrisoner);
            Assert.AreEqual(0, capAlive.prisonTimer, "释放时应清零关押计时");
            Assert.AreSame(cityB1, capAlive.BelongCity, "应重设户口回本势力主城");
            Assert.AreSame(cityA1, capAlive.CurrentCity, "#10 释放瞬间不得瞬移所在地，应留在关押城");
            Assert.AreEqual((int)MissionType.PersonReturn, capAlive.missionType);
            Assert.AreEqual(cityB1.Id, capAlive.missionTarget);
            Assert.AreEqual(0, GovernanceValidator.ValidateAll(scenario, repair: false), "释放后在途状态应零告警");

            // 逐步推进返程：第 1 步走到中间城长安，第 2 步抵达汉中并结束任务
            capAlive.UpdateMission(scenario);
            Assert.AreSame(midCity, capAlive.CurrentCity, "第 1 步应当行至中间据点长安");
            Assert.AreEqual((int)MissionType.PersonReturn, capAlive.missionType);

            capAlive.UpdateMission(scenario);
            Assert.AreSame(cityB1, capAlive.CurrentCity, "第 2 步应当抵达汉中");
            Assert.AreEqual(0, capAlive.missionType, "抵家后应清零返程任务");
            Assert.AreEqual(0, GovernanceValidator.ValidateAll(scenario, repair: false));

            // 场景 2：原势力已灭亡，俘虏释放应原地下野在关押城
            Person capRuined = CreateServicePerson(scenario, 5, "马超", cityB1, corpsB, PersonStateType.Normal);
            PersonStateSystem.ToCaptive(capRuined, cityA1, PersonChangeReason.Captured);
            forceB.IsAlive = false;
            PersonStateSystem.Release(capRuined, cityA1, PersonChangeReason.Released);

            Assert.IsTrue(capRuined.IsWild, "原势力已亡时释放应转在野");
            Assert.IsNull(capRuined.BelongCity);
            Assert.IsNull(capRuined.BelongForce);
            Assert.AreSame(cityA1, capRuined.CurrentCity);
            Assert.IsTrue(cityA1.wildPersons.Contains(capRuined));
        }

        /// <summary>
        /// #12 测试：跨势力 MoveToCity 销毁部队，按 原所属城市 -> 主公城市 -> 原地下野 顺序遣返成员。
        /// </summary>
        [Test]
        public void Test12_CrossForceMoveToCity_DestroysTroopAndRepatriatesByReachability()
        {
            Scenario scenario = CreateTestScenario();
            CreateForceAndCorps(scenario, 1, "曹魏", 1, out Force forceA, out Corps corpsA);
            CreateForceAndCorps(scenario, 2, "蜀汉", 2, out Force forceB, out Corps corpsB);

            City capA = CreateCity(scenario, 1, "许昌", forceA, corpsA);
            City fieldCity = CreateCity(scenario, 2, "南阳", forceA, corpsA);
            City subA = CreateCity(scenario, 3, "新野", forceA, corpsA);
            City capB = CreateCity(scenario, 4, "成都", forceB, corpsB);
            City isoCity = CreateCity(scenario, 5, "孤岛", forceA, corpsA); // 刻意不连路网
            ConnectCities(capA, fieldCity);
            ConnectCities(fieldCity, subA);

            Person govA = CreateServicePerson(scenario, 1, "曹操", capA, corpsA, PersonStateType.Governor);
            forceA.mGovernor = govA;
            capA.Leader = govA;
            Person leadField = CreateServicePerson(scenario, 2, "曹仁", fieldCity, corpsA, PersonStateType.Leader);
            fieldCity.Leader = leadField;
            Person leadSub = CreateServicePerson(scenario, 3, "夏侯渊", subA, corpsA, PersonStateType.Leader);
            subA.Leader = leadSub;
            Person leadIso = CreateServicePerson(scenario, 4, "乐进", isoCity, corpsA, PersonStateType.Leader);
            isoCity.Leader = leadIso;
            Person govB = CreateServicePerson(scenario, 5, "刘备", capB, corpsB, PersonStateType.Governor);
            forceB.mGovernor = govB;
            capB.Leader = govB;

            // (a) 部队主将 + 副将处于南阳（与原属城新野连通），跨势力迁入成都 -> 销毁部队并全员遣返原属城新野
            Person tLead = CreateServicePerson(scenario, 6, "张郃", subA, corpsA, PersonStateType.Normal);
            Person tDep = CreateServicePerson(scenario, 7, "徐晃", subA, corpsA, PersonStateType.Normal);
            Troop troop = CreateTroop(scenario, 20, "张郃队", tLead, fieldCity, tDep);

            PersonStateSystem.MoveToCity(tLead, capB, PersonChangeReason.Moved);

            Assert.IsFalse(troop.IsAlive, "#12 跨势力调动应当销毁所属部队");
            Assert.IsNull(tLead.mBelongTroop);
            Assert.IsNull(tDep.mBelongTroop);
            Assert.AreSame(subA, tLead.BelongCity);
            Assert.AreSame(fieldCity, tLead.CurrentCity);
            Assert.AreEqual((int)MissionType.PersonReturn, tLead.missionType);
            Assert.AreEqual(subA.Id, tLead.missionTarget);
            Assert.AreSame(subA, tDep.BelongCity);
            Assert.AreEqual((int)MissionType.PersonReturn, tDep.missionType);
            Assert.AreEqual(subA.Id, tDep.missionTarget);

            // (b) 原属城孤岛不可达，但当前在南阳且主公城市许昌可达 -> 改遣返主公城市许昌
            Person disconnectedHomeOfficer = CreateServicePerson(scenario, 8, "郭嘉", isoCity, corpsA, PersonStateType.Normal);
            disconnectedHomeOfficer.ChangeCurrentCity(fieldCity);
            PersonStateSystem.MoveToCity(disconnectedHomeOfficer, capB, PersonChangeReason.Moved);

            Assert.AreSame(capA, disconnectedHomeOfficer.BelongCity, "原属城不可达时应改遣返主公城市");
            Assert.AreSame(fieldCity, disconnectedHomeOfficer.CurrentCity);
            Assert.AreEqual((int)MissionType.PersonReturn, disconnectedHomeOfficer.missionType);
            Assert.AreEqual(capA.Id, disconnectedHomeOfficer.missionTarget);

            // (c) 当前站在孤岛，原属城与主公城市均不可达 -> 原地下野
            Person strandedOfficer = CreateServicePerson(scenario, 9, "贾诩", subA, corpsA, PersonStateType.Normal);
            strandedOfficer.ChangeCurrentCity(isoCity);
            PersonStateSystem.MoveToCity(strandedOfficer, capB, PersonChangeReason.Moved);

            Assert.IsTrue(strandedOfficer.IsWild, "原属城与主公城均不可达时应当原地下野");
            Assert.IsNull(strandedOfficer.BelongForce);
            Assert.IsNull(strandedOfficer.BelongCity);
            Assert.AreSame(isoCity, strandedOfficer.CurrentCity);
            Assert.IsTrue(isoCity.wildPersons.Contains(strandedOfficer));
            Assert.AreEqual(0, GovernanceValidator.ValidateAll(scenario, repair: false));
        }

        /// <summary>
        /// 旧职务与在途任务清理测试：跨势力登用、下野、阵亡均不得遗留军师/都督/太守指针与 MissionPersons 脏引用。
        /// </summary>
        [Test]
        public void TestFormerPostsAndMissions_CleanedOnRecruitLeaveWildAndDead()
        {
            Scenario scenario = CreateTestScenario();
            CreateForceAndCorps(scenario, 1, "曹魏", 1, out Force forceA, out Corps corpsA);
            CreateForceAndCorps(scenario, 2, "蜀汉", 2, out Force forceB, out Corps corpsB);

            // 给曹魏再加第 2 军团
            Corps subCorpsA = new Corps { Id = 12, Name = "曹魏第二军团", number = 2, IsAlive = true, BelongForce = forceA };
            scenario.Add(subCorpsA);

            City cityA1 = CreateCity(scenario, 1, "许昌", forceA, corpsA);
            City cityA2 = CreateCity(scenario, 2, "陈留", forceA, subCorpsA);
            City cityB1 = CreateCity(scenario, 3, "成都", forceB, corpsB);
            ConnectCities(cityA1, cityA2);
            ConnectCities(cityA1, cityB1);

            Person govA = CreateServicePerson(scenario, 1, "曹操", cityA1, corpsA, PersonStateType.Governor);
            forceA.mGovernor = govA;
            cityA1.Leader = govA;
            Person govB = CreateServicePerson(scenario, 2, "刘备", cityB1, corpsB, PersonChangeReason.None == 0 ? PersonStateType.Governor : PersonStateType.Governor);
            forceB.mGovernor = govB;
            cityB1.Leader = govB;

            // 让司马懿身兼 曹魏军师 + 第二军团都督 + 陈留太守 + 禁用/俸禄已发标记，再被蜀汉登用
            Person multiPost = CreateServicePerson(scenario, 3, "司马懿", cityA2, subCorpsA, PersonStateType.Commander);
            forceA.mCounsellor = multiPost;
            subCorpsA.mComander = multiPost;
            subCorpsA.Comander = multiPost.Id;
            subCorpsA.playerCommanderId = multiPost.Id;
            cityA2.Leader = multiPost;
            multiPost.SetBonusDone(true);
            multiPost.BannedKunshuId = govB.Id;
            multiPost.BanTimer = 3;

            PersonStateSystem.Recruit(multiPost, cityB1, PersonChangeReason.Employed);

            Assert.IsNull(forceA.mCounsellor, "跨势力登用后原势力军师指针必须清空");
            Assert.IsNull(subCorpsA.mComander, "原军团都督指针必须清空");
            Assert.AreEqual(0, subCorpsA.Comander);
            Assert.AreEqual(0, subCorpsA.playerCommanderId);
            Assert.IsNull(cityA2.Leader, "原陈留太守指针必须清空（城内无其他人时）");
            Assert.AreEqual(-1, multiPost.BannedKunshuId, "归顺目标君主的禁仕标记应清理");
            Assert.AreEqual(0, multiPost.BanTimer);
            Assert.IsFalse(multiPost.bonusDone, "跨势力登用后应复位俸禄发放标记");

            // 场景 2：在蜀汉挂在途任务并兼任军师的武将阵亡 -> MissionPersons 应即时注销，军师与BelongCity清空
            Person dyingOfficer = CreateServicePerson(scenario, 4, "法正", cityB1, corpsB, PersonStateType.Normal);
            forceB.mCounsellor = dyingOfficer;
            dyingOfficer.SetMission(MissionType.PersonReturn, cityB1);
            Assert.IsTrue(forceB.MissionPersons.Contains(dyingOfficer));

            dyingOfficer.Dead();

            Assert.IsFalse(forceB.MissionPersons.Contains(dyingOfficer), "阵亡前应从原势力 MissionPersons 中注销");
            Assert.IsNull(forceB.mCounsellor, "阵亡军师引用必须清空");
            Assert.IsNull(dyingOfficer.BelongCity);
            Assert.IsNull(dyingOfficer.BelongCorps);
            Assert.IsNull(dyingOfficer.BelongForce);
            Assert.AreEqual(0, GovernanceValidator.ValidateAll(scenario, repair: false));
        }

        /// <summary>
        /// 在位君主保护测试：活势力的在位君主不允许被 Recruit 收编或 ToCaptive 收押，功绩官职不得被篡改。
        /// </summary>
        [Test]
        public void TestActiveGovernorProtection_BlocksRecruitAndCaptive()
        {
            Scenario scenario = CreateTestScenario();
            CreateForceAndCorps(scenario, 1, "曹魏", 1, out Force forceA, out Corps corpsA);
            CreateForceAndCorps(scenario, 2, "蜀汉", 2, out Force forceB, out Corps corpsB);

            City cityA1 = CreateCity(scenario, 1, "许昌", forceA, corpsA);
            City cityB1 = CreateCity(scenario, 2, "成都", forceB, corpsB);
            Person govA = CreateServicePerson(scenario, 1, "曹操", cityA1, corpsA, PersonStateType.Governor);
            forceA.mGovernor = govA;
            cityA1.Leader = govA;
            govA.merit = 2500;

            Person govB = CreateServicePerson(scenario, 2, "刘备", cityB1, corpsB, PersonStateType.Governor);
            forceB.mGovernor = govB;
            cityB1.Leader = govB;

            bool joined = govA.JoinToForce(cityB1);
            Assert.IsFalse(joined);
            Assert.IsTrue(govA.IsGovernor, "在位君主身份不得被降级");
            Assert.AreSame(forceA, govA.BelongForce);
            Assert.AreEqual(2500, govA.merit, "被拒绝时不得清零原功绩");

            PersonStateSystem.ToCaptive(govA, cityB1, PersonChangeReason.Captured);
            Assert.IsFalse(govA.IsPrisoner, "在位君主不得被收押为俘虏");
            Assert.IsTrue(govA.IsGovernor);
            Assert.AreSame(cityA1, govA.BelongCity);
            Assert.AreEqual(0, GovernanceValidator.ValidateAll(scenario, repair: false));
        }

        /// <summary>
        /// 外交交换（DiplomacyActionExchange）测试：只按实际关押方筛选己方/敌方俘虏，不混淆 BeCaptiveList，忽略第三方关押。
        /// </summary>
        [Test]
        public void TestDiplomacyExchange_SelectsActualHolderCaptivesAndIgnoresThirdParty()
        {
            Scenario scenario = CreateTestScenario();
            CreateForceAndCorps(scenario, 1, "曹魏", 1, out Force forceA, out Corps corpsA);
            CreateForceAndCorps(scenario, 2, "蜀汉", 2, out Force forceB, out Corps corpsB);
            CreateForceAndCorps(scenario, 3, "东吴", 3, out Force forceC, out Corps corpsC);

            City cityA = CreateCity(scenario, 1, "许昌", forceA, corpsA);
            City cityB = CreateCity(scenario, 2, "成都", forceB, corpsB);
            City cityC = CreateCity(scenario, 3, "建业", forceC, corpsC);
            ConnectCities(cityA, cityB);

            Person govA = CreateServicePerson(scenario, 1, "曹操", cityA, corpsA, PersonStateType.Governor);
            forceA.mGovernor = govA;
            cityA.Leader = govA;
            Person govB = CreateServicePerson(scenario, 2, "刘备", cityB, corpsB, PersonStateType.Governor);
            forceB.mGovernor = govB;
            cityB.Leader = govB;
            Person govC = CreateServicePerson(scenario, 3, "孙权", cityC, corpsC, PersonStateType.Governor);
            forceC.mGovernor = govC;
            cityC.Leader = govC;

            // A 手中关着 B 将领黄忠；B 的部队手里关着 A 将领夏侯霸；C 手中关着 A 将领张辽（第三方，应忽略）
            Person bHeldByA = CreateServicePerson(scenario, 4, "黄忠", cityB, corpsB, PersonStateType.Normal);
            PersonStateSystem.ToCaptive(bHeldByA, cityA, PersonChangeReason.Captured);

            Person holderTroopLeadB = CreateServicePerson(scenario, 5, "魏延", cityB, corpsB, PersonStateType.Normal);
            Troop troopB = CreateTroop(scenario, 30, "魏延队", holderTroopLeadB, cityB);
            Person aHeldByB = CreateServicePerson(scenario, 6, "夏侯霸", cityA, corpsA, PersonStateType.Normal);
            PersonStateSystem.ToCaptive(aHeldByB, null, PersonChangeReason.Captured, troopB);

            Person aHeldByC = CreateServicePerson(scenario, 7, "张辽", cityA, corpsA, PersonStateType.Normal);
            PersonStateSystem.ToCaptive(aHeldByC, cityC, PersonChangeReason.Captured);

            Person diplomatA = CreateServicePerson(scenario, 8, "荀彧", cityA, corpsA, PersonStateType.Normal);
            DiplomacyActionExchange exchange = new DiplomacyActionExchange(forceA, forceB, diplomatA, 1000);

            Assert.AreSame(bHeldByA, exchange.OfferCaptive, "OfferCaptive 应挑中 A 关押的 B 势力俘虏黄忠");
            Assert.AreSame(aHeldByB, exchange.RequestCaptive, "RequestCaptive 应挑中 B 关押的 A 势力俘虏夏侯霸，而非 C 关押的张辽");
            Assert.IsTrue(exchange.CanPerform());

            var ransom = new CityDiplomacyRansom { TargetCity = cityA };
            CollectionAssert.AreEquivalent(new[] { aHeldByB, aHeldByC }, ransom.GetCandidates(true));
            ransom.SelectCaptive(true, aHeldByB);
            Assert.AreSame(forceB, ransom.OtherForce, "随军俘虏应按部队所属势力交涉");
            CollectionAssert.AreEqual(new[] { bHeldByA }, ransom.GetCandidates(false));
            ransom.SelectCaptive(false, bHeldByA);
            ransom.SelectCaptive(true, aHeldByC);
            Assert.AreSame(forceC, ransom.OtherForce);
            Assert.IsNull(ransom.OfferCaptive, "换势力时应清掉旧的交换人选");
            Assert.IsEmpty(ransom.GetCandidates(false));

            var swap = new CityDiplomacyExchange { TargetCity = cityA };
            CollectionAssert.AreEqual(new[] { bHeldByA }, swap.GetCandidates(false));
            swap.SelectCaptive(false, bHeldByA);
            CollectionAssert.AreEqual(new[] { aHeldByB }, swap.GetCandidates(true));
            var wrongHolder = new DiplomacyActionExchange(forceA, forceB, diplomatA, 1000, bHeldByA, aHeldByC);
            wrongHolder.PerformWithoutCheck(true);
            Assert.IsTrue(bHeldByA.IsPrisoner && aHeldByC.IsPrisoner, "不能放走由第三方关押的俘虏");
            Assert.AreEqual(5000, cityA.gold);

            exchange.PerformWithoutCheck(true);

            Assert.AreEqual(4000, cityA.gold);
            Assert.AreEqual(6000, cityB.gold);
            Assert.AreEqual(5000, cityC.gold);
            Assert.IsFalse(bHeldByA.IsPrisoner);
            Assert.AreSame(cityA, bHeldByA.CurrentCity, "#10 交换释放应从关押城许昌出发走回成都");
            Assert.AreEqual((int)MissionType.PersonReturn, bHeldByA.missionType);
            Assert.AreSame(cityB, bHeldByA.BelongCity);

            Assert.IsFalse(aHeldByB.IsPrisoner);
            Assert.IsNull(aHeldByB.mBelongTroop);
            Assert.AreSame(cityB, aHeldByB.CurrentCity, "随军俘虏交换释放应从部队所在城成都出发走回许昌");
            Assert.AreEqual((int)MissionType.PersonReturn, aHeldByB.missionType);
            Assert.AreSame(cityA, aHeldByB.BelongCity);

            // 第三方 C 手中的张辽不受任何影响
            Assert.IsTrue(aHeldByC.IsPrisoner);
            Assert.IsTrue(cityC.captiveList.Contains(aHeldByC));
            Assert.AreEqual(0, GovernanceValidator.ValidateAll(scenario, repair: false));
        }

        /// <summary>
        /// 外交劝降（DiplomacyActionAnnex）测试：解救本方被俘武将、收编投降方在职武将（含原君主降级），但不夺取被第三方势力关押的俘虏。
        /// </summary>
        [Test]
        public void TestDiplomacyAnnex_RescuesSenderCaptivesAndPreservesThirdPartyCaptives()
        {
            Scenario scenario = CreateTestScenario();
            CreateForceAndCorps(scenario, 1, "曹魏", 1, out Force forceA, out Corps corpsA);
            CreateForceAndCorps(scenario, 2, "汉中张鲁", 2, out Force forceB, out Corps corpsB);
            CreateForceAndCorps(scenario, 3, "蜀汉", 3, out Force forceC, out Corps corpsC);

            City cityA = CreateCity(scenario, 1, "长安", forceA, corpsA);
            City cityB = CreateCity(scenario, 2, "汉中", forceB, corpsB);
            City cityC = CreateCity(scenario, 3, "成都", forceC, corpsC);
            ConnectCities(cityA, cityB);

            Person govA = CreateServicePerson(scenario, 1, "曹操", cityA, corpsA, PersonStateType.Governor);
            forceA.mGovernor = govA;
            cityA.Leader = govA;
            Person govB = CreateServicePerson(scenario, 2, "张鲁", cityB, corpsB, PersonStateType.Governor);
            forceB.mGovernor = govB;
            cityB.Leader = govB;
            Person govC = CreateServicePerson(scenario, 3, "刘备", cityC, corpsC, PersonStateType.Governor);
            forceC.mGovernor = govC;
            cityC.Leader = govC;

            // B 城里关着 A 的俘虏庞德；C 城里关着 B 的俘虏阎圃（第三方关押）
            Person aCaptiveInB = CreateServicePerson(scenario, 4, "庞德", cityA, corpsA, PersonStateType.Normal);
            PersonStateSystem.ToCaptive(aCaptiveInB, cityB, PersonChangeReason.Captured);

            Person bCaptiveInC = CreateServicePerson(scenario, 5, "阎圃", cityB, corpsB, PersonStateType.Normal);
            PersonStateSystem.ToCaptive(bCaptiveInC, cityC, PersonChangeReason.Captured);

            Person normalB = CreateServicePerson(scenario, 6, "杨任", cityB, corpsB, PersonStateType.Normal);

            // 传 diplomat=null 以隔离功绩表对 Sango.Path(Application.dataPath) 的静态初始化依赖，聚焦验证劝降吞并归属逻辑
            DiplomacyActionAnnex annex = new DiplomacyActionAnnex(forceA, forceB, null);
            annex.PerformWithoutCheck(true);

            // 原 B 城已易主为 A，且 B 势力灭亡
            Assert.AreSame(forceA, cityB.BelongForce);
            Assert.IsFalse(forceB.IsAlive);

            // A 原先关在 B 城的庞德已被解救并归建长安（不再留在汉中俘虏名单）
            Assert.IsFalse(aCaptiveInB.IsPrisoner);
            Assert.AreSame(forceA, aCaptiveInB.BelongForce);
            Assert.IsFalse(cityB.captiveList.Contains(aCaptiveInB));

            // 原君主张鲁及杨任被合法收编且张鲁已卸下 Governor 身份
            Assert.AreSame(forceA, govB.BelongForce);
            Assert.IsFalse(govB.IsGovernor, "投降原君主必须降级为普通武将/太守");
            Assert.AreSame(forceA, normalB.BelongForce);

            // 第三方 C 关押的阎圃仍留在 C 城牢里当俘虏，但原势力军团已随灭亡解除
            Assert.IsTrue(bCaptiveInC.IsPrisoner, "第三方监牢内的俘虏不得被劝降协议直接释放/收编");
            Assert.IsTrue(cityC.captiveList.Contains(bCaptiveInC));
            Assert.IsNull(bCaptiveInC.BelongCorps);
            Assert.AreEqual(0, GovernanceValidator.ValidateAll(scenario, repair: false));
        }

        /// <summary>
        /// 外交俘虏任务的描述测试：必须展示具体武将名，并正确区分“交换俘虏 / 赎回俘虏 / 归还俘虏”。
        /// </summary>
        [Test]
        public void TestDiplomacyExchangeMissionDescription_ShowsNamesAndDistinguishesModes()
        {
            Scenario scenario = CreateTestScenario();
            CreateForceAndCorps(scenario, 1, "曹魏", 1, out Force forceA, out Corps corpsA);
            CreateForceAndCorps(scenario, 2, "蜀汉", 2, out Force forceB, out Corps corpsB);

            City cityA = CreateCity(scenario, 1, "许昌", forceA, corpsA);
            City cityB = CreateCity(scenario, 2, "成都", forceB, corpsB);
            ConnectCities(cityA, cityB);

            Person govA = CreateServicePerson(scenario, 1, "曹操", cityA, corpsA, PersonStateType.Governor);
            forceA.mGovernor = govA;
            cityA.Leader = govA;
            Person govB = CreateServicePerson(scenario, 2, "刘备", cityB, corpsB, PersonStateType.Governor);
            forceB.mGovernor = govB;
            cityB.Leader = govB;

            // 我方（A）关押的 B 势力俘虏黄忠；对方（B）关押的 A 势力俘虏夏侯霸
            Person offerCaptive = CreateServicePerson(scenario, 4, "黄忠", cityB, corpsB, PersonStateType.Normal);
            PersonStateSystem.ToCaptive(offerCaptive, cityA, PersonChangeReason.Captured);
            Person requestCaptive = CreateServicePerson(scenario, 6, "夏侯霸", cityA, corpsA, PersonStateType.Normal);
            PersonStateSystem.ToCaptive(requestCaptive, cityB, PersonChangeReason.Captured);

            Person diplomatA = CreateServicePerson(scenario, 8, "荀彧", cityA, corpsA, PersonStateType.Normal);

            // 口径与摘要的静态辅助：交换 / 赎回 / 归还三种组合
            Assert.AreEqual("交换俘虏", DiplomacyActionExchange.GetExchangeModeName(offerCaptive, requestCaptive));
            Assert.AreEqual("交还黄忠，赎回夏侯霸", DiplomacyActionExchange.GetCaptiveSummary(offerCaptive, requestCaptive));
            Assert.AreEqual("赎回俘虏", DiplomacyActionExchange.GetExchangeModeName(null, requestCaptive));
            Assert.AreEqual("赎回夏侯霸", DiplomacyActionExchange.GetCaptiveSummary(null, requestCaptive));
            Assert.AreEqual("归还俘虏", DiplomacyActionExchange.GetExchangeModeName(offerCaptive, null));
            Assert.AreEqual("归还黄忠", DiplomacyActionExchange.GetCaptiveSummary(offerCaptive, null));

            // 交换：任务列显示“交换俘虏”，目标列同时带出两名武将名
            diplomatA.SetMission(MissionType.PersonDiplomacy, cityB, 1, forceB.Id, (int)DiplomacyActionType.Exchange, 1000,
                requestCaptive.Id, offerCaptive.Id);
            Assert.AreEqual(requestCaptive.Id, diplomatA.missionParams4, "p4 应记录索要/赎回的俘虏 Id");
            Assert.AreEqual(offerCaptive.Id, diplomatA.missionParams5, "p5 应记录我方交还的俘虏 Id");
            Assert.AreEqual("交换俘虏", PersonSortFunction.GetMissionTypeName(diplomatA));
            string exchangeTarget = PersonSortFunction.GetMissionTargetName(diplomatA);
            StringAssert.Contains("成都", exchangeTarget);
            StringAssert.Contains("交还黄忠", exchangeTarget);
            StringAssert.Contains("赎回夏侯霸", exchangeTarget);

            // 赎回：没有交还筹码（p5=0），任务名与目标描述不得出现“交换”或交出武将名
            diplomatA.SetMission(MissionType.PersonDiplomacy, cityB, 1, forceB.Id, (int)DiplomacyActionType.Exchange, 1000,
                requestCaptive.Id, 0);
            Assert.AreEqual("赎回俘虏", PersonSortFunction.GetMissionTypeName(diplomatA));
            string redeemTarget = PersonSortFunction.GetMissionTargetName(diplomatA);
            StringAssert.Contains("赎回夏侯霸", redeemTarget);
            StringAssert.DoesNotContain("交换", redeemTarget);
            StringAssert.DoesNotContain("黄忠", redeemTarget);

            // 归还：只交还对方俘虏（p4=0）
            diplomatA.SetMission(MissionType.PersonDiplomacy, cityB, 1, forceB.Id, (int)DiplomacyActionType.Exchange, 1000,
                0, offerCaptive.Id);
            Assert.AreEqual("归还俘虏", PersonSortFunction.GetMissionTypeName(diplomatA));
            string returnTarget = PersonSortFunction.GetMissionTargetName(diplomatA);
            StringAssert.Contains("归还黄忠", returnTarget);
            StringAssert.DoesNotContain("夏侯霸", returnTarget);

            // 清空任务必须同步清掉新增的 p5
            diplomatA.ClearMission();
            Assert.AreEqual(0, diplomatA.missionParams5);
            Assert.AreEqual(0, GovernanceValidator.ValidateAll(scenario, repair: false));
        }

        /// <summary>
        /// 外交俘虏任务参数还原测试：按任务参数 p4/p5 还原出的 Action 必须持有指定俘虏，而不是重新默认挑选。
        /// </summary>
        [Test]
        public void TestDiplomacyExchangeMissionCaptives_RestoresSelectedCaptives()
        {
            Scenario scenario = CreateTestScenario();
            CreateForceAndCorps(scenario, 1, "曹魏", 1, out Force forceA, out Corps corpsA);
            CreateForceAndCorps(scenario, 2, "蜀汉", 2, out Force forceB, out Corps corpsB);

            City cityA = CreateCity(scenario, 1, "许昌", forceA, corpsA);
            City cityB = CreateCity(scenario, 2, "成都", forceB, corpsB);
            ConnectCities(cityA, cityB);

            Person govA = CreateServicePerson(scenario, 1, "曹操", cityA, corpsA, PersonStateType.Governor);
            forceA.mGovernor = govA;
            cityA.Leader = govA;
            Person govB = CreateServicePerson(scenario, 2, "刘备", cityB, corpsB, PersonStateType.Governor);
            forceB.mGovernor = govB;
            cityB.Leader = govB;

            Person offerCaptive = CreateServicePerson(scenario, 4, "黄忠", cityB, corpsB, PersonStateType.Normal);
            PersonStateSystem.ToCaptive(offerCaptive, cityA, PersonChangeReason.Captured);
            Person requestCaptive = CreateServicePerson(scenario, 6, "夏侯霸", cityA, corpsA, PersonStateType.Normal);
            PersonStateSystem.ToCaptive(requestCaptive, cityB, PersonChangeReason.Captured);
            Person diplomatA = CreateServicePerson(scenario, 8, "荀彧", cityA, corpsA, PersonStateType.Normal);

            DiplomacyManager manager = new DiplomacyManager();
            DiplomacyActionBase action = manager.CreateDiplomacyAction(DiplomacyActionType.Exchange, forceA, forceB, diplomatA, 1000,
                requestCaptive.Id, offerCaptive.Id);
            DiplomacyActionExchange exchange = action as DiplomacyActionExchange;
            Assert.IsNotNull(exchange, "应创建俘虏交换行为");
            Assert.AreSame(offerCaptive, exchange.OfferCaptive, "应按任务参数 p5 还原我方交出的俘虏");
            Assert.AreSame(requestCaptive, exchange.RequestCaptive, "应按任务参数 p4 还原我方索要的俘虏");

            // 纯赎回：p5=0 时交还侧必须为空，不能被构造器的默认挑选重新补上
            DiplomacyActionBase redeemAction = manager.CreateDiplomacyAction(DiplomacyActionType.Exchange, forceA, forceB, diplomatA, 1000,
                requestCaptive.Id, 0);
            DiplomacyActionExchange redeem = redeemAction as DiplomacyActionExchange;
            Assert.IsNotNull(redeem);
            Assert.IsNull(redeem.OfferCaptive, "纯赎回任务不应凭空出现交还筹码");
            Assert.AreSame(requestCaptive, redeem.RequestCaptive);
            Assert.IsNull(manager.CreateDiplomacyAction(DiplomacyActionType.Exchange, forceA, forceB, diplomatA, 1000,
                999, offerCaptive.Id), "丢失索要对象时不得改成单向放人");
            Assert.AreEqual(0, GovernanceValidator.ValidateAll(scenario, repair: false));
        }

        [TestCase(1732, false, true)]
        [TestCase(0, true, true)]
        [TestCase(250, true, true)]
        [TestCase(1732, false, false)]
        [TestCase(250, true, false)]
        public void TestDiplomacyExchangeMission_SettlesAgreedGoldOnlyOnce(int amount, bool swap, bool accept)
        {
            Scenario scenario = CreateTestScenario();
            CreateForceAndCorps(scenario, 1, "魏", 1, out Force a, out Corps ca);
            CreateForceAndCorps(scenario, 2, "蜀", 2, out Force b, out Corps cb);
            City capital = CreateCity(scenario, 1, "许昌", a, ca);
            City destination = CreateCity(scenario, 2, "成都", b, cb);
            City payer = CreateCity(scenario, 3, "长安", a, ca);
            ConnectCities(capital, payer);
            ConnectCities(payer, destination);
            a.mGovernor = CreateServicePerson(scenario, 1, "曹操", capital, ca, PersonStateType.Governor);
            b.mGovernor = CreateServicePerson(scenario, 2, "刘备", destination, cb, PersonStateType.Governor);
            Person envoy = CreateServicePerson(scenario, 3, "荀彧", payer, ca);
            Person request = CreateServicePerson(scenario, 4, "夏侯霸", payer, ca);
            Person offer = CreateServicePerson(scenario, 5, "黄忠", destination, cb);
            Person other = CreateServicePerson(scenario, 6, "张辽", payer, ca);
            PersonStateSystem.ToCaptive(other, destination);
            PersonStateSystem.ToCaptive(request, destination);
            PersonStateSystem.ToCaptive(offer, payer);
            payer.freePersons.Add(envoy);

            var command = new CityDiplomacyRansom { TargetCity = payer, gold = amount };
            command.personList.Add(envoy);
            Assert.IsTrue(command.IsValid);
            Assert.IsNull(command.CreateAction(), "必须先指定赎回对象");
            command.SelectCaptive(true, request);
            if (swap) command.SelectCaptive(false, offer);
            var manager = new DiplomacyManager();
            var action = command.CreateAction();
            Assert.IsNotNull(action);
            Assert.IsTrue(manager.DispatchDiplomat(action));
            Assert.AreEqual(amount, envoy.missionParams3);
            Assert.AreEqual(request.Id, envoy.missionParams4);
            Assert.AreEqual(swap ? offer.Id : 0, envoy.missionParams5);
            Assert.AreEqual(5000, payer.gold, "出发时不扣款");

            for (int i = 0; i < 2; i++)
                manager.ExecuteDiplomacyMission(accept, envoy, DiplomacyActionType.Exchange, b,
                    envoy.missionParams3, envoy.missionParams4, envoy.missionParams5);
            int paid = accept ? amount : 0;
            Assert.AreEqual(5000 - paid, payer.gold);
            Assert.AreEqual(5000 + paid, destination.gold);
            Assert.AreEqual(5000, capital.gold);
            Assert.AreEqual(!accept, request.IsPrisoner);
            Assert.AreEqual(!swap || !accept, offer.IsPrisoner);
            Assert.IsTrue(other.IsPrisoner);
        }

        [Test]
        public void TestDiplomacyExchange_InvalidOfferCannotReleaseOrCharge()
        {
            Scenario scenario = CreateTestScenario();
            CreateForceAndCorps(scenario, 1, "魏", 1, out Force a, out Corps ca);
            CreateForceAndCorps(scenario, 2, "蜀", 2, out Force b, out Corps cb);
            City home = CreateCity(scenario, 1, "许昌", a, ca);
            City away = CreateCity(scenario, 2, "成都", b, cb);
            ConnectCities(home, away);
            a.mGovernor = CreateServicePerson(scenario, 1, "曹操", home, ca, PersonStateType.Governor);
            b.mGovernor = CreateServicePerson(scenario, 2, "刘备", away, cb, PersonStateType.Governor);
            Person envoy = CreateServicePerson(scenario, 3, "荀彧", home, ca);
            Person request = CreateServicePerson(scenario, 4, "夏侯霸", home, ca);
            Person offer = CreateServicePerson(scenario, 5, "黄忠", away, cb);
            PersonStateSystem.ToCaptive(request, away);
            PersonStateSystem.ToCaptive(offer, home);
            var action = new DiplomacyActionExchange(a, b, envoy, 900, offer, request);
            Assert.IsTrue(action.CanPerform());
            home.gold = 899;
            Assert.IsFalse(new DiplomacyManager().DispatchDiplomat(action));
            action.PerformWithoutCheck(true);
            Assert.AreEqual(899, home.gold);
            Assert.AreEqual(5000, away.gold);
            Assert.IsTrue(request.IsPrisoner && offer.IsPrisoner);

            home.gold = 5000;
            PersonStateSystem.Release(offer, home);
            action.PerformWithoutCheck(true);
            Assert.IsTrue(request.IsPrisoner, "交换人选已获释，不能再放另一人");
            Assert.AreEqual(5000, home.gold);
            Assert.AreEqual(5000, away.gold);
        }

        [Test]
        public void TestDiplomacyExchangeWindows_ShowPlayersPerspectiveAndClearOldCard()
        {
            Scenario scenario = CreateTestScenario();
            CreateForceAndCorps(scenario, 1, "魏", 1, out Force a, out Corps ca);
            CreateForceAndCorps(scenario, 2, "蜀", 2, out Force b, out Corps cb);
            City home = CreateCity(scenario, 1, "许昌", a, ca);
            City away = CreateCity(scenario, 2, "成都", b, cb);
            ConnectCities(home, away);
            a.mGovernor = CreateServicePerson(scenario, 1, "曹操", home, ca, PersonStateType.Governor);
            b.mGovernor = CreateServicePerson(scenario, 2, "刘备", away, cb, PersonStateType.Governor);
            Person envoy = CreateServicePerson(scenario, 3, "荀彧", home, ca);
            Person request = CreateServicePerson(scenario, 4, "夏侯霸", home, ca);
            Person offer = CreateServicePerson(scenario, 5, "黄忠", away, cb);
            PersonStateSystem.ToCaptive(request, away);
            PersonStateSystem.ToCaptive(offer, home);
            home.freePersons.Add(envoy);
            const string path = "Assets/Mods/Content/Assets/UI/Prefab/window_city_diplomacy_exchange";
            var form = AssetDatabase.LoadAssetAtPath<UICityDiplomacyExchange>(path + ".prefab");
            Assert.AreSame(form, form.confirm.onClick.GetPersistentTarget(0));
            Assert.AreEqual(nameof(form.OnSelectRequest), form.requestButton.onClick.GetPersistentMethodName(0));
            Assert.AreEqual(nameof(form.OnSelectOffer), form.offerButton.onClick.GetPersistentMethodName(0));
            Assert.AreEqual(nameof(form.OnGoldSliderValueChanged), form.goldSlider.onValueChanged.GetPersistentMethodName(0));
            var window = UnityEngine.Object.Instantiate(form);
            var dialog = UnityEngine.Object.Instantiate(
                AssetDatabase.LoadAssetAtPath<UICityDiplomacyPlayerCheckDialog>(path + "_check.prefab"));
            try
            {
                var command = new CityDiplomacyRansom { TargetCity = home };
                window.OnOpen(command);
                Assert.IsFalse(window.confirm.interactable);
                Assert.IsFalse(window.offerButton.interactable);
                command.personList.Add(envoy);
                command.SelectCaptive(true, request);
                window.Refresh();
                Assert.AreEqual(b.Name, window.target.text);
                Assert.AreEqual("10日", window.days.text);
                Assert.IsTrue(window.offerButton.interactable);
                Assert.IsFalse(window.confirm.interactable);
                command.SelectCaptive(false, offer);
                window.Refresh();
                Assert.IsTrue(window.confirm.interactable, "零金换人可派遣");
                window.OnGoldSliderValueChanged(0.46f);
                Assert.AreEqual("2300/5000", window.gold.text);
                var action = command.CreateAction();
                window.OnClearOffer();
                Assert.IsNull(command.CreateAction().OfferCaptive);
                Assert.IsTrue(window.offer.empty.gameObject.activeSelf);

                dialog.OnOpen(DiplomacyActionType.Exchange, envoy, b, 2300, null, null, action);
                Assert.AreEqual("黄忠", dialog.returning.portrait.name.text);
                Assert.AreEqual("夏侯霸", dialog.releasing.portrait.name.text);
                Assert.AreEqual("+2300 金", dialog.gold.text);
                Assert.IsTrue(dialog.returning.stats.gameObject.activeSelf);

                action.SetCaptives(null, request);
                dialog.OnOpen(DiplomacyActionType.Exchange, envoy, b, 2300, null, null, action);
                Assert.AreEqual("赎回俘虏", dialog.windowTitle.text);
                Assert.IsFalse(dialog.returning.stats.gameObject.activeSelf);
                Assert.IsTrue(dialog.returning.empty.gameObject.activeSelf);
                Assert.IsEmpty(dialog.returning.portrait.name.text);
                Assert.AreEqual("夏侯霸", dialog.releasing.portrait.name.text);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(window.gameObject);
                UnityEngine.Object.DestroyImmediate(dialog.gameObject);
            }
        }

        [TestCase(false, true, 7000)]
        [TestCase(true, true, 1000)]
        [TestCase(false, false, 1000)]
        public void TestDiplomacyExchange_OnlyOldAIMissionsRecoverPrepayment(bool player, bool legacy, int expectedGold)
        {
            Scenario scenario = CreateTestScenario();
            CreateForceAndCorps(scenario, 1, "魏", 1, out Force a, out Corps ca);
            CreateForceAndCorps(scenario, 2, "蜀", 2, out Force b, out Corps cb);
            a.IsPlayer = player;
            City home = CreateCity(scenario, 1, "许昌", a, ca);
            City stop = CreateCity(scenario, 2, "长安", a, ca);
            City next = CreateCity(scenario, 3, "汉中", b, cb);
            City away = CreateCity(scenario, 4, "成都", b, cb);
            ConnectCities(home, stop);
            ConnectCities(stop, next);
            ConnectCities(next, away);
            Person envoy = CreateServicePerson(scenario, 3, "荀彧", home, ca);
            home.gold = 1000;
            envoy.SetMission(MissionType.PersonDiplomacy, away, 3, b.Id, (int)DiplomacyActionType.Exchange, 6000, 4, 0);
            if (legacy)
                typeof(Person).GetProperty(nameof(Person.exchangePaymentCityId)).SetValue(envoy, null);
            envoy.UpdateMission(scenario);
            envoy.UpdateMission(scenario);
            Assert.AreSame(next, envoy.CurrentCity);
            Assert.AreEqual(home.Id, envoy.exchangePaymentCityId);
            Assert.AreEqual(expectedGold, home.gold);
            envoy.ClearMission();
            Assert.IsNull(envoy.exchangePaymentCityId);
        }
    }
}
