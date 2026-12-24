using System;

namespace Sango.Core
{
    internal static partial class ModGameData
    {
        static void Location<T>(Kind<T> k) where T : BuildingBase
        {
            k.Read("x", x => x.x);
            k.Read("y", x => x.y);
            k.Read("forceId", x => x.BelongForce?.Id ?? 0);
            k.Read("corpsId", x => x.BelongCorps?.Id ?? 0);
            k.Read("buildingTypeId", x => x.BuildingTypeId);
            k.Read("isPlayer", x => x.IsPlayer);
            k.Read("isCurPlayer", x => x.IsCurPlayer);
            k.Read("durabilityLimit", x => x.DurabilityLimit);
            k.Int("durability", x => x.durability, (x, n) => x.durability = n, limit: x => x.DurabilityLimit);
        }

        static void Cities(Kind<City> c)
        {
            Location(c);
            c.Int("gold", x => x.gold, (x, n) => x.AddGold(n - x.gold), limit: x => x.GoldLimit);
            c.Int("food", x => x.food, (x, n) => x.AddFood(n - x.food), limit: x => x.FoodLimit);
            c.Int("troops", x => x.troops, (x, n) => x.AddTroops(n - x.troops), limit: x => x.TroopsLimit);
            c.Int("security", x => x.security, (x, n) => x.AddSecurity(n - x.security), 0, 100);
            c.Int("morale", x => x.morale, (x, n) => x.AddMorale(n - x.morale), limit: x => x.MaxMorale);
            c.Int("popularSupport", x => x.popularSupport, (x, n) => x.popularSupport = (byte)n, 0, 100);
            c.Int("rate", x => x.rate, (x, n) => x.rate = n, City.MinRate, City.MaxRate);
            c.Int("population", x => x.population, (x, n) => x.population = n, limit: x => x.PopulationLimit);
            c.Read("populationLimit", x => x.PopulationLimit);
            c.Int("woundedTroops", x => x.woundedTroops, (x, n) => x.woundedTroops = n);
            c.Int("energy", x => x.energy, (x, n) => x.energy = n, 0, 100);
            c.Int("commerce", x => x.commerce, (x, n) => x.commerce = n, limit: x => x.CommerceLimit);
            c.Int("agriculture", x => x.agriculture, (x, n) => x.agriculture = n, limit: x => x.AgricultureLimit);
            c.Int("bumperHarvestRemainingMonths", x => x.bumperHarvestRemainingMonths, (x, n) => x.bumperHarvestRemainingMonths = n);
            c.Int("baseGainFood", x => x.baseGainFood, (x, n) => x.baseGainFood = n);
            c.Int("baseGainGold", x => x.baseGainGold, (x, n) => x.baseGainGold = n);
            c.Int("baseGoldLimit", x => x.goldLimit, (x, n) => x.goldLimit = n);
            c.Int("baseFoodLimit", x => x.foodLimit, (x, n) => x.foodLimit = n);
            c.Int("baseTroopsLimit", x => x.troopsLimit, (x, n) => x.troopsLimit = n);
            c.Int("baseStoreLimit", x => x.storeLimit, (x, n) => x.storeLimit = n);
            c.Int("baseCommerceLimit", x => x.commerceLimit, (x, n) => x.commerceLimit = n);
            c.Int("baseAgricultureLimit", x => x.agricultureLimit, (x, n) => x.agricultureLimit = n);
            c.Int("baseDurabilityLimit", x => x.durabilityLimit, (x, n) => x.durabilityLimit = n);
            c.Read("goldLimit", x => x.GoldLimit);
            c.Read("foodLimit", x => x.FoodLimit);
            c.Read("troopsLimit", x => x.TroopsLimit);
            c.Read("storeLimit", x => x.StoreLimit);
            c.Read("commerceLimit", x => x.CommerceLimit);
            c.Read("agricultureLimit", x => x.AgricultureLimit);
            c.Read("maxMorale", x => x.MaxMorale);
            c.Read("leaderId", x => x.Leader?.Id ?? 0);
            c.Read("provinceId", x => x.ProvinceId);
            c.Read("levelId", x => x.CityLevelTypeId);
            c.Read("disasterBits", x => x.disasterBits);
            c.Read("isBorderCity", x => x.IsBorderCity);
        }

