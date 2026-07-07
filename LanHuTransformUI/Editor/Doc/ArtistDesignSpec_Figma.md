# Figma 美术设计规范 — 蓝湖导出 Unity

> 本规范适用于：**Figma 设计稿 → 蓝湖（Figma 插件同步）→ Unity LanHuTransformUI 自动生成 UGUI**。
>
> 通用命名标签、九宫格、蒙版、公共资源规则见 [总览索引](ArtistDesignSpec_INDEX.md)。
>
> 最后同步：基于插件源码反推（HEAD-pending，2026-06-11）

---

## 1. 工作流程

1. 在 Figma 中按本规范搭建界面（Frame、命名、层级、切图标记）
2. 使用**蓝湖 Figma 插件**上传 / 同步到蓝湖项目
3. 程序在 Unity 打开「蓝湖 UI 浏览器」，选择设计图，执行「批量生成」
4. 检查 Console 日志与场景节点，必要时由程序保存 Prefab

**关键原则**：插件读取的是蓝湖存储的 sketch JSON（`artboard` 格式），不是直接读 Figma 文件。Figma 中的命名与结构必须在同步到蓝湖后仍保持一致。

---

## 2. 画板（Frame）设置

| 项目 | 规范 | 原因 |
|------|------|------|
| **画板尺寸** | 使用项目约定的设计分辨率，如 `1080 × 2340` | Unity Canvas `referenceResolution` 会同步为该尺寸，所有坐标 1:1 |
| **画板类型** | 顶层使用 Frame（非 Group 散落） | 保证有明确的 board 宽高与图层树根节点 |
| **坐标原点** | 保持 Figma 默认左上角坐标系 | 与插件解析的 `frame.left/top` 一致 |
| **导出倍率** | 与项目约定一致（蓝湖 `meta.sliceScale`，常见 `@2x` / `@4x`） | 影响切图实际像素；九宫格 border 数值需与**最终切图像素**对应 |

> Figma 图层顺序：**背景在下、前景在上**（与 Figma 图层面板一致）。插件**不会**反转 Figma 的图层顺序。

---

## 3. 图层命名

### 3.1 基本规则

- 使用**英文、拼音或中文**均可，但标签段必须用 `_` 连接
- 标签可出现在名称任意位置：`btn_bg_com_9s_src` ✅
- 同一 Frame 内，需要导出切图的图层名**不要重复**
- 避免使用文件系统非法字符（`\ / : * ? " < > |`），插件会自动替换为 `_`

### 3.2 功能标签速查

| 目的 | 命名方式 | Figma 操作 |
|------|---------|-----------|
| 普通图片 | `icon_shop` | 图层标记蓝湖导出切图 |
| 公共图片 | `icon_coin_com` | 同上 + 名称含 `_com` |
| 纯容器 | `header` / `left_panel` | 组/Frame，不标记切图 |
| 文本 | `title_level` | 使用 Figma **Text** 图层（非轮廓化） |
| 九宫格 | `btn_ok_9s` + 子结构 | 见第 5 节 |
| 蒙版 | `avatar_mask` | 见第 6 节 |

### 3.3 禁止事项

| 错误做法 | 后果 |
|---------|------|
| `按钮背景9s`（标签前无 `_`） | 无法识别为九宫格 |
| `btn_bg_9s_com`（父节点带 `_com`） | 九宫格逻辑异常 |
| `icon_coin com`（空格代替 `_`） | `_com` 标签不生效 |
| `icon_common` 想当公共资源 | 不会被识别为 `_com` |

---

## 4. 层级结构

### 4.1 推荐层级

```
ShopView（Frame，对应 Unity 根节点下的一级容器）
├── bg_panel_com（Image，公共背景，导出切图）
├── header（Group，容器）
│   ├── title（Text）
│   └── btn_close（Image，导出切图）
└── list_area（Group）
    └── ...
```

### 4.2 层级与导出关系

```
父图层 [已标记导出切图]
├── 子图层 A    ← 不会单独生成 Unity 节点
└── 子图层 B    ← 不会单独生成 Unity 节点
```

**正确做法**：

- 需要分别控制的元素 → **各自独立图层**并各自标记导出，或放在不同组下且父级不导出
- 整张卡片可合并为一张图 → 只标记父级导出，子级作为设计参考即可

### 4.3 容器 vs 图片

