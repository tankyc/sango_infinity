# 游戏内界面编辑器的元件库

[示例模组](JsonUiDemo/) · [完整窗口 JSON](JsonUiDemo/UI/Windows/window_mod_widgets.json) · [加载顺序和重建流程](README.md)

在新客户端中启用「JSON 界面示例」，重启后点击标题界面右下角的「模组说明」→「元件预览」。此窗口含 37 个元件实例和一个根节点，展开后共 125 个 Transform。点击「更多样式」可查看[另外 64 种样式和布局、描边示例](Styles.md)。示例里的输入和选择只改变控件状态，关闭窗口不会修改存档。窗口缓存可能保留上次操作的值。

## 审计结论

| 关注点 | 检查结果和处理 |
| --- | --- |
| 误带游戏事件 | 工程中 `UI/Prefab/Common` 的 136 个预制件里，46 个含 Button 持久事件记录。确定和取消按钮均留有 `OnBtnNextTurn` 方法名。该记录本身不能证明点击时一定会执行。新预制件只取原画和样式，重建 UGUI 引用并逐个检查脚本类型和持久事件。 |
| 模组权限 | JSON 的 `kind` 只能选择登记的元件和基础控件。元件预制件随客户端发布，配置不能指定预制件路径、脚本或任意方法。按钮只支持关闭当前窗口或打开允许的自建窗口。游戏原组件表和外部代码模组仍属于受信任代码与资源，不受这层限制保护。 |
| 原窗口兼容 | 旧窗口采用 `patch` 追加元件，修改原按钮的 `click` 会保留已有 UnityEvent。要独立行为时新增按钮。完整 `rebuild` 要保持组件槽的名称、数量和顺序，移动节点还要检查脚本路径和动画。重新导出的 JSON 与组件表须匹配。 |
| 预览隔离 | `BuildPreview` 只接受 `create`，不挂游戏窗口、点击脚本和独立画布。默认通过 CanvasGroup 屏蔽指针命中并保留控件本身的可交互状态。传入 `interactive: true` 可试用控件。[界面工坊](Designer.md)单独处理退出预览，拦截打开游戏窗口的动作。 |
| 开销上限 | 文件不超过 4 MiB，最多 4096 条记录。创建和补丁新增节点时，连同已存在的节点和预制件内部节点一起计入每窗 4096 个 Transform 的上限。下拉最多 64 个选项，每项最多 128 个 UTF-16 代码单元。运行时弹出的列表和输入光标等临时对象另计。 |
| 资源驻留 | 首次使用时同步加载相应模板，最多缓存 85 种。审计时依赖 142 张 PNG，源文件合计 1,258,076 字节。实际纹理内存、字体和包体需用目标平台构建验证，留意 Resources 与 Content 包重复收录贴图。 |

## 元件面板

运行时读取 `Sango.UI.JsonWidgetLibrary.Items`。按 `Category` 分组，用 `Title` 显示名称，保存稳定的 `Id`。属性面板按 `Fields` 位标记决定显示哪些编辑项。枚举清单无需加载预制件。模板目录在 [Assets/Sango/Resources/JsonUI/Widgets](../../Project/Assets/Sango/Resources/JsonUI/Widgets)。

