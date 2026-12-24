local d = mod.data
local state = {cost = 200, gain = 5}

function state.read()
    local id = state.active
    if not id or not d.get("city", id, "isCurPlayer") then return nil end
    return {
        name = d.get("city", id, "name"),
        food = d.get("city", id, "food"),
        security = d.get("city", id, "security")
    }
end

function state.apply()
    -- 打开窗口后局势仍可能变化，每次确认都重读所属势力和库存。
    local city = state.read()
    if not city then return "请选择当前玩家的城市" end
    if city.food < state.cost then return "城中粮食不足" end
    if city.security >= 100 then return "治安已满" end
    local id = state.active
    local left, err = d.add("city", id, "food", -state.cost)
    if not left then return err end
    local now, reason = d.add("city", id, "security", state.gain)
    if not now then
        d.add("city", id, "food", state.cost)
        return reason
    end
    return string.format("已发放 %d 粮，治安提升 %d 点", city.food - left, now - city.security)
end

return state
