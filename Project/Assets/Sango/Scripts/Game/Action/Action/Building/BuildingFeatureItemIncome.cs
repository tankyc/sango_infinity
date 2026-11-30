using Newtonsoft.Json.Linq;

namespace Sango.Core.Action
{
    /// <summary>
    /// 建筑特色：每 N 回合额外增加一次道具收入。
    ///
    /// JSON 参数（actionEntities 内）：
    ///   itemTypeId   : 道具类型 Id（Data/Common/ItemTypes.json 的 Id）
    ///   value        : 每次增加数量
    ///   intervalTurns: 间隔回合数（默认 1）
    ///
    /// 道具直接进目标城池的 itemStore；城 / 关 / 港宿主走城池回合，普通建筑宿主走建筑回合。
    /// 不触发生产流程、不占工作位。
    /// 【注意】itemStore 按 storeKind 存储，所以这里会先把 itemTypeId 解析成 storeKind
    /// （兵器 / 舰船的 Id 与 storeKind 不同，例如 木兽 Id=7 但 storeKind=6）。
    /// </summary>
    public class BuildingFeatureItemIncome : BuildingActionBase
    {
        int itemTypeId;
        int storeKind;
        int value;
        int intervalTurns;
        int durationTurns;
        int remainingTurns;
        int turnCounter;

        public override void Init(JObject p, params SangoObject[] sangoObjects)
        {
            base.Init(p, sangoObjects);
            if (Building == null)
                return;

            itemTypeId = p != null ? p.Value<int>("itemTypeId") : 0;
            value = p != null ? p.Value<int>("value") : 0;
            intervalTurns = p != null ? p.Value<int>("intervalTurns") : 1;
            if (intervalTurns < 1)
                intervalTurns = 1;
            durationTurns = p != null ? p.Value<int>("durationTurns") : 0;
            remainingTurns = durationTurns;
            turnCounter = 0;

            // 解析 storeKind；读不到道具类型时退回原始 Id，兼容旧数据
            storeKind = itemTypeId;
            Scenario scenario = Scenario.Cur;
            if (scenario != null && itemTypeId > 0)
            {
                ItemType itemType = scenario.GetObject<ItemType>(itemTypeId);
                if (itemType != null)
                    storeKind = itemType.storeKind;
                else
                    Sango.Log.Warning($"*[建筑特色] 道具类型不存在：{itemTypeId}，按 storeKind={itemTypeId} 处理");
            }

            // 城 / 关 / 港宿主走城池回合；普通建筑宿主仍走建筑回合。
            if (Building is City)
                GameEvent.OnCityTurnStart += OnCityTurnStart;
            else
                GameEvent.OnBuildingTurnStart += OnBuildingTurnStart;
        }

        public override void Clear()
        {
            GameEvent.OnCityTurnStart -= OnCityTurnStart;
            GameEvent.OnBuildingTurnStart -= OnBuildingTurnStart;
        }

        public override void Execute(Trigger trigger)
        {
            // 由建筑回合事件驱动。
        }

        void OnBuildingTurnStart(Building building, Scenario scenario)
        {
            if (building == Building)
                ApplyIncome();
        }

        /// <summary>城 / 关 / 港宿主的回合回调：每座据点每回合只触发一次。</summary>
        void OnCityTurnStart(City city, Scenario scenario)
        {
            if (city == Building)
                ApplyIncome();
        }

        /// <summary>公共结算：按宿主类型取目标城池，再按间隔入库。</summary>
        void ApplyIncome()
        {
            if (Building == null || itemTypeId <= 0 || value == 0 || !Building.IsAlive)
                return;

            City city = Building as City;
            if (city == null)
            {
                // 未完工 / 已失效的普通建筑不结算；IsComplate 在 Building 子类上。
                Building concrete = Building as Building;
                if (concrete == null || !concrete.isComplate)
                    return;
                city = Building.BelongCity;
            }
            if (city == null)
                return;

            if (durationTurns > 0)
            {
                if (remainingTurns <= 0)
                    return;
                remainingTurns--;
            }

            turnCounter++;
            if (turnCounter < intervalTurns)
                return;
            turnCounter = 0;

            city.AddItem(storeKind, value);
        }
    }
}
