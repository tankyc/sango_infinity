# 用 JSON 定制 UGUI 窗口

要让新窗口响应游戏事件并修改剧本数据，请看 [Lua 模组开发指南](../../Project/Assets/Sango/Scripts/Documentation/LuaMod.md)、[GameEvent 回调索引](../../Project/Assets/Sango/Scripts/Documentation/LuaReference.md) 和 [开仓安民示例](LuaCityRelief/)。

从标题页点击「项目」，在项目子界面选择[界面工坊](Designer.md)。可新建窗口，也可以从 117 个原版窗口中选择一个，调整布局、替换素材和文字样式，保存只包含修改的 JSON 补丁。

完整布局可用 Unity 菜单 **Sango → JSON UI → 批量导出所有窗口** 生成，详见[开发与发布](#开发与发布)。将需要的 JSON 放进模组的 `UI/Windows/`，或按节点名称编写更小的补丁。游戏不直接读取 ZIP。

本目录根部的 PNG 预览截图和 ZIP 分发包仅供本地使用，不纳入 Git。保留 `Atlas.html` 和 `AtlasParts/` 以支持素材目录生成和离线图鉴下载，保留 `JsonUiDemo/` 和 `AtlasLab/` 作为可直接使用的示例模组。Unity 的窗口和元件测试还会读取 `JsonUiDemo/`。

制作游戏内编辑器请参阅 [基础元件与预览接口](Widgets.md) 和 [样式、布局与文字描边](Styles.md)。共 85 个内置预制件，可直接修改[基础示例](JsonUiDemo/UI/Windows/window_mod_widgets.json)和[样式图鉴](JsonUiDemo/UI/Windows/window_mod_styles.json)。

选用原游戏 PNG 时可打开[离线素材图鉴](Atlas.html)，也可以从[图集元件试样](Atlas.md)中选择 11 份可单独应用的 JSON 补丁。[示例模组](AtlasLab/) 包含两个可在游戏中打开的窗口。

## 跑通示例

1. 在使用本次代码和预制件的工程或新客户端中，将 [JsonUiDemo](JsonUiDemo/) 整个文件夹复制到 `Build/Mods/`。发布版放在游戏的 `Mods/` 下，确保存在 `Mods/JsonUiDemo/mod.info`。
2. 在模组管理器启用「JSON 界面示例」，重启游戏。点击标题界面右下角的「模组说明」→「元件预览」→「更多样式」。滚动查看指令菜单、人物对话、区域装饰与窗框，点「返回」关闭图鉴。
3. 在 `UI/Windows/window_mod_guide.json` 修改文字和颜色后重启检查。示例无需制作资源包，也不会改变现有启用列表。

游戏内置的 `Build/Content/UI/Windows/window_dialog5.json` 是完整重建示例。它沿用原来的 `UIDialog` 控制器。游戏打开对话时会用实际台词覆盖模板文字，可以改 `content` 的字号、位置或颜色来观察效果。

## 文件查找和覆盖

每个文件只描述一个窗口。文件名必须与调用 `Window.Instance.Open("window_start")` 时的名字完全一致，扩展名为 `.json`。目录不递归。先读取游戏内容目录的 `UI/Windows`，再按启用顺序登记各模组根目录下的 `UI/Windows`。

| mode | 用途 | 要提供的内容 |
| --- | --- | --- |
| `patch` | 修改原有窗口或低优先级模组的窗口 | 按顺序执行的节点补丁。省略的属性保持原值 |
| `create` | 新增独立窗口 | 从父到子排列的节点。文件名以 `window_mod_` 开头，保留游戏已有的 `window_mod_manager` |
| `rebuild` | 从现有窗口导出的完整布局重新生成 | JSON 决定层级和布局，配套组件表保存控制器、脚本字段、事件和 Unity 资源引用 |

后加载的完整布局覆盖之前的布局及补丁，其后的补丁按启用顺序叠加。若只有补丁，使用同名原预制体作为底层。解析、路径、绑定或资源出错时会丢弃本次构造的临时树，跳过出错文件，重试其余配置。查找日志中的 `[JSON UI]` 可定位文件。没有可用配置时回到原创建流程。

### 修改原窗口

把下列内容保存为 `UI/Windows/window_dialog5.json` 即可调整对话框。无需复制整份布局。

```json
{
  "version": 1,
  "mode": "patch",
  "nodes": [
    { "path": "bg_panel2/content", "fontSize": 30, "color": "#FFF0CF" },
    { "path": "bg_panel2", "pos": [0, 185] },
    { "path": "bg_panel2/bg_4", "active": false }
  ]
}
```

- `path` 从窗口根节点开始，空字符串代表根节点。同名兄弟可用从零开始的子索引路径，例如 `#1/2` 表示根下第 2 个子节点里的第 3 个子节点。路径以执行该条补丁时的层级为准。
- 同时写 `name` 和 `kind` 会在 `path` 指向的父节点下追加控件。后续补丁可以直接引用它。隐藏已有节点用 `active: false`，保留原控制器引用。
- `create` 和 `rebuild` 的第 0 个节点是根节点，其余节点用 `parent` 指向数组中更早的节点。重建时每个数组下标对应一个固定的组件槽，保留节点数、名称和槽位顺序。用 `parent` 和 `sibling` 改层级及显示顺序。改变层级之前检查原脚本和动画是否依赖路径。

### 字段速查

| 字段 | 说明 |
| --- | --- |
| `kind` | 基础控件有 `panel`、`text`、`image`、`rawImage`、`button`。基础按钮文字用子级 text。也可用 [ui.* 元件](Widgets.md)，如 `ui.confirm` 自带可改文字 |
| `textColor`、`detail`、`placeholder` | 元件主文字颜色、属性数值、输入提示 |
| `highlighted`、`pressed`、`disabled`、`sliced` | 按钮悬停、按下、禁用图路径和九宫格开关。普通态用 `sprite`，详见[换图说明](Designer.md) |
| `outline`、`outlineWidth`、`outlineColor`、`gray` | 选择 TextOutline、Outline、Shadow 或 none，设置宽度、颜色和灰度。参阅[示例](Styles.md) |
| `layout` | 修改自动布局组和子项尺寸，支持行、列、网格、自由摆放。字段按需填写，未提供的值保持原样 |
| `value`、`isOn`、`options`、`selected` | 滑条或进度 0 至 1、开关布尔值、下拉字符串数组、选中项下标（从 0 开始） |
| `min`、`max`、`pivot` | 二维锚点和轴心。铺满父级用 min [0,0]、max [1,1]、size [0,0] |
| `pos`、`size` | UGUI 锚点坐标 [x,y] 或 [x,y,z]，尺寸增量 [w,h]。Y 向上 |
| `scale`、`rotation` | 局部缩放 [x,y,z]、四元数 [x,y,z,w] |
| `screenFit`、`referenceSize` | `height` 等高、`width` 等宽、`cover` 自动铺满、`none` 关闭。设计宽高默认为 [1920,1080]，两个值都须大于等于 1。适用于 RectTransform |
| `active`、`layer`、`sibling`、`order` | 子节点显隐、Unity 层、同级索引、Canvas 排序值。根节点显隐由窗口生命周期管理 |
| `text`、`fontSize`、`alignment` | 文本、字号、Unity TextAnchor 数值 0 至 8，4 为居中 |
| `color`、`rgba` | HTML 颜色，如 #FFE9BCFF，或四个浮点分量，color 优先 |
| `sprite`、`texture` | Image 或 RawImage 的资源，支持 `Assets/UI/...` 和 `mod://模组Id/相对路径`。后者访问模组 Private 目录。空字符串清除资源 |
| `raycast`、`interactable` | Graphic 接收射线、Selectable 允许交互。新增文字和普通图片默认不阻挡点击 |
| `click` | 按钮支持 `close`、`open:window_mod_guide`。自建窗口还支持 `lua:add`，调用创建该窗口的模组脚本 |
| `change` | 自建窗口的输入框结束编辑、开关/滑动条/滚动条/下拉框值改变时触发，例如 `lua:slide`。参见[工坊教程](Designer.md#用-lua-制作功能窗口)和[完整示例](LuaBudget/) |

每文件上限 4 MiB、4096 条节点记录、64 层。未知字段、非法索引、非法资源路径、重复字段会拒绝加载该文件。运行时不接受 JSON 指定任意脚本类型、方法或实例 ID。布局组、动画、全局大字体和业务脚本仍按原顺序生效，可能覆盖静态初值。

### 全屏背景示例

假设原窗口的全屏父节点下有一个名为 `Background` 的子节点，以下补丁让背景按设计高度等比缩放。画面居中，超出屏幕的部分不可见。换成 `"width"` 可按宽度适配，换成 `"cover"` 可在不同比例下铺满屏幕。详见[工坊全屏适配](Designer.md#全屏适配)。

```json
{
  "version": 1,
  "mode": "patch",
  "nodes": [
    { "path": "Background", "screenFit": "height", "referenceSize": [1920, 1080] }
  ]
}
```

未指定 `screenFit` 时沿用原有配置。补丁可用 `"screenFit":"none"` 关闭已有适配，此时省略 `referenceSize`。开启适配时由组件管理位置、尺寸、缩放和锚点，原始参数保留用于恢复。

## 开发与发布

在 Unity 的 Project 面板选中 `Assets/Mods/Content/Assets/UI/Prefab/window_*.prefab`，使用 **Sango → JSON UI → 导出选中窗口**，或使用 **批量导出所有窗口**。推荐先选一个空的输出目录。导出会写入所选目录下的同名 JSON，并生成或更新工程内 `Assets/Mods/Content/Assets/UI/Bindings/<窗口名>.asset`。批量操作会覆盖同名导出文件。只把要启用的 JSON 放到内容或模组目录。

- 随客户端发布时同步构建 Content 资源包和玩家程序。组件表与 JSON 需要来自同一版本的窗口。IL2CPP 构建会从组件表产生额外的 UnityLinker 保留清单。
- 有组件表时，重建流程从空节点开始，无需实例化原窗口预制体。粒子叶节点使用原独立特效资源。没有组件表的旧资源包可复用同名预制体的组件并应用 JSON 布局。新增窗口只依赖 JSON 和用到的资源。
- 模组作者分发 JSON、自有资源和使用到的 `Lua/` 目录。开发调试可在主线程调用 `Window.Instance.ReloadLayouts(Sango.Mod.ModManager.Instance.mEnabledModList)`。这只刷新布局。打开中的单实例在关闭后下次创建时换版，旧池随空闲超时释放。没有每帧扫描文件。
- 标题窗口在登记后预读，首次创建加载窗口时预读 `window_game`。其他窗口按需读取，也可在加载阶段调用 `Window.Instance.PrefetchLayout(name)`。预读只处理 I/O 和解析。构建 Unity 对象仍在主线程执行。大窗口优先分发局部补丁，完整重建可以在加载阶段用 `CreateWindow` 提前构造已配置的单实例。
- 单实例复用原窗口缓存。多实例通过 `OpenNew` 使用按配置隔离的模板池，模板只执行一次字体缩放和按钮音效绑定。改动配置后再次登记会更换池键。

## 验收

在 Unity Test Runner 的 EditMode 运行 `Sango.Tests.EditMode.JsonWindowTests` 和 `Sango.Tests.EditMode.JsonWidgetTests`。全量测试逐个读取现有窗口，导出、序列化、解析，在不传入原窗口预制体的情况下重建。比较节点顺序、布局、组件类型、脚本序列化数据、内部引用、外部资源、持久事件和主要原生组件属性。元件测试覆盖预制件、预览回写、补丁、非法配置和节点预算。另有用例进入 Play Mode 测试下拉选择、按钮关闭和多实例复用。

性能测试用 Unity 的 `GC.Alloc` 记录器检查 10,000 次已缓存的 `CreateWindow` 查询。此指标只覆盖缓存命中，首次构造、游戏逻辑、日志、布局和渲染需要单独计时。

运行 `Sango.Tests.EditMode.JsonAppearanceTests` 检查布局回写、旧窗口描边切换、网格与材质。打包时请同时更新玩家程序、`OutlineMat` 及其依赖的 `UI/TextOutline` 着色器。脚本写入的顶点数据与旧版着色器不兼容。
