# 节点匹配规范

本文档详细说明蓝湖 UI 浏览器在构建 Unity 节点树时，如何将蓝湖图层匹配到对应的节点创建器，以及每种创建器的完整处理规则。

---

## 目录

1. [匹配流程概述](#匹配流程概述)
2. [匹配优先级总览](#匹配优先级总览)
3. [前置过滤规则](#前置过滤规则)
4. [各创建器详细规范](#各创建器详细规范)
   - [TextNodeCreator — 文本节点](#textnodecreator--文本节点)
   - [MaskImageNodeCreator — 蒙版节点](#maskimagenodecreator--蒙版节点)
   - [ShapeNodeCreator — 九宫格节点](#shapenodecreator--九宫格节点)
   - [ImageNodeCreator — 图片节点](#imagenodecreator--图片节点)
   - [ContainerNodeCreator — 容器节点](#containernodecreator--容器节点)
5. [文本效果附加规则](#文本效果附加规则)
6. [子节点递归规则](#子节点递归规则)
7. [命名后缀速查表](#命名后缀速查表)

---

## 匹配流程概述

对于每个蓝湖图层，`LanhuUIPrefabBuilder.BuildLayer` 按以下步骤处理：

```
输入: SketchLayer (蓝湖图层数据)
│
├─ 1. 可见性检查 → visible == false 则整个子树跳过
│
├─ 2. ShouldSkip 前置过滤 → 满足条件则跳过该节点，子节点继承当前 parent 继续创建
│
├─ 3. 优先级遍历 _creators 列表
│     for each creator in [Text, MaskImage, Shape, Image, Container]:
│         if creator.CanHandle(layer, ctx) → 匹配成功，break
│
├─ 4. matched.Create() → 创建 GameObject 并挂载组件
│
├─ 5. 子节点递归判断
│     if !hasExportImage && !SkipChildren && 有子节点:
│         递归 BuildLayer 处理每个子节点
│
└─ 6. matched.PostBuildChildren() → 后处理回调（如追加占位节点）
```

关键原则：**第一个 `CanHandle` 返回 `true` 的创建器独占该图层**，后续创建器不再参与匹配。

---

## 匹配优先级总览

创建器列表由 `BuildCreatorList(TextBackend)` 动态构建，位置 1 的文本创建器根据用户选择的模式注入：

**Legacy Text 模式：**

| 优先级 | 创建器 | 匹配条件摘要 | 对应源文件 |
|:------:|--------|-------------|-----------|
| 1 | **TextNodeCreator** | 文本图层 + LegacyText 模式 | `TextNodeCreator.cs` |
| 2 | **MaskImageNodeCreator** | 含 `_mask` + 有切图 | `MaskImageNodeCreator.cs` |
| 3 | **ShapeNodeCreator** | 含 `_9s` 且不含 `_9s_src`/`_9s_ref` | `ShapeNodeCreator.cs` |
| 4 | **ImageNodeCreator** | 有切图资源 | `ImageNodeCreator.cs` |
| 5 | **ContainerNodeCreator** | 始终匹配（兜底） | `ContainerNodeCreator.cs` |

**TextMeshPro 模式：**

| 优先级 | 创建器 | 匹配条件摘要 | 对应源文件 |
|:------:|--------|-------------|-----------|
| 1 | **TMPTextNodeCreator** | 文本图层 + TextMeshPro 模式 | `TMPTextNodeCreator.cs` |
| 2 | **MaskImageNodeCreator** | 同上 | `MaskImageNodeCreator.cs` |
| 3 | **ShapeNodeCreator** | 同上 | `ShapeNodeCreator.cs` |
| 4 | **ImageNodeCreator** | 同上 | `ImageNodeCreator.cs` |
| 5 | **ContainerNodeCreator** | 同上 | `ContainerNodeCreator.cs` |

> 所有标签匹配使用 `HasTag`（Contains，忽略大小写），替代原 `HasSuffix`（EndsWith）。
> `TMPTextNodeCreator` 仅在 `#if HAS_TMP` 条件下编译和注册。

---

## 前置过滤规则

在进入创建器匹配之前，有两道过滤：

### 1. 不可见节点 — 整个子树跳过

```
条件: layer.visible == false
行为: 直接返回，该节点及所有子节点均不创建
```

### 2. ShouldSkip — 跳过节点自身，保留子节点

```
条件: layer.name == "矩形"
      && !hasExportImage
      && imageUrl 为空
      && fillImageUrl 为空
      && slicePathMap 中无该节点名称
行为: 不创建该节点自身的 GameObject，但其子节点继承当前 parent 继续递归创建
用途: 过滤蓝湖自动生成的占位矩形，避免产生多余的空节点
```

---

## 各创建器详细规范

### TextNodeCreator — 文本节点

**匹配条件**

| 条件 | 说明 |
|------|------|
| `ctx.importTexts == true` | 窗口中「导入文本」开关开启 |
| `layer.type == "textLayer"` | 蓝湖图层类型为文本 |

**创建的 Unity 组件**

| 组件 | 配置 |
|------|------|
| `RectTransform` | 位置/大小根据设计稿坐标和缩放系数计算 |
| `Text` | 内容、字号、颜色、对齐方式均从蓝湖数据映射 |

**Text 组件属性映射**

| 属性 | 数据来源 | 说明 |
|------|---------|------|
| `text` | `layer.textContent` (回退 `layer.name`) | 显示内容 |
| `fontSize` | `RoundToInt(layer.fontSize)` | 直接使用蓝湖原始字号（PSD 为高倍像素值，如 110） |
| `color` | `layer.textColor` | 文本颜色 |
| `alignment` | `layer.fontAlign` + `layer.fontVerticalAlign` | 水平 + 垂直对齐组合 |
| `font` | `ctx.font` | 窗口中配置的默认字体 |
| `resizeTextForBestFit` | `true` | 启用自适应字号 |
| `resizeTextMinSize` | `max(1, round(fontSize * 0.1))` | 最小字号；公式见 `LanhuTextStyle.BestFitMinRatio` |
| `resizeTextMaxSize` | `max(1, round(fontSize * 1.0))` | 最大字号；公式见 `LanhuTextStyle.BestFitMaxRatio` |

> 维护约束：以上三项是 `fontSize` 的派生量，**禁止**在 `TextNodeCreator` / `TMPTextNodeCreator` / `LanhuSyncTool` 等调用方就地写 `* 0.1` / `* 1` 公式；所有创建 / 同步路径都必须经 `LanhuTextStyle.ApplyBestFit` 入口取值，避免「fontSize 同步了但 BestFit 没动 → 视觉漂移」。

> **字号处理说明**：Canvas 的 `referenceResolution` 已同步为设计图的 board 尺寸（如 PSD 的 1080×2338），`ctx.sx` 和 `ctx.sy` 均为 1.0，因此 `layer.fontSize` 直接用作 Unity 字号。PSD 中 `textInfo.size` 为高倍像素原始值（如 110），即为最终 Unity 字号；Figma 中 `text.style.font.size` 为逻辑像素值，同理直接使用。当字号为 0 或负数时回退使用 `ctx.defaultFontSize`。

**对齐方式映射规则**

| 水平 (`fontAlign`) | 垂直 (`fontVerticalAlign`) | TextAnchor |
|:--:|:--:|:--:|
| left | top | UpperLeft |
| left | center / middle | MiddleLeft |
| center | top | UpperCenter |
| center | center / middle | MiddleCenter |
| right | top | UpperRight |
| right | center / middle | MiddleRight |
| 其他 | 任意 | MiddleCenter |

**附加效果**

文本创建完成后，按 `ctx.useTextColorSetter` 分流处理颜色 / 描边 / 渐变：

- **`useTextColorSetter == true`（默认）**：调用 `ApplyTextColorSemantic(go, layer)` 给节点挂 `TextColorSetter`，由其按蓝湖 `cN` 变量名解析色值并在 `Apply()` 内统一重建 Outline / LegacyTextGradient / Shadow。**不再调用** `ctx.strokeStrategy` / `ctx.gradientStrategy`，避免与 setter 重建逻辑互相覆盖（详见 SyncSolutionDesign.md §6 / §15）。
- **`useTextColorSetter == false`**：旧版直接组件路线 ——
  1. **渐变** → `layer.hasGradient == true` 时调用 `ctx.gradientStrategy.ApplyGradient()`
  2. **描边** → `layer.hasBorder == true` 时调用 `ctx.strokeStrategy.ApplyStroke()`

> 在策略路径下，渐变先于描边添加，确保组件层级正确（渐变组件在 Outline 之上）。蓝湖数据无 shadow 字段，旧版路线不处理阴影。

**容器/子节点行为**

| 属性 | 值 | 说明 |
|------|---|------|
| IsContainer | false | 文本节点不作为子节点容器 |
| SkipChildren | false | 不跳过子节点（通常文本节点无子节点） |

---

### TMPTextNodeCreator — TextMeshPro 文本节点

> 此创建器仅在 `#if HAS_TMP` 条件编译下可用，需要项目安装 `com.unity.textmeshpro` 包。

**匹配条件**

| 条件 | 说明 |
|------|------|
| `ctx.importTexts == true` | 窗口中「导入文本」开关开启 |
| `ctx.textBackend == TextMeshPro` | 用户选择了 TextMeshPro 模式 |
| `layer.type == "textLayer"` | 蓝湖图层类型为文本 |

**创建的 Unity 组件**

| 组件 | 配置 |
|------|------|
| `RectTransform` | 位置/大小根据设计稿坐标和缩放系数计算 |
| `TextMeshProUGUI` | 内容、字号、颜色、对齐方式均从蓝湖数据映射 |

**TextMeshProUGUI 属性映射**

| 属性 | 数据来源 | 说明 |
|------|---------|------|
| `text` | `layer.textContent` (回退 `layer.name`) | 显示内容 |
| `fontSize` | `RoundToInt(layer.fontSize)` | 字号 |
| `color` | `layer.textColor` | 文本颜色 |
| `alignment` | `layer.fontAlign` + `layer.fontVerticalAlign` | 水平 + 垂直对齐组合（使用 `TextAlignmentOptions`） |
| `font` | `ctx.tmpFontAsset` (回退 TMP 默认字体) | TMP 字体资源 |

**对齐方式映射规则**

| 水平 (`fontAlign`) | 垂直 (`fontVerticalAlign`) | TextAlignmentOptions |
|:--:|:--:|:--:|
| left | top | TopLeft |
| left | center / middle | MidlineLeft |
| center | top | Top |
| center | center / middle | Midline |
| right | top | TopRight |
| right | center / middle | MidlineRight |
| 其他 | 任意 | Midline |

**描边效果（SDF Outline）**

当 `layer.hasBorder == true` 时，由 `TMPTextNodeCreator.ApplyOutline` 内部处理：

```
1. 前置检查: tmp.font == null 或 fontSharedMaterial == null → 跳过并输出警告
2. scaledWidth = borderWidth * min(sx, sy)
3. normalized = Clamp(scaledWidth / fontSize * tmpOutlineFactor, 0, 0.5)
4. mat = tmp.fontMaterial (获取实例材质)
5. mat.EnableKeyword("OUTLINE_ON")
6. mat.SetFloat(ShaderUtilities.ID_OutlineWidth, normalized)
7. mat.SetColor(ShaderUtilities.ID_OutlineColor, borderColor)
8. tmp.UpdateMeshPadding()
```

> 与 Legacy Text 不同，TMP 描边不通过策略接口处理，而是由创建器内部直接操作材质属性。`tmpOutlineFactor` 可在编辑器窗口中动态调整。

**渐变效果（VertexGradient）**

当 `layer.hasGradient == true` 时，由 `TMPTextNodeCreator.ApplyGradient` 内部处理：

```
1. tmp.enableVertexGradient = true
2. tmp.colorGradient = new VertexGradient(
       gradientColor1, gradientColor1,   ← 顶部
       gradientColor2, gradientColor2)   ← 底部
```

> 同样不经过策略接口，使用 TMP 内置的四角顶点色渐变能力。

**容器/子节点行为**

| 属性 | 值 | 说明 |
|------|---|------|
| IsContainer | false | 文本节点不作为子节点容器 |
| SkipChildren | false | 不跳过子节点（通常文本节点无子节点） |

---

### MaskImageNodeCreator — 蒙版节点

**匹配条件**

| 条件 | 说明 |
|------|------|
| `ctx.importSlices == true` | 窗口中「导入切图」开关开启 |
| 名称含 `_mask` | 包含匹配，忽略大小写，如 `头像框_Mask`、`avatar_mask` |
| 有切图资源 **或** 含 `_9s` 标签 | 普通蒙版需有切图；蒙版九宫格切图来自 `_9s_src` 子节点 |

**两种模式**

| 模式 | 触发条件 | Image.Type | Sprite 来源 | 位置/大小来源 |
|------|---------|-----------|------------|-------------|
| 普通蒙版 | 仅含 `_mask` | Simple | 自身名称查 slicePathMap | 自身 frame |
| 蒙版九宫格 | 同时含 `_mask` + `_9s`（顺序不限） | Sliced | `_9s_src` 子节点查 slicePathMap | `_9s_ref` 子节点 frame |

**普通蒙版处理**

1. 加载切图 Sprite 到 Image 组件（`Image.Type = Simple`）
2. 将 Image 颜色的 alpha 通道设为 `1/255f`（近乎全透明，但保留遮罩功能）
3. 添加 `Mask` 组件并设置 `showMaskGraphic = false`（不显示蒙版图片自身）

**蒙版九宫格处理**

1. 查找 `_9s_src` 和 `_9s_ref` 子节点（缺失时降级为普通蒙版）
2. 从 `_9s_ref` 名称解析 border：`xxx_9s_ref_{top}_{bottom}_{left}_{right}`
3. RectTransform 使用 `_9s_ref` 的 frame
4. Image 颜色使用 `_9s_ref` 的 fillColor（无 fill 时设为 alpha=1/255）
5. Sprite 从 `_9s_src` 查 slicePathMap，Image.Type = Sliced，设置 spriteBorder
6. 添加 Mask 组件
7. Builder 遍历子节点时自动跳过 `_9s_src` / `_9s_ref`，不产生多余 GameObject

蓝湖层级结构示例：

```
card_mask_9s                         ← 或 card_9s_mask，顺序不限
├── card_9s_src                      ← 切图源，标记导出切图
├── card_9s_ref_30_30_30_30          ← 参考节点 + border
└── 被裁剪的内容子节点...            ← 正常递归创建
```

**PostBuildChildren — 追加占位 Image**

所有子节点创建完成后，自动在末尾追加一个占位子节点（两种模式均适用）：

| 属性 | 值 |
|------|---|
| 名称 | `Image` |
| Image 颜色 | `Color.white` |
| RectTransform | 全拉伸（`anchorMin=0,0` `anchorMax=1,1` `offset=0`) |
| Sprite | 空（需手动拖入） |

用途：占位子节点用于放置被蒙版裁剪的实际内容纹理。

**容器/子节点行为**

| 属性 | 值 | 说明 |
|------|---|------|
| IsContainer | true | 蒙版节点是容器，子图层创建在其下方 |
| SkipChildren | false | 正常递归创建子节点（蒙版九宫格时 `_9s_src`/`_9s_ref` 由 Builder 自动跳过） |

---

### ShapeNodeCreator — 九宫格节点

**匹配条件**

| 条件 | 说明 |
|------|------|
| `ctx.importSlices == true` | 窗口中「导入切图」开关开启 |
| 名称含 `_9s` | 包含匹配，忽略大小写，如 `按钮背景_9s`、`btn_bg_9S` |
| 名称不含 `_9s_src` | 排除子节点误匹配 |
| 名称不含 `_9s_ref` | 排除子节点误匹配 |
| 名称不含 `_mask` | 同时含 `_mask` 的节点由 MaskImageNodeCreator 处理 |

> 注意：不要求有切图资源，因为切图来源于子节点 `_9s_src` 而非 `_9s` 节点自身。九宫格父节点不允许带 `_com` 标签。同时含 `_mask` 和 `_9s` 的节点由 MaskImageNodeCreator 统一处理。

**子节点约定**

九宫格节点通过名称中包含特定标签的子节点获取数据：

| 子节点标签 | 用途 | 必需 |
|-----------|------|:----:|
| `_9s_src` | 切图资源来源 | 是 |
| `_9s_ref` | 位置/大小/颜色参考 + spriteBorder 像素值 | 是 |
| 其他 | 忽略 | — |

蓝湖中的层级结构示例：

```
按钮背景_9s
├── 按钮背景_9s_src              ← 需在蓝湖中标记「导出切图」
├── 按钮背景_9s_ref_55_35_40_45  ← 位置/大小/颜色 + 九宫格 border（上55 下35 左40 右45）
└── 其他图层                      ← 全部忽略

通用九宫格示例（切图源带 _com，存到 Common 目录）：
按钮背景_9s
├── 按钮背景_com_9s_src          ← 同时含 _com 和 _9s_src，通用切图源
├── 按钮背景_9s_ref_20_20_20_20
```

**创建的 Unity 组件**

| 组件 | 配置 |
|------|------|
| `RectTransform` | 位置/大小取自 `_9s_ref` 子节点 |
| `Image` | 类型 `Sliced`，Sprite 取自 `_9s_src`，颜色取自 `_9s_ref`，spriteBorder 取自 `_9s_ref` 名称后缀 |

**处理流程**

```
1. 在 _9s 节点的 children 中查找 _9s_src 和 _9s_ref
   │
   ├─ 缺失任一 → 降级为普通 Image + Error 日志
   │
   └─ 均找到 →
       ├─ 2. 从 _9s_ref 名称解析 border: xxx_9s_ref_{top}_{bottom}_{left}_{right}
       │     └─ 解析失败 → Error 日志，不设置 border
       ├─ 3. RectTransform: 使用 _9s_ref 的 frame (left/top/width/height)
       ├─ 4. Image 颜色: 使用 _9s_ref 的 fillColor (若 hasFill)
       ├─ 5. Sprite: 从 slicePathMap 查找 _9s_src.name 对应的资源路径
       ├─ 6. 纹理导入设置:
       │     ├─ textureType = Sprite
       │     ├─ spriteImportMode = Single
       │     └─ spriteBorder = 从名称解析的 Vector4(left, bottom, right, top)
       └─ 7. Image.Type = Sliced
```

**spriteBorder 来源（`_9s_ref` 名称后缀）**

设计师在 `_9s_ref` 节点名称后追加 4 个下划线分隔的整数，指定九宫格四边像素值：

```
格式: xxx_9s_ref_{top}_{bottom}_{left}_{right}
示例: btn_bg_9s_ref_55_35_40_45

对应 Unity spriteBorder (Vector4):
  x (left)   = 40
  y (bottom) = 35
  z (right)  = 45
  w (top)    = 55
```

值为最终纹理像素，不做缩放。

| 场景 | 处理 |
|------|------|
| `_9s_ref` 名称无 border 后缀 | 输出 Error 日志，不设置 spriteBorder |
| border 值部分无法解析为整数 | 同上 |
| 数字不足 4 个 | 同上 |

**降级行为**

当找不到 `_9s_src` 或 `_9s_ref` 时：
- 输出 `Debug.LogError` 日志，标明缺失的子节点
- 创建一个普通 Image（使用 `_9s` 节点自身的 frame 和 fillColor）
- Image.Type 为默认 Simple

**容器/子节点行为**

| 属性 | 值 | 说明 |
|------|---|------|
| IsContainer | false | 不作为子节点容器 |
| SkipChildren | **true** | 跳过子节点递归，创建器自行读取子节点数据 |

---

### ImageNodeCreator — 图片节点

**匹配条件**

| 条件 | 说明 |
|------|------|
| `ctx.importSlices == true` | 窗口中「导入切图」开关开启 |
| 有切图资源 | 以下三个条件满足任一即可 |

「有切图资源」的判定（`HasSliceResource`）：

| 条件 | 说明 |
|------|------|
| `layer.hasExportImage == true` | 蓝湖中标记了「导出切图」 |
| `layer.imageUrl` 不为空 | 蓝湖返回了图片 URL |
| `slicePathMap` 中存在 `layer.name` | 切图已下载到本地 |

> 由于优先级低于 MaskImageNodeCreator 和 ShapeNodeCreator，含 `_mask` 和 `_9s` 标签的节点不会被 ImageNodeCreator 处理。

**创建的 Unity 组件**

| 组件 | 配置 |
|------|------|
| `RectTransform` | 位置/大小从蓝湖数据映射 |
| `Image` | 类型 `Simple`，加载切图 Sprite |

**处理细节**

1. 从 `slicePathMap` 查找节点名对应的本地 Asset 路径
2. 确保纹理导入设置为 Sprite 类型
3. 加载 Sprite 并赋值给 Image 组件
4. 若 `layer.hasFill` 且非文本类型，设置 Image 颜色为 `fillColor`

**容器/子节点行为**

| 属性 | 值 | 说明 |
|------|---|------|
| IsContainer | true | 图片节点也可作为容器，子图层创建在其下方 |
| SkipChildren | false | 正常递归创建子节点 |

> 但注意：`BuildLayer` 中 `hasExportImage == true` 时会跳过子节点递归。因此有导出切图的 Image 节点实际上不会创建子节点。

---

### ContainerNodeCreator — 容器节点

**匹配条件**

| 条件 | 说明 |
|------|------|
| 无条件 | `CanHandle` 始终返回 `true` |

作为兜底创建器，处理所有未被其他创建器匹配的图层。

**创建的 Unity 组件**

| 组件 | 配置 |
|------|------|
| `RectTransform` | 位置/大小从蓝湖数据映射（仅 width/height > 0 时设置） |

不添加任何可视组件（无 Image、无 Text），仅作为层级容器。

**容器/子节点行为**

| 属性 | 值 | 说明 |
|------|---|------|
| IsContainer | true | 容器节点的子图层创建在其下方 |
| SkipChildren | false | 正常递归创建子节点 |

---

## 文本效果附加规则

### Legacy Text 模式

文本节点的颜色 / 描边 / 渐变 / 阴影由「使用 TextColorSetter」开关分流到两条互斥路径，不可混用：

```
Text 组件创建
  │
  ├─ ctx.useTextColorSetter == true  →  ApplyTextColorSemantic(go, layer)
  │                                       └─ 挂 TextColorSetter，按 cN 解析后由其 Apply() 重建
  │                                          Outline[N] / LegacyTextGradient / Shadow
  │
  └─ ctx.useTextColorSetter == false →  按策略接口添加
        ├─ 1. 检查 layer.hasGradient → ctx.gradientStrategy.ApplyGradient()
        └─ 2. 检查 layer.hasBorder  → ctx.strokeStrategy.ApplyStroke()
              （先渐变后描边，组件顺序为 Text → 渐变组件 → Outline 组件）
```

下方策略说明仅在 `useTextColorSetter == false` 时生效；TextColorSetter 路线下两个策略均被旁路（详见 SyncSolutionDesign.md §6 / §15）。

### 描边策略 — MultiOutlineStrokeStrategy（默认）

将设计稿描边宽度分配到多个 `Outline` 组件叠加：

```
remaining = borderWidth * min(sx, sy)    ← 缩放后的像素宽度

for i = 0 .. maxOutlineCount - 1:
    cap = layerMaxWidths[i]              ← 该层的宽度上限
    w = min(remaining, cap)
    添加 Outline(effectColor=borderColor, effectDistance=(w, -w))
    remaining -= w
    if remaining ≤ 0: break
```

| 参数 | 默认值 | 范围 | 说明 |
|------|--------|------|------|
| 最大 Outline 层数 | 2 | 1~5 | 叠加组件数上限 |
| 第 1 层最大宽度 | 1.0 | 0.5~5.0 | 第 1 个 Outline 的 effectDistance 上限 |
| 第 2 层最大宽度 | 2.0 | 0.5~5.0 | 第 2 个 Outline 的 effectDistance 上限 |

### 渐变策略 — LegacyTextGradientStrategy（默认）

使用 `GameLogic.LegacyTextGradient` 组件实现顶点色渐变：

| 步骤 | 操作 | 原因 |
|------|------|------|
| 1 | `Text.color = Color.white` | 避免乘法混合干扰渐变颜色 |
| 2 | `gradient.OverwriteAllColor = true` | 覆盖全部顶点颜色 |
| 3 | `gradient.GradientDir = Vertical` | 垂直方向渐变 |
| 4 | `gradient.Vertex1 = gradientColor1` | 顶部颜色 |
| 5 | `gradient.Vertex2 = gradientColor2` | 底部颜色 |

### TextMeshPro 模式

TextMeshPro 模式下，描边和渐变由 `TMPTextNodeCreator` 内部直接处理，**不经过策略接口**，「文本效果设置」折叠区域在窗口中隐藏。

| 效果 | 处理方式 | 关键差异 |
|------|---------|---------|
| **描边** | SDF shader 材质属性 (`_OutlineWidth` + `_OutlineColor`) | 归一化值 0~0.5，需通过描边系数转换 |
| **渐变** | TMP `VertexGradient` | 四角顶点色，上下两色映射 |

详细实现见上方 [TMPTextNodeCreator — TextMeshPro 文本节点](#tmptextnodecreator--textmeshpro-文本节点)。

---

## 子节点递归规则

节点创建完成后，是否递归创建其子节点由以下条件决定：

```
递归条件: !hasExportImage && !matched.SkipChildren && layer.children.Count > 0
```

| 条件 | 值 | 效果 |
|------|---|------|
| `hasExportImage` | true | 该节点已整体导出为切图，子图层不再单独创建 |
| `SkipChildren` | true | 创建器自行处理子节点数据（如 ShapeNodeCreator 读取 `_9s_src`/`_9s_ref`） |
| `children` 为空 | — | 无子节点，自然不递归 |

递归时的父容器选择：

```
if matched.IsContainer:
    子节点的 parent = 当前创建的 node
else:
    子节点的 parent = 当前节点的 parent（穿透）
```

递归完成后，无论是否进行了子节点递归，都会调用 `matched.PostBuildChildren(node, layer, ctx)`。

---

## 命名标签速查表

所有标签匹配使用**包含（Contains）**方式，**不区分大小写**，多标签可自由组合。

| 标签 | 匹配的创建器 | Unity 组件 | 蓝湖配置要求 |
|------|-------------|-----------|-------------|
| `_mask` | MaskImageNodeCreator | Image + Mask + 占位子 Image | 需标记导出切图；可与 `_9s` 组合实现蒙版九宫格 |
| `_mask` + `_9s` | MaskImageNodeCreator（九宫格分支） | Image (Sliced) + Mask + 占位子 Image | 顺序不限，需包含 `_9s_src` 和 `_9s_ref` 子节点 |
| `_9s` | ShapeNodeCreator（排除含 `_9s_src`/`_9s_ref`/`_mask` 的节点） | Image (Sliced) | 需包含 `_9s_src` 和 `_9s_ref` 子节点，**不可带 `_com`** |
| `_9s_src` | — (由父级 ShapeNodeCreator 内部读取) | — | 需标记导出切图 |
| `_9s_ref` | — (由父级 ShapeNodeCreator 内部读取) | — | 提供位置/大小/填充色，名称后追加 `_{上}_{下}_{左}_{右}` 指定 spriteBorder |
| `_com` | — (影响资源存放路径) | — | 资源存到 Common 目录，多界面共享；可与 `_9s_src` 等组合 |
| （无特殊标签） | 按优先级：Text → Image → Container | 取决于图层类型和数据 | — |

### 命名示例

```
✅ 正确命名                              ❌ 错误命名
头像框_mask                              头像框mask           ← 缺少下划线
按钮背景_9s                              按钮背景9s           ← 缺少下划线
├── 按钮背景_9s_src                      ├── 按钮_src         ← 标签不匹配
├── 按钮背景_9s_ref_20_20_20_20          └── 按钮_ref         ← 标签不匹配
                                         ├── 按钮背景_9s_ref  ← 缺少 border 后缀
avatar_Mask                              (大小写OK)
btn_bg_9S                                (大小写OK)
icon_coin_com                            icon_coin com        ← 缺少下划线
btn_bg_com_9s_src                        (同时含 _com 和 _9s_src，OK)
btn_bg_9s_src_com                        (同上，_com 位置自由，OK)
btn_bg_9s_com                            ← 错误：九宫格父节点不允许带 _com
```