| Figma 类型 | 插件行为 |
|-----------|---------|
| Text | → Unity Text / TMP |
| 标记导出切图的图层 | → Unity Image |
| Group / Frame（无切图） | → 空 RectTransform 容器 |
| 隐藏图层 | → 整棵子树不生成 |

### 4.4 自动跳过的图层

名为 **`矩形`** 的 shape 图层，若同时满足：未标记导出、无图片填充 → 插件跳过该节点，**子节点上浮**到父级。这是为了过滤蓝湖同步产生的占位矩形。

**建议**：功能性容器用有意义的组名，不要用默认名 `矩形`。

---

## 5. 九宫格（Sliced Image）

### 5.1 Figma 搭建方式

在 Figma 中用一个 **Group 或 Frame** 作为九宫格父节点：

```
btn_confirm_9s                    ← Group/Frame
├── btn_confirm_9s_src            ← 放九宫格源图（标记导出切图）
├── btn_confirm_9s_ref_40_40_40_40  ← 矩形，定义最终显示区域与 border
└── （可选，会被忽略）
```

**`_9s_src` 图层**：

- 放置实际的九宫格纹理（通常是带圆角的按钮底图）
- 必须在蓝湖标记**导出切图**
- 若多界面共用：`btn_confirm_com_9s_src`（`_com` 写在 `_9s_src` 上，**不要**写在父节点 `_9s` 上）

**`_9s_ref` 图层**：

- 用矩形（Rectangle）画出按钮在界面上的**最终位置与大小**
- 填充色会同步到 Unity Image.color（可选）
- 名称必须包含 border 四元组，例如 `_9s_ref_55_35_40_45` 表示上 55、下 35、左 40、右 45 **像素**（基于 `_9s_src` 导出的切图纹理）

### 5.2 border 数值如何确定

1. 在 `_9s_src` 切图上量取四角不可拉伸区域的像素距离
2. 按 **上、下、左、右** 顺序写入 `_9s_ref` 名称
3. 数值对应的是**导出后 PNG 的像素**，与 Figma 逻辑尺寸无关

示例：源图导出为 200×100 px，左右各 40px、上下各 30px 不拉伸：

```
btn_9s_ref_30_30_40_40
```

### 5.3 常见错误

| 问题 | 现象 |
|------|------|
| 缺少 `_9s_src` 或 `_9s_ref` | Console 报错，降级为普通 Image |
| `_9s_ref` 无四元组后缀 | Console 报错，border 可能按图中心兜底 |
| 父节点命名 `btn_9s_com` | 不符合规范 |
| `_9s_src` 未标记导出 | 无 Sprite，Image 为空白 |

---

## 6. 蒙版（Mask）

### 6.1 普通蒙版

```
scroll_content_mask               ← 形状/图片，含 _mask，标记导出切图
├── item_1
├── item_2
└── ...
```

- Figma 中可用带透明区域的图片，或圆角矩形等作为蒙版形状
- 子图层会正常递归生成，在 Unity 中受 Mask 裁剪

### 6.2 蒙版 + 九宫格

```
card_mask_9s                      ← 或 card_9s_mask
├── card_9s_src                   ← 导出切图
├── card_9s_ref_20_20_20_20
└── 内容子图层...
```

---

## 7. 文本

### 7.1 基本要求

| 项目 | 规范 |
|------|------|
| 图层类型 | 必须使用 Figma **Text**，不要 Expand / Outline 成矢量 |
| 字号 | Figma `fontSize` 即为 Unity 字号（如 54 → Unity 54） |
| 内容 | 以 Figma 文本内容为准；空文本时回退图层名 |
| 对齐 | 水平对齐跟随 Figma；垂直对齐在 Legacy Text 模式下程序侧固定为垂直居中 |
| 字体 | 程序在 Unity 窗口指定项目字体 / TMP 字体，不会自动匹配 Figma 字体 |

### 7.2 文本描边

在 Figma 中为文本添加 **Stroke（描边）**：

- 插件读取 `style.borders` 数据
- Legacy Text → 多层 Outline 叠加
- TextMeshPro → SDF Outline 材质属性

**建议**：描边宽度使用整数像素，避免过细（&lt; 1px）导致导出后丢失。

### 7.3 文本渐变

在 Figma 中为文本填充设置 **线性渐变**：

- 插件取渐变**首尾两个色标**映射到 Unity
- 仅支持上下方向渐变（Legacy `LegacyTextGradient` / TMP `VertexGradient`）

### 7.4 文本颜色

