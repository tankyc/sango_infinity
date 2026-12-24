# 在 Sango 中使用 xLua

游戏从 `Project/Assets/Resources/Sango/Main.lua.txt` 启动 Lua。以下路径均相对于 `Project/`。

编写模组请先看 [Lua 模组开发指南](LuaMod.md) 和 [GameEvent、效果与剧本参数索引](LuaReference.md)。[开仓安民](../../../../../Data/JSON-UI/LuaCityRelief/) 演示如何在城市菜单中打开工坊窗口并改写当前城市的数据。

## 模组入口和窗口

游戏按启用顺序，在窗口目录登记后加载每个模组的 `Lua/Main.lua`。没有入口的模组继续使用原有流程。无需修改 `mod.info`。卸载、重载和游戏退出时调用 `onUnload`，批量卸载按加载顺序倒序执行。示例见仓库中的 `Data/JSON-UI/LuaBudget/`。

```text
Mods/LuaBudget/
  mod.info
  Lua/Main.lua
  Lua/Budget.lua
  Lua/Windows/window_mod_lua_budget.lua
  UI/Windows/window_mod_lua_budget.json
  UI/Windows/window_start.json
```

- `Main.lua` 可以直接执行逻辑，也可返回含 `onLoad()`、`onUnload()`、`onOpen(ui)`、`onClose(ui)` 和 `actions` 的表。每个模组的全局变量与模块缓存相互独立。用 `require("Rules.Budget")` 读取本模组 `Lua/Rules/Budget.lua`，模块名只用英文字母、数字、下划线、短横线和分隔点。单文件上限 1 MiB，UTF-8 文本。
- `create` 窗口首次打开时按文件名加载同模组的 `Lua/Windows/<窗口标识>.lua`，返回控制器表。先找窗口的同名回调或动作，缺少时回退到入口表。其它模组的补丁不改变脚本归属。关闭窗口不丢失模块局部变量，重载模组会重置。不要在关闭后保留或使用 `ui`。
- `click` 或 `change` 写 `lua:add`，对应 `actions.add(ui, source)`。动作名为 1 至 64 位英文、数字、下划线，首字符不能是数字。只认函数名，不执行 JSON 中的表达式。工坊预览、原版补丁和重建不执行 Lua 动作。

| 模组接口 | 用法 |
| --- | --- |
| `mod.id`、`mod.version`、`mod.platform`、`mod.gameVersion` | 基本信息 |
| `mod.scenario()` | 返回当前剧本快照，含 name、year、month、day、turn，未进入剧本返回 nil |
| `mod.log(text)`、`mod.open(name)` | 记录日志、打开已登记的自建窗口。后者返回成功与否 |
| `ui.name`、`ui.close()` | 当前窗口标识、关闭当前实例 |
| `ui.getText(key)`、`ui.setText(key, text)` | 读写文本、输入框或复合元件标题 |
| `ui.getValue(key)`、`ui.setValue(key, value)` | 开关为 0/1，下拉框从 0 开始，滑条、滚动条、进度条为 0～1。写值不会再次触发 change |
| `ui.setActive(key, bool)`、`ui.setInteractable(key, bool)` | 设置节点显隐或控件交互开关 |

`key` 为窗口内唯一的节点名，也可用 `"#3"` 访问 JSON 节点数组中索引为 3 的项。根节点 0 不对脚本开放。模组只取得 Lua 基础函数、math、string、table、utf8 以及上述接口。未直接提供 CS、io、os、debug、package。每次回调设约一百万条 Lua 指令的保护，帮助发现死循环。所有模组仍共享一个进程和虚拟机，指令限制无法限制所有内存消耗或原生耗时，只启用可信模组。

## 添加游戏包内模块

例如，新建 UTF-8 文件 `Assets/Resources/Sango/Greeting.lua.txt`，内容如下。

```lua
return function(name)
    return "你好，" .. name
end
```

在 `Main.lua.txt` 的 `return main` 之前加载并调用它。

```lua
local greet = require("Sango.Greeting")
game.Info(greet("主公"))
```

模块名区分大小写，不带 `.lua.txt` 后缀。xLua 的 Resources 加载器会把点号转成目录分隔符。模块由 `require` 缓存，编辑脚本后重新进入播放模式即可载入。日志沿用 `Sango.Log` 的模块和编译开关。

## C# 与 Lua 互调

- `Game.Init` 在平台初始化后启动 Lua。入口失败时 Unity 记录异常，游戏继续启动，`Game.Instance.Lua.Env` 为 `null`。
- `Game.Update` 按不受时间缩放影响的时钟，每秒调用一次 `LuaEnv.Tick()` 维护引用。窗口事件即时分发，无需轮询 Lua。
- `Game.Shutdown` 在通知 `OnGameShutdown` 之后释放环境。业务代码应在释放前注销 Lua 委托，及时释放持有的 `LuaFunction` 和 `LuaTable`。
- Lua 通过 `CS.Sango.Core.GameLuaApi` 读取 `Version`、`PlatformName`，调用 `Info(message)`。接口定义见 `Assets/Sango/Scripts/Game/Lua/GameLua.cs`。

例如，在上面的模块加入后，C# 可以在主线程执行以下代码。

```csharp
var env = Sango.Core.Game.Instance.Lua.Env;
if (env != null)
{
    var greet = env.LoadString<System.Func<string, string>>(
        "return require('Sango.Greeting')(...)");
    UnityEngine.Debug.Log(greet("主公"));
}
```

