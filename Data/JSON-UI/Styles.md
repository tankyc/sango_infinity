# 窗口样式、布局修改与文字描边

[安装示例模组](README.md) · [样式图鉴 JSON](JsonUiDemo/UI/Windows/window_mod_styles.json) · [21 个基础元件与编辑接口](Widgets.md) · [批量导出原窗口 JSON](README.md#开发与发布)

在使用新代码和新资源的客户端里打开「模组说明」→「元件预览」→「更多样式」。向下滚动可查看菜单、人物对话和窗框。两页示例共同使用了元件库中的全部 85 种预制件。图鉴只展示样式，排序、翻页、武将选择等业务动作由使用方绑定。

## 直接修改现有窗口

在模组下新建 `UI/Windows/window_dialog5.json`，可单独改变原对话文字的描边和位置。原控制器仍会更新台词。

```json
{
  "version": 1,
  "mode": "patch",
  "nodes": [
    {
      "path": "bg_panel2/content",
      "pos": [0, 10],
      "outline": "TextOutline",
      "outlineWidth": 1.5,
      "outlineColor": "#281A10FF",
      "gray": false
    }
  ]
}
```

本次[批量导出](README.md#开发与发布)的 117 份窗口 JSON 共包含 5,999 个带 `layout` 的节点和 4,239 个使用 `TextOutline` 的文字节点。在文件中搜索相应字段即可定位。推荐直接给目标窗口写小补丁。新样式元件可在 `create` 或 `patch` 中添加。完整重建仍要保持组件槽位和节点名称。

## 让布局跟随内容

以下示例给内框的内容区添加两列网格。修改 `columns`、`cellSize` 和 `spacing` 后可将同一组按钮改成一列或多列。

```json
{
  "version": 1,
  "mode": "create",
  "nodes": [
    {"name":"window_mod_commands","kind":"panel","min":[0,0],"max":[1,1],"size":[0,0]},
    {"name":"Commands","kind":"ui.panel","parent":0,"size":[360,168],
     "layout":{"type":"grid","columns":2,"cellSize":[140,40],"spacing":[10,8],"padding":[12,12,10,10],"childAlignment":4}},
    {"name":"Hire","kind":"ui.buttonGreen","parent":1,"text":"登庸","outline":"TextOutline"},
    {"name":"Train","kind":"ui.buttonUnit","parent":1,"text":"训练","outline":"TextOutline"},
    {"name":"Back","kind":"ui.menuBack","parent":1,"text":"返回","click":"close"}
  ]
}
```

| layout 字段 | 说明 |
| --- | --- |
| `type` | `row` 横排、`column` 竖排、`grid` 网格、`free` 停用自动排列。修改现有组可省略类型 |
| `padding` | 四个整数，依次是左、右、上、下 |
| `spacing` | [横向间距, 纵向间距]，横排取前者，竖排取后者 |
| `childAlignment` | UGUI TextAnchor 数值 0 到 8，0 左上、4 居中、8 右下 |
| `cellSize` | 网格单元 [宽, 高]，两项和加过间距的步长均须为正 |
| `columns`、`rows` | 固定列数或固定行数，只填一个。0 恢复自动排列 |
| `controlWidth`、`controlHeight` | 横竖布局组是否接管子项的宽度、高度 |
| `expandWidth`、`expandHeight`、`reverse` | 横竖布局组是否分配剩余宽高、反转排列顺序 |
| `minimum`、`preferred`、`flexible` | 子项 LayoutElement 的最小尺寸、期望尺寸和伸缩权重，均为 [宽, 高]。-1 表示不指定这个维度 |
| `ignore` | 为 true 时子项退出父级排列，可自行设置 `pos` 等属性 |

排列参数作用在内容区，子项参数作用在本节点。对 `ui.list` 设置 `layout` 会修改 Viewport/Content 下的竖排组。只想改成员先后顺序可使用 `sibling`。当父级自动排列时，直接修改子节点 `pos` 可能被覆盖。网格始终由父级 `cellSize` 决定单元大小。

为保留已有脚本引用，补丁不销毁原来的布局组件。已有横排、竖排和网格可以修改参数或用 `free` 停用，跨类型替换会拒绝该补丁。新建窗口可换用 `ui.row`、`ui.column`、`ui.grid`，也可在普通容器上指定 `layout.type`。编辑器通过 `new JsonWindowLayout.Layout { ... }.Apply(gameObject)` 修改现有组，拖动结束时调用 `widget.Capture(node)`，普通节点使用 `node.layout = JsonWindowLayout.Layout.Capture(gameObject)`。

## 描边选项

| 字段 | 作用 |
| --- | --- |
| `outline` | `TextOutline` 使用游戏脚本和共享材质，`Outline` 使用 UGUI 四向描边，`Shadow` 使用 UGUI 阴影，`none` 关闭描边和阴影 |
| `outlineWidth` | 0 到 8，可用小数。常用范围为 1 到 2。UGUI 效果使用 [宽度, -宽度] 偏移 |
| `outlineColor` | HTML 颜色，示例为 `#17110CFF`。导出按 8 位颜色表示，同色重建时保留原组件的浮点精度 |
| `gray` | 仅用于 TextOutline，灰度同时作用于文字和描边 |

不填任何效果字段会保留原样。只写颜色、宽度或灰度时会使用 TextOutline。切换效果时停用旧组件，保留原引用。可在基础 `text`、原窗口的 Text 节点、具有 `WidgetFields.Outline` 的元件上设置。复合元件统一作用于标题和数值、输入文字和提示，或下拉标题和选项。需要分别处理时使用指向内部 Text 的后续补丁。

可在 Unity 编辑器的 World Space Canvas 中对比原文字、1 / 2 / 3 像素黑边和 4 像素红边，并检查半透明、灰度和 RectMask2D 裁剪效果。

### TextOutline 优化与边界

- [脚本](../../Project/Assets/Sango/Scripts/UI/Tools/TextOutline.cs) 在 VertexHelper 内直接修改四顶点字形，保留索引。处理旋转 UV，跳过零面积字形，兼容已展开的三角形流。原窗口里 232 个文字对象有重复脚本，已避免二次扩张。项目中的 UGUI Text 已通过 FontUpdateTracker 跟踪字体纹理更新，移除了每个脚本的全局事件和延时协程。
- [着色器](../../Project/Assets/Sango/Shader/UI-TextOutline.shader) 将正文与描边在一次 Pass 中合成，透明度统一应用一次。宽度不超过 2 时用 8 个方向采样，粗描边保留 12 个方向。额外需要的 Canvas 顶点通道从 5 个减到 2 个，保留其他组件已有的通道。脚本与新着色器需一起发布，原 OutlineMat 材质和 GUID 保留。
- Windows Unity 2022.3.62f3 编辑器中，预热后每次构造 256 个四边形并调用 ModifyMesh，重复 200 次。旧版两次共耗时分别为 299.72 和 299.59 ms，新版分别为 80.04 和 81.85 ms。两组包含约 29 ms 的网格输入构造，主线程均无 GC.Alloc 事件。每次输出顶点从 1,536 减至 1,024。
- 图鉴展开为 245 个 Transform。独立预览场景中，预热后 10 次平均解析 0.80 ms、构建 22.27 ms、首次强制更新画布 6.75 ms。移动外层窗框并强制更新画布 500 次约 180 ms，记录到 0 次 GC.Alloc。建议按需打开、复用窗口，用拖拽预览移动单个元件。样式图鉴使用短列表演示，未做长列表虚拟化。
- 这些测量未包含 GPU 渲染和冷加载。首次构建成本、不同分辨率、移动端纹理带宽与批次仍需在目标设备检查。新采样会改变少量边缘像素。观察粗描边和小字号时请使用实际游戏分辨率。

## 新增的 64 个样式

下表列出对应的 Common 美术来源。运行时按 `kind` 选择预制件，不能用 JSON 指定任意资源作为元件。通用字段、按钮动作及预览接口见[基础元件](Widgets.md)。

| 类别 | kind | 用途 | 默认宽 × 高 | 美术来源 |
| --- | --- | --- | --- | --- |
| 窗框 | `ui.windowClassic` | 政令窗框 | 720 × 480 | `win_frame` |
| 窗框 | `ui.windowCorner` | 卷角窗框 | 620 × 400 | `win_frame6` |
| 窗框 | `ui.frameEdge` | 上下饰边 | 320 × 200 | `win_frame4` |
| 窗框 | `ui.framePaper` | 底纹内框 | 320 × 200 | `win_frame5` |
| 区域 | `ui.areaLine` | 四边线框 | 260 × 150 | `area_1` |
| 区域 | `ui.areaFill` | 填充线框 | 260 × 150 | `area_2` |
| 区域 | `ui.areaCorner` | 四角装饰 | 260 × 150 | `area_3` |
| 区域 | `ui.areaDouble` | 双重边角 | 260 × 150 | `area_5` |
| 区域 | `ui.areaBand` | 横纹区域 | 260 × 150 | `area_6` |
| 对话 | `ui.dialog` | 对话底板 | 640 × 192 | `bg_panel2` |
| 对话 | `ui.speech` | 人物对话 | 680 × 212 | `bg_panel` |
| 人物 | `ui.portraitThin` | 窄边头像 | 76 × 90 | `head_2` |
| 人物 | `ui.personCard` | 武将名牌 | 92 × 150 | `person_1` |
| 标题 | `ui.titleRed` | 朱红标题 | 150 × 34 | `lit_title_red` |
| 标题 | `ui.titleGreen` | 翠绿标题 | 150 × 34 | `lit_title_green` |
| 标题 | `ui.titleJade` | 浅绿标题 | 150 × 34 | `lit_title_light_green` |
| 标题 | `ui.titlePink` | 粉色标题 | 150 × 34 | `lit_title_pink` |
| 表格 | `ui.cell` | 带线文本格 | 132 × 30 | `textItem` |
| 表格 | `ui.cellDark` | 深底文本格 | 132 × 30 | `textField_1` |
| 表格 | `ui.cellLight` | 浅底文本格 | 132 × 30 | `textField_4` |
| 表格 | `ui.paragraph` | 多行说明框 | 360 × 108 | `textField_8` |
| 表格 | `ui.cellHeader` | 表头文本格 | 132 × 30 | `textField_9` |
| 属性 | `ui.statWide` | 宽属性栏 | 300 × 34 | `textField_3` |
| 属性 | `ui.statCompact` | 紧凑属性栏 | 168 × 28 | `textField_5` |
| 属性 | `ui.statLight` | 浅底属性栏 | 192 × 30 | `textField_6` |
| 属性 | `ui.statBlue` | 蓝底属性栏 | 192 × 30 | `textField_7` |
| 属性 | `ui.statMenu` | 菜单属性栏 | 192 × 30 | `textField_10` |
| 属性 | `ui.statAction` | 行动力栏 | 214 × 36 | `action_value` |
| 属性 | `ui.statLevel` | 兵种适性栏 | 154 × 30 | `troop_type_lv_field` |
| 属性 | `ui.statIcon` | 带图标属性栏 | 220 × 34 | `textField_with_midIcon` |
| 显示 | `ui.lineFine` | 细分隔线 | 240 × 3 | `line2` |
| 显示 | `ui.energy` | 气力条 | 200 × 14 | `energyframe` |
| 按钮 | `ui.buttonGreen` | 登庸按钮 | 116 × 40 | `button_2` |
| 按钮 | `ui.buttonOrder` | 政令按钮 | 116 × 40 | `button_3` |
| 按钮 | `ui.buttonUnit` | 编制按钮 | 118 × 32 | `button_4` |
| 按钮 | `ui.buttonSmall` | 小型按钮 | 90 × 30 | `button_5` |
| 按钮 | `ui.buttonAll` | 一并操作 | 90 × 36 | `button_all` |
| 按钮 | `ui.buttonBlue` | 深蓝按钮 | 100 × 32 | `button_deep_blue` |
| 按钮 | `ui.buttonViolet` | 紫圆按钮 | 96 × 36 | `button_egg_purple` |
| 按钮 | `ui.buttonPurple` | 紫色按钮 | 96 × 36 | `button_purple` |
| 按钮 | `ui.buttonBack` | 小型取消 | 92 × 30 | `cancelButton` |
| 按钮 | `ui.buttonSky` | 浅蓝按钮 | 116 × 34 | `zi_light_blue_btn` |
| 按钮 | `ui.buttonGold` | 淡黄按钮 | 116 × 34 | `zi_light_yellow_btn` |
| 按钮 | `ui.buttonGoldShort` | 淡黄短按钮 | 88 × 34 | `zi_light_yellow_short_btn` |
| 菜单 | `ui.menuOk` | 菜单确定 | 96 × 46 | `menu_okBtn` |
| 菜单 | `ui.menuBack` | 菜单返回 | 96 × 46 | `menu_retunBtn` |
| 菜单 | `ui.menuMain` | 主菜单按钮 | 350 × 54 | `menu_item_btn` |
| 菜单 | `ui.menuCommand` | 指令菜单 | 130 × 34 | `menuItem` |
| 菜单 | `ui.menuCity` | 都市菜单 | 96 × 34 | `menuItem2` |
| 菜单 | `ui.menuTurn` | 进度菜单 | 138 × 34 | `menuItem3` |
| 菜单 | `ui.menuSub` | 二级菜单 | 130 × 32 | `menuSubItem1` |
| 菜单 | `ui.menuSubAlt` | 二级菜单窄 | 130 × 32 | `menuSubItem2` |
| 表格 | `ui.sort` | 排序表头 | 112 × 32 | `sort_button_1` |
| 图标 | `ui.collapse` | 收起 | 28 × 24 | `mini_btn` |
| 图标 | `ui.expand` | 展开 | 28 × 24 | `max_btn` |
| 图标 | `ui.previous` | 上一页 | 30 × 30 | `page/prevPage` |
| 图标 | `ui.next` | 下一页 | 30 × 30 | `page/nextPage` |
| 表格 | `ui.select` | 选择标记 | 24 × 24 | `selectItem` |
| 切换 | `ui.toggleRange` | 范围切换 | 98 × 32 | `toggle_2` |
| 切换 | `ui.toggleBlue` | 浅蓝切换 | 90 × 30 | `toggle_light_blue` |
| 切换 | `ui.toggleSetting` | 设置选项卡 | 178 × 38 | `toggle_setting` |
| 输入 | `ui.inputMenu` | 菜单输入框 | 188 × 40 | `InputField2` |
| 输入 | `ui.scrollHorizontal` | 横向滚动条 | 234 × 18 | `Scrollbar_h` |
| 输入 | `ui.scrollVertical` | 纵向滚动条 | 18 × 180 | `Scrollbar_v` |
