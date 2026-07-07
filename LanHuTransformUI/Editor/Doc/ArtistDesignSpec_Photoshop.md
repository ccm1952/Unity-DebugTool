# Photoshop 美术设计规范 — 蓝湖导出 Unity

> 本规范适用于：**Photoshop 设计稿 → 蓝湖（PS UXP 插件 / PSD 上传）→ Unity LanHuTransformUI 自动生成 UGUI**。
>
> 通用命名标签、九宫格、蒙版、公共资源规则见 [总览索引](ArtistDesignSpec_INDEX.md)。
>
> 最后同步：基于插件源码反推（HEAD-pending，2026-06-11）

---

## 1. 工作流程

1. 在 Photoshop 中按本规范搭建界面（画布、图层命名、切图标记）
2. 使用**蓝湖 Photoshop 插件**（UXP）或 **PSD 上传**同步到蓝湖
3. 程序在 Unity 打开「蓝湖 UI 浏览器」，选择设计图，执行「批量生成」
4. 检查 Console 日志与场景节点，必要时由程序保存 Prefab

**关键原则**：插件解析蓝湖存储的 sketch JSON。PS 有两种历史格式，插件均支持，但美术侧设置略有不同（见第 2 节）。

---

## 2. 画布与导出格式

### 2.1 两种蓝湖数据格式

| 格式 | 来源 | 识别特征 | 图层顺序 |
|------|------|---------|---------|
| **board**（旧 PSD） | PSD 直接上传蓝湖 | JSON 根节点为 `board` | PS 面板：前景在上 → 插件**自动反转** |
| **artboard**（PS UXP 插件） | 蓝湖 PS 插件同步 | JSON 根节点为 `artboard` | 同上，插件**自动反转** |

> 美术**无需**手动调整图层顺序来迎合 Unity。按 PS 常规习惯：上层图层挡住下层即可。

### 2.2 画布尺寸

| 项目 | 规范 | 原因 |
|------|------|------|
| **文档尺寸** | 项目约定设计分辨率，如 `1080 × 2338 px` | Unity Canvas `referenceResolution` 同步为该值 |
| **颜色模式** | RGB，8 bit | 保证 PNG 导出与透明度正常 |
| **分辨率** | 72 PPI 即可（UI 以像素为准） | 不影响插件坐标解析 |

### 2.3 设备倍率（board 格式）

旧 PSD 格式中，蓝湖 JSON 的 `device` 字段标识切图倍率，如：

| device 值 | 倍率 | 切图 URL 优先级 |
|-----------|------|----------------|
| `Android xxhdpi` / `@3x` | 3× | `png_xxxhd` 等 |
| `Android xhdpi` / `@2x` | 2× | `png_xxhd` 等 |
| `mdpi` / `@1x` | 1× | `png_xhd` 等 |

**建议**：与程序确认项目使用的 device 标注，保证切图像素与设计稿坐标一致。

---

## 3. 图层命名

命名规则与 Figma 版**完全一致**（见 [总览索引](ArtistDesignSpec_INDEX.md)）。

### 3.1 PS 特有注意事项

| 项目 | 规范 |
|------|------|
| 图层名 | 在 PS 图层面板中直接命名，同步到蓝湖后保持一致 |
| 图层组 | 组名参与 Unity 节点树；不需要的组可合并 |
| 智能对象 | 可正常使用；需导出切图时确保蓝湖能识别为可导出图层 |
| 调整图层 | 仅影响视觉，不会单独生成 Unity 节点（无对应 Image） |
| 剪切蒙版 | 建议在 PS 中合并为最终视觉效果，或改用 `_mask` 标签方案 |

### 3.2 功能标签速查

| 目的 | 图层命名 | PS 操作 |
|------|---------|---------|
| 普通图片 | `icon_shop` | 蓝湖标记为切图 / 资源 |
| 公共图片 | `icon_coin_com` | 同上 |
| 纯容器 | `header`（图层组） | 不标记切图 |
| 文本 | `title_level` | 保留为** live text** 文字图层 |
| 九宫格 | `btn_ok_9s` + 子结构 | 见第 5 节 |
| 蒙版 | `avatar_mask` | 见第 6 节 |

---

## 4. 层级结构

### 4.1 推荐结构

```
ShopView（根组或 Artboard）
├── bg_panel_com（智能对象/栅格层，标记切图）
├── header（组）
│   ├── title（文字图层）
│   └── btn_close（标记切图）
└── list_area（组）
```

### 4.2 导出切图与父子关系

与 Figma 相同：**父图层一旦标记为导出切图，所有子图层都不会再单独生成 Unity 节点**。

```
父图层 [切图]
├── 子 A    ← 不生成
└── 子 B    ← 不生成
```

需要独立控制的元素 → 不要在已导出的父组内放置。

### 4.3 自动跳过的图层