| 组 | kind | 作用 | 默认宽 × 高 | 主要字段或布局规则 |
| --- | --- | --- | --- | --- |
| 容器 | `ui.window` | 标题窗框 | 720 × 480 | `text`，子级放在 Content |
| 容器 | `ui.panel` | 内框 | 320 × 200 | 子级放在 Content |
| 容器 | `ui.row` | 横排 | 360 × 48 | 子项间距 6 |
| 容器 | `ui.column` | 竖排 | 240 × 200 | 子项间距 6 |
| 容器 | `ui.grid` | 网格 | 328 × 160 | 格子 104 × 44，间距 8 |
| 容器 | `ui.list` | 纵向滚动 | 300 × 180 | 子级放在 Viewport/Content，自动计算高度，适合短列表 |
| 显示 | `ui.label` | 正文 | 220 × 32 | `text` |
| 显示 | `ui.title` | 标题条 | 150 × 36 | `text` |
| 显示 | `ui.stat` | 属性与数值 | 220 × 34 | `text` 为左侧标题，`detail` 为右侧字符串 |
| 显示 | `ui.portrait` | 头像框 | 85 × 102 | `texture` 指定头像，`sprite` 指定外框 |
| 显示 | `ui.progress` | 进度条 | 220 × 16 | `value` 从 0 到 1 |
| 显示 | `ui.line` | 分隔线 | 240 × 3 | `color` |
| 操作 | `ui.button` | 普通按钮 | 132 × 44 | `text`、`click` |
| 操作 | `ui.confirm` | 确定 | 100 × 44 | `text`、`click` |
| 操作 | `ui.cancel` | 取消 | 100 × 44 | `text`、`click` |
| 操作 | `ui.tab` | 标签式开关 | 136 × 40 | `text`、`isOn`，各项独立 |
| 输入 | `ui.check` | 复选框 | 172 × 36 | `text`、`isOn` |
| 输入 | `ui.input` | 文本输入 | 220 × 42 | `text`、`placeholder` |
| 输入 | `ui.number` | 整数输入 | 132 × 42 | `text` 是字符串，`placeholder` |
| 输入 | `ui.slider` | 滑动条 | 220 × 26 | `value` 从 0 到 1 |
| 输入 | `ui.dropdown` | 下拉选择 | 220 × 42 | `options` 字符串数组，`selected` 从 0 开始 |

带主文字的元件支持 `fontSize`、`textColor` 和 `alignment`。带图片的元件用 `sprite`、`color` 设置主图。`raycast` 作用在主图形上，禁用整个交互控件用 `interactable: false`。位置、锚点和尺寸沿用[通用字段](README.md)。属性和选中值为初始化数据，需要游戏侧另外绑定业务行为。

## 拼装和修改

`create` 的根使用基础控件，下面的节点按父索引排列。内置容器会自动把子项放进内容区。布局组自动控制子项位置，拖动排序请改 `sibling`。普通自由布局用 `pos`。

```json
{
  "version": 1,
  "mode": "create",
  "nodes": [
    {"name":"window_mod_info","kind":"panel","min":[0,0],"max":[1,1],"size":[0,0],"order":310},
    {"name":"Info","kind":"ui.window","parent":0,"size":[560,320],"text":"军需"},
    {"name":"Stock","kind":"ui.stat","parent":1,"pos":[0,32],"text":"兵粮","detail":"12,000"},
    {"name":"Done","kind":"ui.confirm","parent":1,"pos":[0,-60],"click":"close"}
  ]
}
```

给旧窗口加元件时，将 `patch` 保存到模组的同名窗口文件。新增时 `path` 指向父级。修改已有元件时省略 `kind` 和 `name`，路径指向实际层级，包括内部的 Content。以下补丁在根下新增内框和按钮，再修改该按钮的文字。

```json
{
  "version": 1,
  "mode": "patch",
  "nodes": [
    {"path":"","name":"HelpBar","kind":"ui.panel","size":[210,80],"pos":[0,-180]},
    {"path":"HelpBar","name":"Help","kind":"ui.button","click":"open:window_mod_info"},
    {"path":"HelpBar/Content/Help","text":"查看军需"}
  ]
}
```

## 接入游戏内编辑器

以下 C# 片段使用 `Sango.UI`、`UnityEngine`。把预览挂在编辑器自己的画布下，用独立的选框层接收指针和拖拽。传入的位置要先转换成目标父级锚点坐标。所有 Unity 对象操作在主线程完成。