        static void People(Kind<Person> p)
        {
            void Stat(string key, Func<Person, PersonAttributeValue> select)
            {
                p.Int(key, x => select(x).baseValue, (x, n) =>
                {
                    var attr = select(x);
                    attr.baseValue = n;
                    attr.UpdateNoAge();
                }, 0, 10000);
            }
            Stat("command", x => x.command);
            Stat("strength", x => x.strength);
            Stat("intelligence", x => x.intelligence);
            Stat("politics", x => x.politics);
            Stat("glamour", x => x.glamour);
            p.Int("loyalty", x => x.loyalty, (x, n) => x.AddLoyalty(n - x.loyalty), 0, Person.MaxLoyalty);
            p.Int("merit", x => x.merit, (x, n) => x.merit = n);
            p.Int("stamina", x => x.stamina, (x, n) => x.stamina = n, 0, 100);
            p.Int("compatibility", x => x.compatibility, (x, n) => x.compatibility = n, 0, Person.MaxCompatibility);
            p.Int("injury", x => x.injury, (x, n) => x.injury = n, 0, Person.InjuryMaxLevel);
            p.Int("ambition", x => x.ambition, (x, n) => x.ambition = n, 0, 4);
            p.Int("yearBorn", x => x.yearBorn, (x, n) => x.yearBorn = n, -9999, 9999);
            p.Int("yearDead", x => x.yearDead, (x, n) => x.yearDead = n, -9999, 9999);
            p.Int("prisonTimer", x => x.prisonTimer, (x, n) => x.prisonTimer = n, 0, Person.MaxPrisonTimer);
            p.Int("banTimer", x => x.BanTimer, (x, n) => x.BanTimer = n);
            p.Int("troopsLimitExtra", x => x.troopsLimitExtra, (x, n) => x.troopsLimitExtra = n);
            p.Flag("rewardOver", x => x.rewardOver, (x, n) => x.rewardOver = n);
            p.Flag("actionOver", x => x.ActionOver, (x, n) => x.ActionOver = n);
            p.Read("state", x => x.state);
            p.Read("sex", x => x.sex);
            p.Read("age", x => x.Age);
            p.Read("exp", x => x.Exp);
            p.Read("levelId", x => x.LevelId);
            p.Read("isDead", x => x.IsDead);
            p.Read("isPlayer", x => x.IsPlayer);
            p.Read("isPrisoner", x => x.IsPrisoner);
            p.Read("forceId", x => x.BelongForce?.Id ?? 0);
            p.Read("corpsId", x => x.BelongCorps?.Id ?? 0);
            p.Read("cityId", x => x.BelongCity?.Id ?? 0);
            p.Read("currentCityId", x => x.CurrentCity?.Id ?? 0);
            p.Read("troopId", x => x.mBelongTroop?.Id ?? 0);
            p.Read("officialId", x => x.OfficialId);
            p.Read("fatherId", x => x.FatherId);
            p.Read("motherId", x => x.MotherId);
            p.Read("brotherId", x => x.BrotherId);
            p.Read("weaponId", x => x.EquippedWeapon?.Id ?? 0);
            p.Read("horseId", x => x.EquippedHorse?.Id ?? 0);
            p.Read("armorId", x => x.EquippedArmor?.Id ?? 0);
            p.Read("treasureId", x => x.EquippedTreasure?.Id ?? 0);
            p.Read("actualCommand", x => x.Command);
            p.Read("actualStrength", x => x.Strength);
            p.Read("actualIntelligence", x => x.Intelligence);
            p.Read("actualPolitics", x => x.Politics);
            p.Read("actualGlamour", x => x.Glamour);
            p.Read("spearLv", x => x.SpearLv);
            p.Read("halberdLv", x => x.HalberdLv);
            p.Read("crossbowLv", x => x.CrossbowLv);
            p.Read("rideLv", x => x.RideLv);
            p.Read("waterLv", x => x.WaterLv);
            p.Read("machineLv", x => x.MachineLv);
        }

        static void Forces(Kind<Force> f)
        {
            f.Int("techniquePoint", x => x.TechniquePoint, (x, n) => x.SetTechniquePointForEditor(n));
            f.Int("hegemonyPoint", x => x.HegemonyPoint, (x, n) => x.GainHegemonyPoint(n - x.HegemonyPoint));
            f.Int("researchLeftCounter", x => x.ResearchLeftCounter, (x, n) => x.ResearchLeftCounter = n);
            f.Int("diplomacyBanTimer", x => x.diplomacyBanTimer, (x, n) => x.diplomacyBanTimer = n);
            f.Int("titlePromotionStreak", x => x.TitlePromotionStreak, (x, n) => x.TitlePromotionStreak = n);
            f.Int("fightPower", x => x.FightPower, (x, n) => x.FightPower = n);
            f.Read("governorId", x => x.mGovernor?.Id ?? 0);
            f.Read("counsellorId", x => x.mCounsellor?.Id ?? 0);
            f.Read("capitalCityId", x => x.CapitalCity?.Id ?? 0);
            f.Read("researchTechnique", x => x.ResearchTechnique);
            f.Read("researchMaxCounter", x => x.ResearchMaxCounter);
            f.Read("titleId", x => x.TitleId);
            f.Read("nationId", x => x.NationId);
            f.Read("flagId", x => x.Flag);
            f.Read("policyType", x => x.PolicyType);
            f.Read("cityCount", x => x.CityCount);
            f.Read("personCount", x => x.PersonCount);
            f.Read("isPlayer", x => x.IsPlayer);
            f.Read("isCurPlayer", x => x.IsCurPlayer);
            f.Read("isAlive", x => x.IsAlive);
            f.Read("forceType", x => x.forceType);
        }