名为 **`矩形`** 的图层，若无切图标记、无图片填充 → 插件跳过该层，子图层上浮。

PS 中用**形状工具**画的默认名常为「矩形」或「圆角矩形」，请改为有意义的名称，或确保需要保留时标记切图/填充。

---

## 5. 切图标记（重要）

PS 在蓝湖中标记切图后，JSON 对应字段为：

| 格式 | 切图标记字段 |
|------|-------------|
| board（旧 PSD） | `isSlice: true` 或 `isAsset: true` |
| artboard（UXP 插件） | `hasExportImage: true` |

### 5.1 操作方式

在蓝湖 PS 插件或蓝湖网页中，将需要导出的图层标记为**切图**或**资源导出**（具体菜单名以当前蓝湖版本为准）。

### 5.2 切图内容建议

| 适合导出 | 不适合导出 |
|---------|-----------|
| 图标、按钮、复杂效果合并后的底图 | 需要程序替换的占位图 |
| 带投影/描边的最终视觉效果 | 九宫格的 `_9s_src`（需导出）与 `_9s_ref`（不导出）要区分 |

### 5.3 切图尺寸

- board 格式 fallback 下载时，会按图层 `width × height` 追加 OSS 缩放参数
- 导出的 PNG 像素尺寸应与设计稿中图层占位一致
- **九宫格 border 数值必须基于实际导出的 PNG 像素**

---

## 6. 九宫格（Sliced Image）

结构与 Figma 版相同，在 PS 中用**图层组**实现：

```
btn_confirm_9s                    ← 图层组
├── btn_confirm_9s_src            ← 源图图层，标记切图导出
├── btn_confirm_9s_ref_40_40_40_40  ← 形状图层，框出显示区域
└── （其他参考层，会被忽略）
```

### 6.1 `_9s_src`

- 放置九宫格纹理（建议栅格化/smart object 导出为一张完整图）
- **必须**在蓝湖标记切图
- 公用资源命名：`btn_confirm_com_9s_src`（`_com` 放在 `_9s_src` 层，不要放在父组 `_9s` 上）

### 6.2 `_9s_ref`

- 用矩形/形状画出按钮在界面上的最终显示区域
- 图层填充色可选（会同步到 Unity Image.color）
- 命名含 border：`前缀_9s_ref_{上}_{下}_{左}_{右}`

### 6.3 在 PS 中量取 border

1. 打开 `_9s_src` 导出后的 PNG（或在 PS 中查看栅格化后的像素尺寸）
2. 量取四边不可拉伸区域像素数
3. 写入 `_9s_ref` 图层名

示例：200×80 的按钮图，左右各 50px、上下各 20px 不拉伸：

```
btn_confirm_9s_ref_20_20_50_50
```

---

## 7. 蒙版（Mask）

### 7.1 普通蒙版

```
scroll_content_mask               ← 含 _mask，标记切图
├── item_1
└── item_2
```

PS 原生剪贴蒙版不会自动转换；建议使用 `_mask` 标签方案，由 Unity 端 Mask 组件实现裁剪。

### 7.2 蒙版 + 九宫格

```
card_mask_9s
├── card_9s_src
├── card_9s_ref_30_30_30_30
└── 内容子图层...
```

---

## 8. 文本

### 8.1 基本要求

| 项目 | 规范 |
|------|------|
| 图层类型 | 保留为 PS **文字图层**（Type Tool），不要栅格化 |
| 字号 | board 格式：`textInfo.size` 为高倍像素值（如 110），**即为 Unity 字号** |
| 字号 | artboard/UXP 格式：与 Figma 类似，使用 `text.style.font.size` |
| 内容 | `textInfo.text` 或 `text.style.content` |
| 对齐 | 水平对齐跟随 PS；Legacy Text 模式垂直居中由程序固定 |
| 字体 | Unity 窗口指定项目字体，不自动匹配 PS 字体 |

> **注意**：PS board 格式的字号常常是设计稿上的 2×/3× 像素值（与 device 倍率相关），这是预期行为，不要在 PS 中额外缩小来「适配 Unity」。

### 8.2 文本描边（board 格式）

使用 PS 图层样式 **描边（Stroke）** → 对应 JSON `layerEffects.frameFX`：

- 插件读取描边宽度和颜色
- 映射到 Unity Outline 或 TMP SDF Outline

### 8.3 文本描边（UXP artboard 格式）

与 Figma 相同，读取 `style.borders`。

### 8.4 文本渐变（board 格式）

使用 PS 图层样式 **渐变叠加（Gradient Overlay）** → `layerEffects.gradientFill`。

### 8.5 文本渐变（UXP artboard 格式）

使用 `style.fills` 中的渐变填充（与 Figma 一致）。

### 8.6 文本颜色

