-- 仅保存本次游戏会话的试算结果。窗口关闭再打开时复用。
local budget = { max = 20 }
function budget.reset()
    budget.carts = 5
end
function budget.set(n)
    budget.carts = math.max(0, math.min(budget.max, math.floor(n + 0.5)))
end
return budget