        static void Armies(Kind<Corps> c, Kind<Troop> t)
        {
            c.Int("actionPoint", x => x.ActionPoint, (x, n) =>
            {
                if (x.IsInfiniteActionPoint) throw new InvalidOperationException("军团已启用无限行动力");
                if (x.ActionPoint == n) return;
                x.ActionPoint = n;
                GameEvent.OnCorpsActionPointChange?.Invoke(x);
            }, limit: _ => Current.Variables?.ActionPointLimit ?? int.MaxValue);
            c.Read("forceId", x => x.BelongForce?.Id ?? 0);
            c.Read("commanderId", x => x.mComander?.Id ?? 0);
            c.Read("isPlayer", x => x.IsPlayer);
            c.Read("cityCount", x => x.cityCount);
            c.Read("personCount", x => x.personCount);
            c.Read("gold", x => x.gold);
            c.Read("food", x => x.food);
            c.Read("troops", x => x.troops);
            t.Int("buildPower", x => x.BuildPowerRaw, (x, n) => x.BuildPower = n);
            t.Int("troops", x => x.troops, (x, n) => x.troops = n, 1, limit: x => x.MaxTroops);
            t.Int("gold", x => x.gold, (x, n) => x.gold = n);
            t.Int("food", x => x.food, (x, n) => x.food = n);
            t.Int("population", x => x.population, (x, n) => x.population = n);
            t.Int("woundedTroops", x => x.woundedTroops, (x, n) => x.woundedTroops = n);
            t.Int("morale", x => x.morale, (x, n) => x.morale = n, limit: x => x.MaxMorale);
            t.Int("energy", x => x.energy, (x, n) => x.energy = n, 0, 100);
            t.Int("liveDays", x => x.liveDays, (x, n) => x.liveDays = n);
            t.Flag("actionOver", x => x.ActionOver, (x, n) => x.ActionOver = n);
            t.Int("actionOverCount", x => x.ActionOverCount, (x, n) => x.ActionOverCount = n);
            t.Int("moveRefundCount", x => x.MoveRefundCount, (x, n) => x.MoveRefundCount = n);
            t.Int("extraAttack", x => x.extraAttack, (x, n) => x.extraAttack = n);
            t.Int("extraDefence", x => x.extraDefence, (x, n) => x.extraDefence = n);
            t.Int("assistChance", x => x.assistChance, (x, n) => x.assistChance = n, 0, 100);
            t.Int("duelChance", x => x.duelChance, (x, n) => x.duelChance = n, 0, 100);
            t.Flag("ignoreLandZOC", x => x.ignoreLandZOC, (x, n) => x.ignoreLandZOC = n);
            t.Flag("ignoreWaterZOC", x => x.ignoreWaterZOC, (x, n) => x.ignoreWaterZOC = n);
            t.Flag("ignoreFire", x => x.ignoreFire, (x, n) => x.ignoreFire = n);
            t.Flag("ignoreCapture", x => x.ignoreCapture, (x, n) => x.ignoreCapture = n);
            t.Read("maxTroops", x => x.MaxTroops);
            t.Read("maxMorale", x => x.MaxMorale);
            t.Read("leaderId", x => x.Leader?.Id ?? 0);
            t.Read("member1Id", x => x.Member1?.Id ?? 0);
            t.Read("member2Id", x => x.Member2?.Id ?? 0);
            t.Read("cityId", x => x.BelongCity?.Id ?? 0);
            t.Read("forceId", x => x.BelongForce?.Id ?? 0);
            t.Read("corpsId", x => x.BelongCorps?.Id ?? 0);
            t.Read("troopTypeId", x => x.TroopType?.Id ?? 0);
            t.Read("isPlayer", x => x.IsPlayer);
            t.Read("isCurPlayer", x => x.IsCurPlayer);
            t.Read("x", x => x.x);
            t.Read("y", x => x.y);
            t.Read("command", x => x.Command);
            t.Read("strength", x => x.Strength);
            t.Read("intelligence", x => x.Intelligence);
            t.Read("politics", x => x.Politics);
            t.Read("glamour", x => x.Glamour);
            t.Read("moveAbility", x => x.MoveAbility);
            t.Read("missionType", x => x.missionType);
            t.Read("stateFlags", x => x.StateFlags);
        }

        static void Buildings(Kind<Building> b)
        {
            Location(b);
            b.Int("leftCounter", x => x.LeftCounter, (x, n) => x.LeftCounter = n);
            b.Int("accumulatedProduct", x => x.AccumulatedProduct, (x, n) => x.AccumulatedProduct = n);
            b.Int("accumulatedFood", x => x.AccumulatedFood, (x, n) => x.AccumulatedFood = n);
            b.Int("accumulatedGold", x => x.AccumulatedGold, (x, n) => x.AccumulatedGold = n);
            b.Int("accumulatedPopulation", x => x.AccumulatedPopulation, (x, n) => x.AccumulatedPopulation = n);
            b.Read("productItemId", x => x.ProductItemId);
            b.Read("cityId", x => x.BelongCity?.Id ?? 0);
            b.Read("isComplete", x => x.isComplate);
            b.Read("isUpgrading", x => x.isUpgrading);
            b.Read("isWorking", x => x.isWorking);
        }
    }
}