- board：`textInfo.color`
- artboard：`text.style.color` 或 `style.fills` 纯色

---

## 9. 图层样式与效果

### 9.1 会被识别的样式

| PS 图层样式 | board 格式 JSON | Unity 效果 |
|------------|----------------|-----------|
| 描边 Stroke | `layerEffects.frameFX` | 文本描边 |
| 渐变叠加 | `layerEffects.gradientFill` | 文本渐变 |
| 颜色叠加 / 纯色填充 | `layerEffects.solidFill` | Shape 的 fillColor |

### 9.2 不会自动映射的效果

| 效果 | 建议 |
|------|------|
| 投影 Drop Shadow | 做进切图，或 Unity 侧手动加 Shadow |
| 外发光 / 内发光 | 做进切图 |
| 斜面与浮雕 | 做进切图 |
| 图层混合模式 | 做进切图或 Unity 侧处理 |

**原则**：需要精确还原的视觉效果，优先**栅格化合并为切图**导出。

### 9.3 圆角

JSON 会解析 `radius` 数据，但当前插件**不生成** Unity 圆角 Image。圆角请做进切图或使用九宫格。

---

## 10. 形状与填充

### 10.1 纯色矩形

- 无切图、无 `_mask`/`_9s` 标签 → 生成空容器（仅 RectTransform）
- 若需要可见纯色块 → 标记导出切图，或使用带填充的 shape 并标记切图

### 10.2 图片填充

artboard 格式支持 `style.fills` 中 `fillType == 4` 的图片填充，插件会下载为切图。

board 格式较少使用此路径，建议直接标记图层切图。

---

## 11. 公共资源（`_com`）

与 Figma 版相同：

```
icon_gold_com
btn_yellow_com_9s_src
```

- 路径：`{项目名}/Common/UI/`
- 每次下载覆盖更新

---

## 12. 设计图命名建议

| 场景 | 命名 | 说明 |
|------|------|------|
| 单张界面 PSD | `ShopView.psd` → 蓝湖设计图名 `ShopView` | |
| 多状态 | `ShopView_1`、`ShopView_2` | 切图目录共用 `ShopView/UI/` |
| 变体共用资源 | 靠 `_com` 标签 | 避免重复切图 |

---

## 13. 上传蓝湖前自检清单

- [ ] 画布像素尺寸 = 项目设计分辨率
- [ ] device / 倍率标注与项目一致（board 格式）
- [ ] 需导出的图层已在蓝湖标记切图
- [ ] 文字图层未栅格化
- [ ] 图层命名符合标签规范（`_` 分隔，无空格标签）
- [ ] 同一设计图内导出图层名唯一
- [ ] 九宫格：`_9s` + `_9s_src`（已导出）+ `_9s_ref_上_下_左_右`
- [ ] 九宫格父组不含 `_com`
- [ ] 复杂图层样式已合并进切图（阴影等）
- [ ] 无多余隐藏图层
- [ ] 默认名 `矩形` 未包裹需保留的结构
- [ ] 公共资源已加 `_com`

---

## 14. 常见问题

**Q：PS 图层面板最上面的是背景还是前景？**

最上面是前景（挡住下方）。插件会自动反转顺序以匹配 Unity 绘制顺序，无需手动调整。

**Q：文字字号很大（如 110），Unity 里也是 110 对吗？**

对。board 格式下这是高倍像素字号，与 Canvas referenceResolution 配套使用，不要再除倍率。

**Q：智能对象里的内容改了，Unity 没更新？**

在蓝湖重新同步并勾选 Unity 窗口「强制重新下载图片」。

**Q：切图接口返回空？**

board 格式会 fallback 从 `hasExportImage` 图层直接下载。确保蓝湖侧切图标记正确且 `imageUrl` 有效。

**Q：PS 剪贴蒙版能直接用吗？**

不建议依赖。请用 `_mask` 标签方案，或在 PS 中合并可见结果再导出切图。

---

## 附录：PS → 蓝湖 JSON 字段对照

### board 格式（旧 PSD）

| 设计稿中的内容 | JSON 路径 |
|--------------|----------|
| 位置尺寸 | 顶层 `left/top/width/height` |
| 文本内容 | `textInfo.text` |
| 字号 | `textInfo.size` |
| 文本颜色 | `textInfo.color` |
| 描边 | `layerEffects.frameFX` |
| 渐变 | `layerEffects.gradientFill` |
| 纯色填充 | `layerEffects.solidFill` |
| 切图标记 | `isSlice` / `isAsset` |
| 切图 URL | `images.png_xxxhd` 等 |

### artboard 格式（PS UXP 插件）

与 Figma artboard 格式基本一致，参见 [Figma 规范附录](ArtistDesignSpec_Figma.md#附录figma--蓝湖-json-字段对照供核对)。

> ⚠️ AI 生成，待人工审核
