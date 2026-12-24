using System;
using Newtonsoft.Json.Linq;
using Sango.Core.Event;
using XLua;

namespace Sango.Core
{
    public sealed partial class ModLuaHost
    {
        public bool Technique(int forceId, int techniqueId, object enabled)
        {
            var force = (Force)ModGameData.Type("force").Require(forceId);
            var tech = (Technique)ModGameData.Type("technique").Require(techniqueId);
            if (enabled is bool gain)
            {
                if (gain) force.GainTechnique(tech);
                else force.RemoveTechnique(tech);
            }
            return force.HasTechnique(techniqueId);
        }

        public int Experience(int personId, int amount)
        {
            var person = (Person)ModGameData.Type("person").Require(personId);
            person.GainExp(amount);
            return person.Exp;
        }

        public bool Equip(int personId, string slot, int itemId)
        {
            var person = (Person)ModGameData.Type("person").Require(personId);
            var item = itemId == 0 ? null : (ItemType)ModGameData.Type("item").Require(itemId);
            if (item != null && person.itemStore.GetNumber(item) < 1) return false;
            bool changed;
            switch (slot)
            {
                case "weapon": changed = item == null ? person.UnequipWeapon() != null : person.EquipWeapon(item); break;
                case "armor": changed = item == null ? person.UnequipArmor() != null : person.EquipArmor(item); break;
                case "horse": changed = item == null ? person.UnequipHorse() != null : person.EquipHorse(item); break;
                case "treasure": changed = item == null ? person.UnequipTreasure() != null : person.EquipTreasure(item); break;
                default: throw new ArgumentException("装备栏位错误");
            }
            if (changed)
            {
                person.EquippedHorseId = person.EquippedHorse?.Id ?? 0;
                person.EquippedWeaponId = person.EquippedWeapon?.Id ?? 0;
                person.EquippedArmorId = person.EquippedArmor?.Id ?? 0;
                person.EquippedTreasureId = person.EquippedTreasure?.Id ?? 0;
                GameEvent.OnPersonEquipmentChanged?.Invoke(person);
            }
            return changed;
        }

        public void CellInfo(int x, int y, LuaTable output)
        {
            using (output)
            {
                var cell = MapCell(x, y);
                output.Set("cityId", cell.BelongCity?.Id ?? 0);
                output.Set("troopId", cell.troop?.Id ?? 0);
                output.Set("buildingId", cell.building?.Id ?? 0);
                output.Set("isCity", cell.building is City);
                output.Set("fireId", cell.fire?.Id ?? 0);
                output.Set("terrainId", cell.TerrainType?.Id ?? 0);
                output.Set("weatherType", cell.weatherType);
                output.Set("areaId", cell.areaId);
            }
        }

        static Cell MapCell(int x, int y) => ModGameData.Current.Map?.GetCell(x, y) ??
            throw new ArgumentException("地图坐标无效");

        static string Bind(EventContext context, string key, LuaTable slot)
        {
            using (slot)
            {
                string kind = slot.Get<string>("kind");
                if (kind == "cell")
                    context.BindCellSlot(key, MapCell(slot.Get<int>("x"), slot.Get<int>("y")));
                else
                    context.database.slots[key] = ModGameData.Type(kind).Require(slot.Get<int>("id"));
                return key;
            }
        }

        // 复用剧情效果的校验、名单同步、技能刷新等逻辑。每次调用拥有独立的临时槽位和结果变量。
        public bool Effect(string name, LuaTable args, LuaTable output)
        {
            using (args)
            using (output)
            {
                _ = ModGameData.Current;
                if (EventEffectBase.CreateMap.Count == 0) EventEffectBase.InitAll();
                var effect = EventEffectBase.Create(name) ?? throw new ArgumentException("未知效果 " + name);
                var context = new EventContext { state = new EventRunState() };
                var json = new JObject();
                args.ForEach<string, object>((key, value) =>
                {
                    if (value is LuaTable table)
                    {
                        if (key == "Slots")
                        {
                            using (table)
                            {
                                var refs = new JArray();
                                int n = table.Length;
                                if (n > 64) throw new ArgumentException("Slots 过长");
                                for (int i = 1; i <= n; ++i)
                                    refs.Add(Bind(context, key + i, table.Get<int, LuaTable>(i)));
                                json[key] = refs;
                            }
                        }
                        else json[key] = Bind(context, key, table);
                    }
                    else json[key] = new JValue(value);
                });
                effect.Init(json);
                bool success = effect.Execute(context);
                if (context.state.Vars != null)
                    foreach (var pair in context.state.Vars) output.Set(pair.Key, pair.Value);
                if (context.state.Flags != null)
                    foreach (var pair in context.state.Flags) output.Set(pair.Key, pair.Value);
                return success;
            }
        }

        public int SavedInt(string key, object value)
        {
            _ = ModGameData.Current;
            var manager = ScenarioEventManager.Instance ?? throw new InvalidOperationException("剧本状态尚未初始化");
            string scoped = "lua:" + Id.Length + ":" + Id + ":" + key;
            const int state = ScenarioEventManager.GlobalStateEventId;
            if (value != null) manager.SetEventVar(state, scoped, ModGameData.Integer(value));
            return manager.GetEventVar(state, scoped);
        }
    }
}
