local budget = require("Budget")

local function render(ui)
    local n = budget.carts
    ui.setText("Total", string.format("%d 辆粮车    ·    可运 %d 石", n, n * 200))
    ui.setValue("Carts", n / budget.max)
    ui.setInteractable("Less", n > 0)
    ui.setInteractable("More", n < budget.max)
end

local actions = {}
function actions.adjust(ui, source)
    budget.set(budget.carts + (source == "More" and 1 or -1))
    render(ui)
end
function actions.slide(ui, source)
    budget.set(ui.getValue(source) * budget.max)
    render(ui)
end
function actions.reset(ui)
    budget.reset()
    render(ui)
end

return { onOpen = render, actions = actions }
