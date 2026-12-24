local state = require("Relief")
local function render(ui, message)
    local city = state.read()
    if not city then
        ui.setText("City", "城市已不可用")
        ui.setText("Hint", "请关闭窗口，重新选择城市")
        ui.setInteractable("Apply", false)
        return
    end
    ui.setText("City", string.format("%s    粮食 %d    治安 %d", city.name, city.food, city.security))
    ui.setText("Hint", message or string.format("每次发放 %d 粮，治安提高 %d 点，最高 100。", state.cost, state.gain))
    ui.setInteractable("Apply", city.food >= state.cost and city.security < 100)
end
return {
    onOpen = function(ui)
        state.active = state.selected
        render(ui)
    end,
    onClose = function() state.active = nil end,
    actions = { apply = function(ui) render(ui, state.apply()) end }
}
