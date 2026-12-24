using System;
using System.Collections.Generic;
using XLua;

namespace Sango.Core
{
    // Lua 只能拿到基础值和 ID。每次访问都在当前剧本重新查找，读档后不持有旧对象。
    internal static partial class ModGameData
    {
        internal static Scenario Current => Scenario.Cur ?? throw new InvalidOperationException("当前没有剧本");

        static double Numeric(object value)
        {
            if (value is int || value is long || value is float || value is double)
            {
                double result = Convert.ToDouble(value);
                if (!double.IsNaN(result) && !double.IsInfinity(result)) return result;
            }
            throw new ArgumentException("需要有限数值");
        }

        internal static int Integer(object value)
        {
            double n = Numeric(value);
            if (n < int.MinValue || n > int.MaxValue || Math.Truncate(n) != n)
                throw new ArgumentException("需要 32 位整数");
            return (int)n;
        }

        internal static int Bound(long value, int min, int max) =>
            (int)Math.Max(min, Math.Min(value, max));

        internal abstract class Kind
        {
            internal readonly Func<Scenario, int, SangoObject> Find;
            internal readonly Func<Scenario, IEnumerable<int>> List;
            internal readonly Dictionary<string, Func<SangoObject, object>> Get = new Dictionary<string, Func<SangoObject, object>>();
            internal readonly Dictionary<string, System.Action<SangoObject, object, bool>> Set =
                new Dictionary<string, System.Action<SangoObject, object, bool>>();

            protected Kind(string name, Func<Scenario, int, SangoObject> find, Func<Scenario, IEnumerable<int>> list)
            {
                Find = find;
                List = list;
                kinds.Add(name, this);
            }

            internal SangoObject Require(int id) => Find(Current, id) ?? throw new ArgumentException("找不到对象 " + id);
        }

        sealed class Kind<T> : Kind where T : SangoObject
        {
            internal Kind(string name, Func<Scenario, int, T> find, Func<Scenario, IEnumerable<int>> list)
                : base(name, find, list)
            {
                Read("id", x => x.Id);
                Read("name", x => x.Name ?? "");
            }

            public void Read(string key, Func<T, object> read) => Get.Add(key, obj => read((T)obj));

            public void Int(string key, Func<T, int> read, System.Action<T, int> write,
                int min = 0, int max = int.MaxValue, Func<T, int> limit = null)
            {
                Read(key, x => read(x));
                Set.Add(key, (obj, value, add) =>
                {
                    var x = (T)obj;
                    long target = Integer(value);
                    if (add) target += read(x);
                    write(x, Bound(target, min, limit?.Invoke(x) ?? max));
                });
            }

            public void Real(string key, Func<T, float> read, System.Action<T, float> write, float min = 0)
            {
                Read(key, x => read(x));
                Set.Add(key, (obj, value, add) =>
                {
                    var x = (T)obj;
                    double n = Numeric(value) + (add ? read(x) : 0);
                    write(x, (float)Math.Clamp(n, min, 1000000));
                });
            }

            public void Flag(string key, Func<T, bool> read, System.Action<T, bool> write)
            {
                Read(key, x => read(x));
                Set.Add(key, (obj, value, add) =>
                {
                    if (add || !(value is bool flag)) throw new ArgumentException(key + " 需要布尔值，只能 set");
                    write((T)obj, flag);
                });
            }
        }

        static readonly Dictionary<string, Kind> kinds = new Dictionary<string, Kind>();
        internal static Kind Type(string name) => kinds.TryGetValue(name, out var type)
            ? type : throw new ArgumentException("未知数据类型 " + name);

        static IEnumerable<int> Ids<T>(SangoObjectSet<T> set) where T : SangoObject, new()
        {
            for (int i = 1; i < set.objects.Length; ++i)
                if (set.objects[i] != null) yield return i;
        }

        static Kind<T> Objects<T>(string key, Func<Scenario, SangoObjectSet<T>> select) where T : SangoObject, new() =>
            new Kind<T>(key, (s, id) => id > 0 ? select(s).Get(id) : null, s => Ids(select(s)));

        static Kind<T> Catalog<T>(string key, Func<ScenarioCommonData, SangoObjectMap<T>> select) where T : SangoObject, new() =>
            new Kind<T>(key, (s, id) => select(s.CommonData).Get(id), s => select(s.CommonData).objects.Keys);