```csharp
// 选中元件面板的一项。designArea 为编辑画布中的 RectTransform。
if (!JsonWidgetLibrary.TryGet("ui.confirm", out var item)) return;
var node = item.NewNode("Done", 0);
node.text = "返回";
node.click = "close";
var ghost = JsonWidgetLibrary.Preview(node, designArea);
var rect = (RectTransform)ghost.transform;

// 拖动期间只改已有对象的位置。
rect.anchoredPosition = new Vector2(120, -60);

// 松开时提交一次。若只改几何属性，可改用 node.CaptureTransform(rect)。
ghost.Capture(node);
var draft = new JsonWindowLayout
{
    version = 1, mode = "create",
    nodes = new[] {
        new JsonWindowLayout.Node {
            name = "window_mod_info", kind = "panel",
            min = new float[] { 0, 0 }, max = new float[] { 1, 1 }, size = new float[] { 0, 0 }
        },
        node
    }
};
UnityEngine.Object.Destroy(ghost.gameObject);

// 重新打开草稿时构造一次。下标 1 指向按钮，不受按钮内部 Label 层级影响。
var parsed = JsonWindowLayout.Parse(draft.ToJson());
var views = parsed.BuildPreview(designArea);
views[1].anchoredPosition = new Vector2(60, -40);
parsed.nodes[1].CaptureTransform(views[1]);
string json = parsed.ToJson();
JsonWindowLayout.Parse(json); // 保存前检查文档格式和字段范围
UnityEngine.Object.Destroy(views[0].gameObject); // 离开编辑器或切换文档时释放
```

- 修改原窗口时用 `item.NewPatchNode("Done", "bg_panel2")` 创建追加记录。单元件预览的父级由编辑器提供。保存为 `mode = "patch"` 时不要写 `parent`。目标路径、资源存在性和展开后的数量要用实际构建验证。
- `JsonWidget.Capture` 将控件当前状态和几何属性回写到一个节点。图片路径、事件、节点名、父级和同级顺序由文档维护。换父级或增删节点须同步修正其他节点的索引。不要从预览树递归导出装饰节点。
- 外部文档先调用 `JsonWindowLayout.Parse`。保存时写入目标模组的 `UI/Windows/<窗口名>.json` 并检查 UTF-8 字节数。应用时按 [README](README.md) 重新登记布局。编辑器还需自行实现选框、撤销栈、文件管理和原窗口底图。
- 添加一种新元件时更新 [JsonWidgetLibrary](../../Project/Assets/Sango/Scripts/UI/JsonWidgetLibrary.cs) 和 [JsonWidgetBuilder](../../Project/Assets/Sango/Scripts/Editor/JsonWidgetBuilder.cs)，在 Unity 执行 **Sango → JSON UI → 重新生成内置元件**。此命令覆盖同名预制件，需把样式修改保存在生成器里。同步更新示例和测试，随新客户端发布。

## 性能与验证

在 Windows 的 Unity 2022.3.62f3 编辑器测量。耗时是本次采样结果。测试用 `GC.Alloc` 记录当前线程分配事件，未测 GPU、IL2CPP、移动端和首次冷加载。

| 操作 | 测量结果 |
| --- | --- |
| 非激活父节点下连续 10,000 次查元件并修改 anchoredPosition | 4.682 ms，0 次 GC.Alloc |
| 缓存命中的 10,000 次 CreateWindow | 1.548 ms，0 次 GC.Alloc |
| 独立预览场景中，激活原先的 123 节点样例（添加「更多样式」前），仅强制更新 Canvas 500 次 | 10.59 ms，0 次 GC.Alloc |
| 同场景查询元件、移动整个窗框并强制更新 Canvas 500 次 | 两次分别 14.58 和 14.41 ms，0 次 GC.Alloc |
| 同场景预热后构建 10 次，平均每次 | 解析 0.35 ms，构建 9.01 ms，首次更新画布 3.82 ms，未计销毁 |

前两项为 Unity Test Runner 回归项。后三项在独立 World Space Canvas 下调用 `Canvas.ForceUpdateCanvases()`，没有执行相机渲染。移动的是不受布局组控制的外层窗框。改变布局组尺寸、修改文字、展开下拉或大列表滚动会有额外开销。

拖动时复用实例，仅在放下时调用 `Capture` 或 `CaptureTransform`。解析、序列化和回写会分配数组或字符串。元件清单建议用文字或缓存缩略图，避免打开面板就实例化所有样例。`ui.list` 使用 ScrollRect 和布局组，未做长列表虚拟化。大量数据请复用可见行。