优先读取 `text.style.color`；若缺失则回退 `style.fills` 中的纯色填充。

---

## 8. 图片与填充

### 8.1 导出切图

在蓝湖（或 Figma 插件同步配置）中将图层标记为**导出切图**（对应 JSON 字段 `hasExportImage: true`）。

适合导出的内容：

- 图标、按钮底图、装饰图、复杂矢量转栅格后的图

不适合单独导出（应用容器 + 子图层）：

- 需要程序动态替换的占位图
- 应用九宫格 / 蒙版标签的特殊结构

### 8.2 图片填充（Pattern / Image Fill）

Shape 图层若使用**图片填充**而非导出切图，插件会尝试下载 `fillImageUrl`（`fillType == 4`）。

**建议**：需要稳定识别的 UI 图仍优先使用「导出切图」方式，图片填充作为补充。

### 8.3 纯色填充

Shape 的纯色填充会映射到 Image.color（非文本图层）。圆角信息目前**不会**自动生成 Unity 圆角 Image，圆角请做进切图或使用九宫格。

### 8.4 旋转

Figma 图层旋转会映射到 `RectTransform.localEulerAngles`（Y 轴向下坐标系取反）。**建议 UI 元素保持不旋转**，旋转文本/图片可能在 Unity 中产生布局差异。

---

## 9. 公共资源（`_com`）

将多界面复用的切图名称中加入 `_com`：

```
icon_gold_com          ← 金币图标，全项目共用
btn_yellow_com_9s_src  ← 公用九宫格源图
```

- 存储路径：`{项目名}/Common/UI/`
- 文件名去掉 `_com` 标签：`icon_gold.png`
- 公共资源每次下载会**覆盖更新**（便于美术更新后全项目生效）

---

## 10. 设计图命名建议

| 场景 | 命名 | 说明 |
|------|------|------|
| 单张界面 | `ShopView` | Prefab 名与之一致 |
| 同界面多状态 | `ShopView_1`、`ShopView_2` | Prefab 仍各自独立；切图目录共用 `ShopView/UI/` |
| 多语言/皮肤变体 | 建议拆设计图，共用 `_com` 资源 | 避免同一 Frame 内图层名冲突 |

---

## 11. 上传蓝湖前自检清单

- [ ] Frame 尺寸 = 项目设计分辨率
- [ ] 需导出的图层均已标记蓝湖导出切图
- [ ] 图层命名无空格分隔的标签，标签用 `_`
- [ ] 同一 Frame 内导出图层名唯一
- [ ] 文本图层未轮廓化，字号为预期 Unity 字号
- [ ] 九宫格结构完整：`_9s` + `_9s_src` + `_9s_ref_上_下_左_右`
- [ ] 九宫格父节点不含 `_com`
- [ ] 公共资源已加 `_com`
- [ ] 无多余隐藏图层（隐藏 = 不导出）
- [ ] 无无意义的默认名 `矩形` 包裹重要子结构
- [ ] 描边/渐变效果在 Figma 中真实存在（非仅视觉近似）

---

## 12. 常见问题

**Q：Figma 里 Group 嵌套很深，Unity 也会很深吗？**

会。无切图的 Group 会生成空容器。若不需要程序按组操作，可扁平化层级。

**Q：Auto Layout 会同步到 Unity LayoutGroup 吗？**

不会。当前版本仅还原位置与尺寸，不识别 Auto Layout。

**Q：组件（Component）实例会影响命名吗？**

以同步到蓝湖后的图层名为准。确保实例展开后的图层名符合标签规范。

**Q：切图模糊？**

检查蓝湖导出倍率（`sliceScale`）是否足够；九宫格 border 数值需按**实际导出 PNG 像素**填写。

---

## 附录：Figma → 蓝湖 JSON 字段对照（供核对）

| 设计稿中的内容 | 蓝湖 JSON 路径 |
|--------------|-------------|
| 图层类型 | `type`（文本为 `textLayer`） |
| 位置尺寸 | `frame.left/top/width/height` |
| 文本内容 | `text.style.content` |
| 字号 | `text.style.font.size` |
| 文本颜色 | `text.style.color` |
| 描边 | `style.borders[0]` |
| 渐变 | `style.fills`（`type: "gradient"`） |
| 导出切图 | `hasExportImage: true` |
| 圆角 | `radius` 或 `paths[0].radius`（仅数据记录，不生成圆角组件） |

> ⚠️ AI 生成，待人工审核