## 修改绑定与验证

1. 在 `Assets/Sango/Scripts/Editor/SangoXLuaConfig.cs` 中通过 `LuaCallCSharp` 注册导出类型，通过 `CSharpCallLua` 注册委托或接口。模组使用 `ModLuaFactory`、`ModLuaDispatch` 和 `ModGameCallback`。
2. 修改导出成员、类型或回调签名后，在 Unity 运行 **XLua → Generate Code**。若删除接口导致旧绑定无法编译，可在删除前先执行 **XLua → Clear Generated Code**。
3. 将 `Assets/XLua/Gen/` 下的绑定、`link.xml` 和对应的 `.meta` 一起纳入版本控制。只改 Lua 逻辑无需重新生成。
4. 在 Test Runner 的 EditMode 下运行 `Sango.Tests.EditMode.GameLuaTests` 和 `Sango.Tests.EditMode.ModLuaTests`。发布前另行验证目标设备上的 IL2CPP 包。

## 维护 GameEvent 和剧本数据接口

- 修改 `GameEvent.cs`、`EventBase.cs`、`ScenarioVariables.cs` 或剧情效果元数据后，从仓库根目录运行 `node Tools/GenerateModLua.mjs`。脚本生成 `ModGameSignal.Generated.cs`、`ModGameData.Generated.cs` 和 [LuaReference.md](LuaReference.md)。新增参数类型需在脚本中定义如何转换为 Lua 基础值。检查生成差异和新字段写入限制，再按上节处理 xLua 导出签名变动。
- 对象字段在 `Game/Lua/ModGameData.Objects.cs` 和 `ModGameData.cs` 中声明。关系、装备和库存通过专用方法修改。为新字段选择合适的上下限和游戏通知，在 [指南](LuaMod.md) 中更新字段表。新 Lua 包装函数放入 `Assets/Resources/Sango/ModGame.lua.txt`。
- 订阅首个监听才挂接对应的 C# 委托，最后一个取消时解绑。拍摄和恢复 GameEvent 基线时临时摘下动态监听，避免剧本切换后重复订阅或丢失热重载后的监听。LuaEnv 释放前先执行模组卸载并清空所有委托。
- 回归测试 `ModLuaTests` 会枚举全部公开静态委托，并验证事件参数、计算结果写回、主线程限制、基线还原、失败清理、存档隔离和示例按钮。测试中有进入及退出播放模式的步骤。

## 性能配置

参考腾讯 [xLua 的配置](https://github.com/Tencent/xLua/blob/2.1.16_android_16kb/Assets/XLua/Doc/configure.md)、[FAQ](https://github.com/Tencent/xLua/blob/2.1.16_android_16kb/Assets/XLua/Doc/faq.md) 和 [LuaBehaviour 示例](https://github.com/Tencent/xLua/blob/2.1.16_android_16kb/Assets/XLua/Examples/02_U3DScripting/LuaBehaviour.cs)。

- 共享 LuaEnv，按需加载窗口模块，保存强类型委托，避免点击或拖动时反复编译、反射查找及 `LuaFunction.Call(params object[])`。
- GameEvent 使用生成的静态适配代码。分发时复用监听数组，订阅变化时才复制。桥接仍有数值装箱和坐标串等分配，性能敏感的模组优先使用回合、状态或结算事件。
- 首次按名称访问时建立节点索引，按需缓存组件。Lua 侧缓存解析结果，后续按整数索引读写，避免反复传递控件名。监听器只在实例首次打开时安装，关闭时释放脚本访问句柄。文本转换和 UI 刷新仍可能分配内存。
- 本机 Unity 2022.3.62f3 Windows 编辑器实测「军需筹划」。预热 60 次后，每轮把滑条依次设为 0、0.05、…、1 并循环，共更新 1,000 次。主线程 Profiler 的 `GC.Alloc` 样本由 6,000 减到 1,000，最终显示均为 12 辆、2,400 石。统计为分配次数，不代表字节数，也不涵盖帧末渲染。
- 当前接口传递字符串、基础数值、布尔值和引用对象，不跨边界传递自定义值类型，未启用 `GCOptimize`、`AdditionalProperties`、全量 Unity 类型导出或 C# 热补丁。增加频繁传递的结构体后，再按实际调用和真机 Profiler 结果配置。

## 依赖来源

- [腾讯 xLua 2.1.16_android_16kb](https://github.com/Tencent/xLua/releases/tag/2.1.16_android_16kb)，[源码提交](https://github.com/Tencent/xLua/tree/cc2bfc0d79018c4a274b4fe2ff346c57586eefc1)。许可文件在 `Assets/XLua/LICENSE.txt`。
- 使用 `lua53_2.1.16_android_16kb.tgz`，SHA-256 为 `0f586c73fcb5e344502cbf95aa85e1458eab7d54e7809f3a8e7704415b70f747`。
- `Assets/XLua/` 保留运行时、代码生成器、Unity 默认过滤配置和 `xlua.util`。未引入示例、教程或可选的编辑器统计脚本 `Report.cs`。
- `Assets/Plugins/` 包含 Windows x64、Linux x64、macOS 通用包、Android ARM64 / ARMv7 及 iOS 原生库。桌面插件按系统和 CPU 分配。游戏实际启动平台由 `GameStart.cs` 决定。本次未接入 WebGL。
