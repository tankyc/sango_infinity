local state = require("Relief")
return {
    onLoad = function()
        assert(GameEvent.OnCityContextMenuShow(function(available, cityId)
            if available and mod.data.get("city", cityId, "isCurPlayer") then
                state.selected = cityId
                assert(mod.menu("开仓安民", "window_mod_city_relief", 320))
            end
        end))
        assert(GameEvent.OnScenarioEnd(function()
            state.selected, state.active = nil, nil
        end))
    end
}