        static ModGameData()
        {
            Cities(Objects("city", s => s.citySet));
            People(Objects("person", s => s.personSet));
            Forces(Objects("force", s => s.forceSet));
            Armies(Objects("corps", s => s.corpsSet), Objects("troop", s => s.troopsSet));
            Buildings(Objects("building", s => s.buildingSet));
            var fire = Objects("fire", s => s.fireSet);
            fire.Int("damage", x => x.damage, (x,n) => x.damage = n);
            fire.Int("intelligence", x => x.intelligence, (x,n) => x.intelligence = n);
            fire.Int("counter", x => x.counter, (x,n) => x.counter = n);
            fire.Int("generation", x => x.generation, (x,n) => x.generation = n);
            fire.Read("x", x => x.cell?.x);
            fire.Read("y", x => x.cell?.y);
            var alliance = Objects("alliance", s => s.allianceSet);
            alliance.Int("leftCount", x => x.leftCount, (x,n) => x.leftCount = n);
            alliance.Read("type", x => (int)x.allianceType);
            alliance.Read("isCoalition", x => x.isCoalition);
            alliance.Read("isIndefinite", x => x.IsIndefinite);

            var rules = new Kind<ScenarioVariables>("rules", (s,id) => id == 1 ? s.Variables : null,
                s => s.Variables == null ? Array.Empty<int>() : new[] { 1 });
            rules.Get["id"] = _ => 1;
            Variables(rules);

            var item = Catalog("item", c => c.ItemTypes);
            item.Read("kind", x => x.kind);
            item.Read("subKind", x => x.subKind);
            item.Read("storeKind", x => x.storeKind);
            item.Read("grade", x => x.grade);
            item.Read("cost", x => x.cost);
            item.Read("desc", x => x.desc);
            Catalog("skill", c => c.Skills);
            Catalog("feature", c => c.Features);
            Catalog("technique", c => c.Techniques);
            Catalog("buildingType", c => c.BuildingTypes);
            Catalog("troopType", c => c.TroopTypes);
            Catalog("job", c => c.JobTypes);
            Objects("official", s => s.CommonData.Officials);
        }
    }

    public sealed partial class ModLuaHost
    {
        public void DataList(string kind, bool fields, LuaTable output)
        {
            using (output)
            {
                var type = ModGameData.Type(kind);
                if (fields)
                    foreach (var field in type.Get.Keys) output.Set(field, type.Set.ContainsKey(field));
                else
                {
                    int i = 0;
                    foreach (int id in type.List(ModGameData.Current)) output.Set(++i, id);
                }
            }
        }

        public object Data(string kind, int id, string field, object value, bool add)
        {
            var type = ModGameData.Type(kind);
            if (!type.Get.TryGetValue(field, out var get)) throw new ArgumentException("未知字段 " + field);
            var obj = type.Require(id);
            if (value != null)
            {
                if (!type.Set.TryGetValue(field, out var set)) throw new ArgumentException("只读字段 " + field);
                set(obj, value, add);
            }
            return get(obj);
        }

        public int Relation(int first, int second, object value, bool add)
        {
            var s = ModGameData.Current;
            var forces = ModGameData.Type("force");
            var a = (Force)forces.Require(first);
            var b = (Force)forces.Require(second);
            if (a == b) throw new ArgumentException("需要两个不同势力");
            if (value != null)
            {
                int old = s.GetRelation(a, b);
                long target = ModGameData.Integer(value);
                s.AddRelation(a, b, ModGameData.Bound(target + (add ? old : 0), 0, 100) - old);
            }
            return s.GetRelation(a, b);
        }

        public int Inventory(string kind, int id, int itemId, object value, bool add)
        {
            var item = (ItemType)ModGameData.Type("item").Require(itemId);
            var owner = ModGameData.Type(kind).Require(id);
            ItemStore store = owner switch
            {
                City city => city.itemStore,
                Person person => person.itemStore,
                Troop troop => troop.itemStore,
                Force force => force.Treasury,
                _ => throw new ArgumentException("该类型没有库存")
            };
            int old = store.GetNumber(item);
            if (value == null) return old;
            long target = ModGameData.Integer(value);
            int count = ModGameData.Bound(target + (add ? old : 0), 0, int.MaxValue - store.TotalNumber + old);
            if (owner is Force f)
            {
                if (count > old) f.AddTreasury(item, count - old);
                if (count < old) f.RemoveTreasury(item, old - count);
            }
            else
            {
                if (owner is City city && count > old)
                    count = Math.Min(count, old + Math.Max(0, city.StoreLimit - store.TotalNumber));
                if (owner is Person p && count == 0 && (p.EquippedWeapon?.storeKind == item.storeKind ||
                    p.EquippedHorse?.storeKind == item.storeKind || p.EquippedTreasure?.storeKind == item.storeKind ||
                    p.EquippedArmor?.storeKind == item.storeKind))
                    throw new InvalidOperationException("请先卸下装备");
                store.Set(item, count);
            }
            return store.GetNumber(item);
        }
    }
}
