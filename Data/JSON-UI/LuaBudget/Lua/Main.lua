local budget = require("Budget")

return {
    onLoad = function()
        budget.reset()
        mod.log("军需筹划已加载")
    end,
    onUnload = function()
        mod.log("军需筹划已卸载")
    end
}
