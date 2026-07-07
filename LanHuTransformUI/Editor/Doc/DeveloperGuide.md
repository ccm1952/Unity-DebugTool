# 蓝湖 UI 浏览器 — 开发者扩展指南

## 目录

1. [架构总览](#架构总览)
2. [模块调用流程](#模块调用流程)
3. [蓝湖 JSON 数据结构](#蓝湖-json-数据结构)
4. [节点创建器体系](#节点创建器体系)
5. [扩展：自定义节点创建器](#扩展自定义节点创建器)
6. [扩展：文本描边策略](#扩展文本描边策略)
7. [扩展：文本渐变策略](#扩展文本渐变策略)
8. [数据模型参考](#数据模型参考)
9. [关键类 API 参考](#关键类-api-参考)

---

## 架构总览

```
┌─────────────────────────────────────────────────────────┐
│                  LanhuBrowserWindow                     │
│          (EditorWindow, 用户交互 & 配置管理)              │
└────────────┬──────────────────────────────┬──────────────┘
             │                              │
             ▼                              ▼
┌────────────────────────┐     ┌──────────────────────────┐
│    LanhuApiClient      │     │  LanhuUIPrefabBuilder    │
│  (数据获取 & JSON 解析)  │     │  (节点树构建调度器)        │
└────────────────────────┘     └──────────┬───────────────┘
                                          │
                               ┌──────────▼───────────────┐
                               │   NodeCreatorBase 子类    │
                               │  (各类型节点创建器)         │
                               │                          │
                               │  ┌─ TMPTextNodeCreator    │ ← TextMeshPro 模式
                               │  ├─ TextNodeCreator       │ ← Legacy Text 模式
                               │  ├─ MaskImageNodeCreator  │
                               │  ├─ ImageNodeCreator      │
                               │  ├─ ShapeNodeCreator      │
                               │  └─ ContainerNodeCreator  │
                               └──────────────────────────┘
                                          │
                               ┌──────────▼───────────────┐
                               │      策略接口             │
                               │  ITextStrokeStrategy     │
                               │  ITextGradientStrategy   │
                               └──────────────────────────┘
```

### 文件结构

```
Assets/LanHuTransformUI/
├── README.md                         # 项目说明
├── Editor/
│   ├── Editor.LanHuTransformUI.asmdef # Editor 程序集
│   ├── Doc/
│   │   ├── UserGuide.md              # 使用文档
│   │   ├── DeveloperGuide.md         # 本文件
│   │   └── NodeMatchingSpec.md       # 节点匹配规范
│   ├── LanhuApiClient.cs             # 数据获取层（MCP + REST API）
│   ├── LanhuBrowserWindow.cs         # 编辑器窗口
│   ├── LanhuDataModels.cs            # 数据模型
│   ├── LanhuSpritePostprocessor.cs   # 纹理导入自动处理
│   ├── LanhuUIPrefabBuilder.cs       # UI 节点树构建调度
│   └── NodeCreators/
│       ├── NodeCreatorBase.cs            # 节点创建器基类 + BuildContext + TextBackend 枚举
│       ├── TextNodeCreator.cs            # Legacy Text 文本节点
│       ├── TMPTextNodeCreator.cs         # TextMeshPro 文本节点（#if HAS_TMP）
│       ├── ImageNodeCreator.cs           # 图片节点
│       ├── ShapeNodeCreator.cs           # 形状（九宫格）节点
│       ├── ContainerNodeCreator.cs       # 容器节点（兜底）
│       ├── MaskImageNodeCreator.cs       # 蒙版图片节点
│       ├── ITextStrokeStrategy.cs        # 描边策略接口
│       ├── ITextGradientStrategy.cs      # 渐变策略接口
│       ├── MultiOutlineStrokeStrategy.cs # 内置描边实现
│       └── LegacyTextGradientStrategy.cs # 内置渐变实现
└── Runtime/
    ├── Runtime.LanHuTransformUI.asmdef   # Runtime 程序集
    └── LegacyTextGradient.cs             # 顶点色渐变组件（运行时）
```

---

## 模块调用流程

### 完整生成流程

```
用户点击「批量生成」
│
├─ 1. LanhuBrowserWindow.BatchBuild()
│     遍历选中的设计图索引
│
├─ 2. LanhuApiClient.GetSketchData(projectUrl, imageId)
│     ├─ 调用蓝湖 REST API 获取设计图版本信息
│     ├─ 下载 Sketch JSON（gzip 压缩）
│     ├─ ParseSketchData() → 解析 artboard 或 board
│     │   ├─ board 格式: 解析 device → deviceScale，层级递归反转
│     │   └─ ParseLayer() 递归解析每个图层
│     │       ├─ ParseTextInfo()      → 文本内容/字体/颜色
│     │       ├─ ParseFillInfo()      → 填充颜色
│     │       ├─ ParseBorderInfo()    → 描边（frameFX / borders / style.borders）
│     │       ├─ ParseGradientInfo()  → 渐变（fillType==1 或 type=="gradient"）
│     │       ├─ ParseImageInfo()     → 切图标记
│     │       └─ ParseFillImageInfo() → 图片填充 URL
│     └─ 返回 SketchData
│
├─ 3. LanhuBrowserWindow.BuildResourcePlan()
│     ├─ LanhuApiClient.GetSlices(projectUrl, designName, sketch.deviceScale) → 按 deviceScale 选择对应倍率的切图 URL
│     ├─ PSD 格式下若 MCP 返回 0 张切图，从 SketchData 中提取有 hasExportImage 的图层作为 fallback
│     ├─ 遍历有 fillImageUrl 的图层，作为「图片填充」资源候选
│     ├─ 只计算候选资源、最终本地路径和冲突分组，不写文件
│     └─ 多个候选写入同一路径时生成 ResourceConflictGroup，等待用户选择最终源图
│
├─ 4. LanhuBrowserWindow.ExecuteResourcePlan()
│     ├─ 无冲突时由原按钮自动继续；有冲突时先打开 LanhuResourcePreviewWindow
│     ├─ 只下载每个目标路径被选中的源图
│     ├─ 同组其他图层仍映射到同一个 Asset 路径，避免生成节点缺 Sprite
│     └─ 由决议结果生成 slicePathMap: { 原始节点名 → 本地 Asset 路径 }
│
├─ 5. AssetDatabase.Refresh()
│
├─ 6. LanhuUIPrefabBuilder.Build(sketch, designName, options)
│     ├─ 将 Canvas CanvasScaler.referenceResolution 同步为 boardWidth×boardHeight
│     ├─ 创建根 GameObject（Stretch 到 Canvas）
│     ├─ 构建 BuildContext（sx=sy=1, deviceScale, font, 策略等）
│     └─ 遍历 sketch.layers → BuildLayer()
│
└─ 7. BuildLayer(parent, layer, parentRect, ctx) —— 递归
      ├─ ShouldSkip() 检查是否跳过
      ├─ 遍历 _creators 列表，第一个 CanHandle() 返回 true 的匹配
      ├─ matched.Create() → 创建 GameObject + 组件
      ├─ 递归处理子图层（hasExportImage 或 SkipChildren 时跳过）
      └─ matched.PostBuildChildren() → 后处理回调
```

### 资源计划与覆盖决议

`LanhuBrowserWindow` 在下载或生成前会先构建资源计划：

| 类型 | 作用 |
|------|------|
| `ResourceCandidate` | 单个蓝湖资源候选，记录设计图、图层 ID、原始图层名、来源 URL、资源类型、最终 `assetPath` 等 |
| `ResourceConflictGroup` | 按最终 `assetPath` 聚合候选。`candidates.Count > 1` 表示这些资源会相互覆盖 |
| `ResourcePlan` | 一次预览 / 下载 / 生成操作的完整资源计划，包含所有设计图和冲突组 |
| `LanhuResourcePreviewWindow` | 独立预览窗口，展示本地已有图、蓝湖远端缩略图、冲突单选和执行按钮 |

维护约束：

- 冲突检测必须按最终 `assetPath` 做，因为真正互相覆盖的是文件路径。
- `slicePathMap` 的 key 仍然使用蓝湖原始图层名，文件名可以去掉 `_com` / `_9s_src` 标签，但不要把两者混用。
- 冲突组中只下载被选中的源图；同组其他候选仍应在各自设计图的 `slicePathMap` 中指向该路径。
- 资源预览阶段不得创建目录或写入 `Assets/`，远端图片只下载到内存中的临时 `Texture2D`，只有执行下载时才能落盘。
- `LanhuResourcePreviewWindow` 关闭或切换新计划时必须清理临时纹理，避免 Editor 内存增长。

### 节点创建器匹配优先级

`_creators` 列表由 `BuildCreatorList(TextBackend)` 动态构建，根据用户选择的文本模式注入不同的文本创建器，**先匹配先创建**：

**Legacy Text 模式：**

| 优先级 | 创建器 | 匹配条件 |
|--------|--------|----------|
| 1 | `TextNodeCreator` | `importTexts && textBackend == LegacyText && type == "textLayer"` |
| 2 | `MaskImageNodeCreator` | `importSlices && 名称含 "_mask" && 有切图资源` |
| 3 | `ShapeNodeCreator` | `importSlices && 名称含 "_9s" && 不含 "_9s_src" && 不含 "_9s_ref"` |
| 4 | `ImageNodeCreator` | `importSlices && 有切图资源` |
| 5 | `ContainerNodeCreator` | `true`（兜底） |

**TextMeshPro 模式：**

| 优先级 | 创建器 | 匹配条件 |
|--------|--------|----------|
| 1 | `TMPTextNodeCreator` | `importTexts && textBackend == TextMeshPro && type == "textLayer"` |
| 2 | `MaskImageNodeCreator` | 同上 |
| 3 | `ShapeNodeCreator` | 同上 |
| 4 | `ImageNodeCreator` | 同上 |
| 5 | `ContainerNodeCreator` | 同上 |

> 所有标签匹配使用 `HasTag`（Contains，忽略大小写），替代原 `HasSuffix`（EndsWith）。多标签可自由组合（如 `_com` + `_9s_src`）。

---

## 蓝湖 JSON 数据结构

### 顶层结构

蓝湖 Sketch JSON 有两种格式，取决于原始设计工具：

**Figma 格式（artboard）**

```json
{
  "meta": { "device": "iOS @1x", "sliceScale": 4, "host": { "name": "figma" } },
  "artboard": {
    "frame": { "left": 0, "top": 0, "width": 1080, "height": 2460 },
    "layers": [ /* 图层数组，顺序：背景在前、前景在后 */ ]
  }
}
```

**Photoshop 格式（board）**

```json
{
  "type": "ps",
  "device": "Android xxhdpi",
  "sliceScale": 1.333,
  "board": {
    "width": 1080, "height": 2338,
    "layers": [ /* 图层数组，顺序：前景在前、背景在后（解析时自动反转） */ ]
  }
}
```

关键差异：

| 差异 | Figma (artboard) | Photoshop (board) |
|------|------------------|-------------------|
| 根节点 | `artboard` | `board` |
| 图层顺序 | 背景在前，前景在后 | 前景在前，背景在后（解析时反转） |
| 文本数据 | `text.style.font.size` | `textInfo.size`（高倍像素值） |
| 位置数据 | `frame.left/top/width/height` | 顶层 `left/top/width/height` |
| 切图标记 | `hasExportImage` | `isSlice` / `isAsset` |
| 图片 URL | `image.url` | `images.png_xxxhd` |
| deviceScale | 默认 1 | 从 `device` 字段解析（如 xxhdpi=3） |

### 图层（Layer）完整示例

以一个带描边和渐变的文本图层为例：

```json
{
  "id": "269:367",
  "name": "文字描边",
  "type": "textLayer",
  "visible": true,
  "opacity": 1,
  "rotation": 0,
  "frame": { "left": 501, "top": 937, "width": 216, "height": 68 },
  "realFrame": { "left": 501, "top": 937, "width": 216, "height": 68 },

  "text": {
    "value": "文字描边",
    "style": {
      "content": "文字描边",
      "font": {
        "name": "Geologica",
        "size": 54,
        "align": "left",
        "verticalAlignment": "top",
        "underline": 0,
        "fontWeight": 900
      },
      "color": {
        "value": "rgba(255,68,68,1)"
      }
    }
  },

  "style": {
    "fills": [
      {
        "type": "gradient",
        "isEnabled": true,
        "gradient": {
          "type": 0,
          "stops": [
            { "color": { "value": "rgba(255,68,68,1)" }, "position": 0 },
            { "color": { "value": "rgba(69,255,49,1)" }, "position": 1 }
          ]
        }
      }
    ],
    "borders": [
      {
        "isEnabled": true,
        "width": 4,
        "lineAlignment": "outside",
        "color": { "value": "rgba(255,255,255,1)" }
      }
    ],
    "shadows": [],
    "blurs": []
  },

  "hasExportImage": false,
  "layers": [],
  "origin": "figma"
}
```

### 关键字段说明

| JSON 路径 | 解析方法 | 映射到 SketchLayer |
|-----------|----------|-------------------|
| `type` | 直接读取 | `type`（"textLayer" / "shapeLayer" 等） |
| `frame.left/top/width/height` | `ParseLayer` | `left, top, width, height` |
| `text.style.content` | `ParseTextInfo` | `textContent` |
| `text.style.font.size` | `ParseTextInfo` | `fontSize` |
| `style.fills[0]` (type=="color") | `ParseFillInfo` | `hasFill, fillColor` |
| `style.fills[0]` (type=="gradient") | `ParseGradientInfo` | `hasGradient, gradientColor1/2` |
| `style.borders[0]` | `ParseBorderInfo` | `hasBorder, borderWidth, borderColor` |
| `frameFX` | `ParseBorderInfo` | `hasBorder, borderWidth, borderColor` |
| `hasExportImage` | `ParseImageInfo` | `hasExportImage` |
| `style.fills[N].fillType==4` | `ParseFillImageInfo` | `fillImageUrl` |
| `radius` / `paths[0].radius` | `ParseLayer` | `radiusTopLeft/TopRight/BottomLeft/BottomRight` |

### 描边数据的三种来源（按优先级）

1. **`frameFX`**（图层顶层）— 部分旧 Sketch 导出格式
   ```json
   { "frameFX": { "enabled": true, "size": 2, "color": { "value": "rgba(...)" } } }
   ```

2. **`borders`**（图层顶层）— 部分旧格式，宽度字段为 `thickness`
   ```json
   { "borders": [{ "isEnabled": true, "thickness": 2, "color": { "value": "..." } }] }
   ```

3. **`style.borders`**（Figma → 蓝湖标准格式）— 宽度字段为 `width`
   ```json
   { "style": { "borders": [{ "isEnabled": true, "width": 4, "color": { "value": "..." } }] } }
   ```

### 圆角数据的两种来源

1. **`radius`**（图层顶层）— 大多数情况
   ```json
   { "radius": { "topLeft": 80, "topRight": 80, "bottomLeft": 80, "bottomRight": 80 } }
   ```

2. **`paths[0].radius`**（路径内嵌）— 部分格式中顶层 radius 缺失或全零时回退
   ```json
   { "paths": [{ "radius": { "topLeft": 80, "topRight": 80, "bottomLeft": 80, "bottomRight": 80 } }] }
   ```

代码优先读取顶层 `radius`，若为空或全零则尝试 `paths[0].radius`。

### 九宫格节点约定结构

在蓝湖中通过图层命名后缀控制九宫格生成（后缀不区分大小写）：

```
按钮背景_9s
├── 按钮背景_9s_src              ← 切图源：需标记切图导出
├── 按钮背景_9s_ref_55_35_40_45  ← 参考节点：位置/大小/颜色 + 九宫格 border（上55 下35 左40 右45）
└── ...                           ← 其他子节点被忽略（SkipChildren=true）
```

`ShapeNodeCreator` 处理流程：
1. 在 `_9s` 节点的 `children` 中查找 `_9s_src` 和 `_9s_ref`
2. 从 `_9s_ref` 名称后缀解析 `spriteBorder`：`xxx_9s_ref_{top}_{bottom}_{left}_{right}`，值为纹理像素，不做缩放
3. 使用 `_9s_ref` 的 `frame`、`fillColor` 设置 Image 位置/大小/颜色
4. 使用 `_9s_src` 的切图资源加载 Sprite，设置解析出的 `spriteBorder`
5. 将 Image 类型设为 `Sliced`
6. 若缺少 `_9s_src` 或 `_9s_ref`，降级为普通 Image 并输出 Error 日志
7. 若 `_9s_ref` 名称中没有有效的 border 值，输出 Error 日志，不设置 border

### 渐变数据的两种格式

1. **旧格式**：`fillType` 为整数 1，颜色在 `colorStops` 数组中
2. **Figma 格式**：`type` 为字符串 `"gradient"`，颜色在 `stops` 数组中

代码同时支持两种格式。

---

## 节点创建器体系

### 基类：NodeCreatorBase

```csharp
public abstract class NodeCreatorBase
{
    // 判断是否能处理此图层（由 Builder 按优先级遍历）
    public abstract bool CanHandle(SketchLayer layer, BuildContext ctx);

    // 创建 GameObject 并挂载组件
    public abstract GameObject Create(GameObject parent, SketchLayer layer,
        ParentRect parentRect, BuildContext ctx);

    // 是否作为子图层的容器
    public virtual bool IsContainer => false;

    // 是否跳过子节点递归创建（如 ShapeNodeCreator 自行处理子节点）
    public virtual bool SkipChildren => false;

    // 子节点构建完成后的回调
    public virtual void PostBuildChildren(GameObject node, SketchLayer layer, BuildContext ctx) { }

    // 工具方法
    protected static GameObject CreateGameObject(string name, GameObject parent);
    protected static void SetRectTransform(GameObject go, SketchLayer layer, ParentRect parentRect, BuildContext ctx);
    protected static bool HasTag(SketchLayer layer, string tag);       // Contains 匹配（替代原 HasSuffix EndsWith）
    protected static bool HasSliceResource(SketchLayer layer, BuildContext ctx);
}
```

### BuildContext

```csharp
public class BuildContext
{
    public float sx, sy;                          // 设计稿到 Canvas 的缩放系数（Canvas referenceResolution 同步后通常为 1）
    public float deviceScale;                     // 设备像素比（PSD: 3 等，Figma: 1）
    public Font font;                             // 默认字体（Legacy Text 模式）
    public int defaultFontSize;                   // 默认字号（当蓝湖数据字号异常时使用）
    public bool importSlices, importTexts;         // 导入开关
    public Dictionary<string, string> slicePathMap; // 节点名 → Asset 路径
    public ITextStrokeStrategy strokeStrategy;     // 描边策略（Legacy Text + !useTextColorSetter）
    public ITextGradientStrategy gradientStrategy; // 渐变策略（Legacy Text + !useTextColorSetter）

    public TextBackend textBackend;               // 文本渲染模式（LegacyText / TextMeshPro）
    public float tmpOutlineFactor;                // TMP 描边系数（默认 2，用于像素→SDF 归一化值换算）
    public bool useTextColorSetter;               // 是否使用 TextColorSetter 接管文本颜色 / 描边 / 渐变 / 阴影（默认 true）
#if HAS_TMP
    public TMP_FontAsset tmpFontAsset;            // TMP 字体资源（可选）
#endif
}
```

### TextBackend 枚举

```csharp
public enum TextBackend { LegacyText, TextMeshPro }
```

用于在 Legacy Text 和 TextMeshPro 之间切换，影响创建器列表的动态构建和策略的使用。

### 各创建器的处理逻辑

| 创建器 | 处理行为 |
|--------|----------|
| **TextNodeCreator** | 创建 UGUI `Text` 组件，设置文本内容/字号/颜色/对齐。`Create` 末尾按 `ctx.useTextColorSetter` 分流：true → 调 `ApplyTextColorSemantic` 挂 `TextColorSetter`，由其统一接管颜色 / 描边 / 渐变 / 阴影；false → 沿用旧版直接组件路线，按 `hasGradient` / `hasBorder` 分别调 `ctx.gradientStrategy.ApplyGradient` / `ctx.strokeStrategy.ApplyStroke`。仅在 Legacy Text 模式下注册 |
| **TMPTextNodeCreator** | 创建 `TextMeshProUGUI` 组件，内部直接处理 SDF 描边和 VertexGradient 渐变，不走策略接口、也不受 `useTextColorSetter` 影响。仅在 TextMeshPro 模式下注册（`#if HAS_TMP`） |
| **MaskImageNodeCreator** | 创建 `Image` + `Mask`（showMaskGraphic=false）。普通蒙版用 Simple；同时含 `_9s` 时走九宫格分支（Sliced，从 `_9s_src`/`_9s_ref` 取数据），`PostBuildChildren` 中追加全拉伸占位 Image |
| **ImageNodeCreator** | 创建 `Image`，从 slicePathMap 加载 Sprite，`IsContainer=true` |
| **ShapeNodeCreator** | 匹配 `_9s` 标签节点（排除含 `_mask` 的），从 `_9s_src` 子节点取切图、从 `_9s_ref` 子节点取位置/大小/颜色及 spriteBorder（名称后缀 `_上_下_左_右`），创建 `Image`（Sliced 九宫格），`SkipChildren=true` |
| **ContainerNodeCreator** | 创建空 RectTransform，兜底所有未匹配的图层 |

---

## 扩展：自定义节点创建器

### 步骤

1. 新建类继承 `NodeCreatorBase`
2. 实现 `CanHandle` 和 `Create`
3. 在 `LanhuUIPrefabBuilder` 中注册

### 示例：按钮节点创建器

```csharp
// ButtonNodeCreator.cs
#if UNITY_EDITOR
using UnityEngine;
using UnityEngine.UI;

namespace LanHuTransform.Editor.NodeCreators
{
    public class ButtonNodeCreator : NodeCreatorBase
    {
        // 名称含 _btn 标签的图层匹配
        public override bool CanHandle(SketchLayer layer, BuildContext ctx)
            => ctx.importSlices && HasTag(layer, "_btn") && HasSliceResource(layer, ctx);

        public override bool IsContainer => true;

        public override GameObject Create(GameObject parent, SketchLayer layer,
            ParentRect parentRect, BuildContext ctx)
        {
            var go = CreateGameObject(layer.name, parent);
            SetRectTransform(go, layer, parentRect, ctx);

            var img = go.AddComponent<Image>();
            // 加载 Sprite...

            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;

            return go;
        }
    }
}
#endif
```

注册（二选一）：

**方式一**：修改 `LanhuUIPrefabBuilder._creators` 列表，按优先级插入

```csharp
static readonly List<NodeCreatorBase> _creators = new()
{
    new TextNodeCreator(),
    new ButtonNodeCreator(),     // 在 ImageNodeCreator 之前
    new MaskImageNodeCreator(),
    new ImageNodeCreator(),
    new ShapeNodeCreator(),
    new ContainerNodeCreator()
};
```

**方式二**：运行时动态注册

```csharp
[InitializeOnLoadMethod]
static void Register()
{
    LanhuUIPrefabBuilder.RegisterCreator(new ButtonNodeCreator());
}
```

> `RegisterCreator` 会将创建器插入到 `ContainerNodeCreator`（兜底）之前。

### 匹配规则设计建议

- 使用 `HasTag` 按名称包含匹配（Contains，忽略大小写），多标签可自由组合
- 如果标签存在子标签冲突（如 `_9s` 会匹配含 `_9s_src` 的节点），需在 `CanHandle` 中显式排除
- 在 `CanHandle` 中检查 `ctx.importSlices` 等开关
- 优先级高的创建器排在列表前面

---

## 扩展：文本描边策略

### 接口定义

```csharp
public interface ITextStrokeStrategy
{
    string DisplayName { get; }
    void ApplyStroke(GameObject go, SketchLayer layer, BuildContext ctx);
    bool DrawOptionsGUI() => false;  // 窗口中绘制参数 UI
}
```

### 实现步骤

1. 新建类实现 `ITextStrokeStrategy`
2. 放在 Editor 程序集中
3. **无需任何注册**，窗口通过 `TypeCache.GetTypesDerivedFrom` 自动发现

### 示例：Shader 描边策略

```csharp
#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace LanHuTransform.Editor.NodeCreators
{
    public class ShaderStrokeStrategy : ITextStrokeStrategy
    {
        public string DisplayName => "Shader 描边";

        Material _strokeMaterial;

        public void ApplyStroke(GameObject go, SketchLayer layer, BuildContext ctx)
        {
            var text = go.GetComponent<Text>();
            if (text == null) return;

            // 创建描边材质实例
            if (_strokeMaterial == null)
                _strokeMaterial = new Material(Shader.Find("UI/TextStroke"));

            text.material = new Material(_strokeMaterial);
            text.material.SetColor("_StrokeColor", layer.borderColor);
            text.material.SetFloat("_StrokeWidth", layer.borderWidth * Mathf.Min(ctx.sx, ctx.sy));
        }

        public bool DrawOptionsGUI()
        {
            // 可在此绘制 Shader 相关参数
            EditorGUILayout.HelpBox("使用自定义 Shader 实现描边，需要项目中包含 UI/TextStroke Shader。", MessageType.Info);
            return false;
        }
    }
}
#endif
```

### 内置实现：MultiOutlineStrokeStrategy

描边宽度分配逻辑：

```
remaining = borderWidth * min(sx, sy)

for i in 0..maxOutlineCount:
    w = min(remaining, layerMaxWidths[i])
    添加 Outline(effectDistance = (w, -w))
    remaining -= w
    if remaining <= 0: break
```

默认配置：第 1 层上限 1px，第 2 层上限 2px，最大可覆盖 3px。参数通过 `EditorPrefs` 持久化。

---

## 扩展：文本渐变策略

### 接口定义

```csharp
public interface ITextGradientStrategy
{
    string DisplayName { get; }
    void ApplyGradient(GameObject go, SketchLayer layer, BuildContext ctx);
    bool DrawOptionsGUI() => false;
}
```

### 实现步骤

与描边策略完全一致：实现接口 → 放在 Editor 程序集 → 自动发现。

### 注意事项

- 渐变组件需要在 Outline 组件**上方**（先添加）。当前流程已保证：先调用 `gradientStrategy.ApplyGradient()`，再调用 `strokeStrategy.ApplyStroke()`
- 如果渐变通过乘法混合顶点颜色（如 `LegacyTextGradient`），需要先将 `Text.color` 设为白色，否则颜色会被乘法干扰
- 描边和渐变策略接口仅适用于 Legacy Text 模式。TextMeshPro 模式下描边和渐变由 `TMPTextNodeCreator` 内部直接处理，不经过策略接口

---

## TextMeshPro 集成

### 条件编译

TMP 支持通过 `#if HAS_TMP` 条件编译宏控制。该宏由 `Editor.LanHuTransformUI.asmdef` 中的 `versionDefines` 自动定义：

```json
{
    "versionDefines": [
        {
            "name": "com.unity.textmeshpro",
            "expression": "",
            "define": "HAS_TMP"
        }
    ]
}
```

当项目未安装 TMP 包时，所有 TMP 相关代码被编译器排除，不影响现有功能。

### TMPTextNodeCreator 描边实现

TMP 描边与 UGUI `Outline` 组件不同，使用 SDF shader 的材质属性：

```
1. 获取实例材质: mat = tmp.fontMaterial
2. 启用 shader 关键字: mat.EnableKeyword("OUTLINE_ON")
3. 设置描边宽度: mat.SetFloat(ShaderUtilities.ID_OutlineWidth, normalized)
4. 设置描边颜色: mat.SetColor(ShaderUtilities.ID_OutlineColor, borderColor)
5. 更新网格: tmp.UpdateMeshPadding()
```

`normalized` 的计算公式：`Clamp(borderWidth * min(sx, sy) / fontSize * tmpOutlineFactor, 0, 0.5)`

### TMPTextNodeCreator 渐变实现

使用 TMP 内置的 `VertexGradient`，将蓝湖的两色渐变映射为上下两行顶点色：

```csharp
tmp.enableVertexGradient = true;
tmp.colorGradient = new VertexGradient(
    gradientColor1, gradientColor1,  // 顶部两个顶点
    gradientColor2, gradientColor2); // 底部两个顶点
```

### 内置实现：LegacyTextGradientStrategy

```csharp
// 处理逻辑
text.color = Color.white;                       // 避免乘法干扰
gradient.OverwriteAllColor = true;              // 覆盖所有顶点
gradient.GradientMode = GradientMode.Local;     // 逐字符渐变
gradient.GradientDir = GradientDir.Vertical;    // 垂直方向
gradient.Vertex1 = layer.gradientColor1;        // 顶部颜色
gradient.Vertex2 = layer.gradientColor2;        // 底部颜色
```

---

## 数据模型参考

### SketchLayer 字段

| 字段 | 类型 | 说明 |
|------|------|------|
| `id` | string | 图层 ID |
| `name` | string | 图层名称 |
| `type` | string | 类型：`textLayer` / `shapeLayer` / `artboard` 等 |
| `visible` | bool | 是否可见 |
| `left, top, width, height` | float | 在画板全局坐标系中的位置和尺寸 |
| `opacity` | float | 透明度 (0~1) |
| `rotation` | float | 旋转角度 |
| `textContent` | string | 文本内容 |
| `fontSize` | float | 字号（PSD 格式为高倍像素原始值，在 Build 阶段按 deviceScale 换算） |
| `fontAlign` | string | 水平对齐：`left` / `center` / `right` |
| `fontVerticalAlign` | string | 垂直对齐：`top` / `center` / `middle` |
| `textColor` | Color | 文本颜色 |
| `hasFill` | bool | 是否有填充 |
| `fillColor` | Color | 填充颜色 |
| `hasBorder` | bool | 是否有描边 |
| `borderWidth` | float | 描边宽度（设计稿原始值） |
| `borderColor` | Color | 描边颜色 |
| `hasGradient` | bool | 是否有渐变填充 |
| `gradientColor1` | Color | 渐变起始颜色 |
| `gradientColor2` | Color | 渐变结束颜色 |
| `hasExportImage` | bool | 是否有导出切图 |
| `imageUrl` | string | 图片 URL |
| `fillImageUrl` | string | 图片填充 URL |
| `radiusTopLeft` | float | 左上圆角半径（设计稿原始值） |
| `radiusTopRight` | float | 右上圆角半径 |
| `radiusBottomLeft` | float | 左下圆角半径 |
| `radiusBottomRight` | float | 右下圆角半径 |
| `children` | List\<SketchLayer\> | 子图层 |

### SketchData

| 字段 | 类型 | 说明 |
|------|------|------|
| `boardWidth` | float | 画板宽度（board 坐标系，即高倍像素值） |
| `boardHeight` | float | 画板高度（board 坐标系） |
| `sliceScale` | float | 切图缩放比（默认 2） |
| `deviceScale` | float | 设备像素比（PSD: 从 `device` 字段解析，如 xxhdpi=3；Figma: 默认 1） |
| `layers` | List\<SketchLayer\> | 根图层列表 |

---

## 关键类 API 参考

### LanhuUIPrefabBuilder

```csharp
public static class LanhuUIPrefabBuilder
{
    public struct BuildOptions
    {
        public bool importSlices;
        public bool importTexts;
        public Font customFont;
        public int defaultFontSize;
        public bool savePrefab;
        public string prefabDir;
        public Dictionary<string, string> slicePathMap;
        public ITextStrokeStrategy strokeStrategy;       // Legacy Text + useTextColorSetter=false 时使用
        public ITextGradientStrategy gradientStrategy;   // Legacy Text + useTextColorSetter=false 时使用
        public bool useTextColorSetter;                  // 是否使用 TextColorSetter 接管文本效果（与同步窗口共享）
        public TextBackend textBackend;                  // 文本渲染模式
        public float tmpOutlineFactor;                   // TMP 描边系数
#if HAS_TMP
        public TMP_FontAsset tmpFontAsset;               // TMP 字体资源
#endif
    }

    // 根据 TextBackend 动态构建创建器列表
    static List<NodeCreatorBase> BuildCreatorList(TextBackend backend);

    // 在 ContainerNodeCreator 之前插入自定义创建器
    public static void RegisterCreator(NodeCreatorBase creator);

    // 在场景 Canvas 下创建 UI 节点树
    public static GameObject Build(SketchData sketch, string designName, BuildOptions options);
}
```

### LanhuApiClient

```csharp
public class LanhuApiClient : IDisposable
{
    public bool McpAvailable { get; }

    public LanhuApiClient(string cookie, string mcpUrl);
    public void UpdateCookie(string cookie);
    public void UpdateMcpUrl(string url);

    public Task<List<TeamProjectInfo>> GetTeamProjects(string teamId);
    public Task<List<DesignInfo>> GetDesigns(string projectUrl, Action<string> onProjectName = null);
    public Task<List<SliceInfo>> GetSlices(string projectUrl, string designName, float deviceScale = 1f);
    public Task<SketchData> GetSketchData(string projectUrl, string imageId);
    public Task<bool> DownloadImage(string url, string localPath);
    public Task<bool> DownloadImageResized(string url, string localPath, int targetWidth, int targetHeight);

    public static void ParseUrlParams(string url, out string projectId, out string teamId, out string imageId);
}
```

### LanhuSyncTool

```csharp
public static class LanhuSyncTool
{
    // 收集 prefab 上所有 LanhuAnchor
    public static List<LanhuAnchor> CollectAnchors(GameObject prefabRoot);

    // 把 SketchData 树打平为 layer 列表
    public static List<SketchLayer> Flatten(SketchData sketch);

    // 三策略匹配
    public static void Match(
        List<LanhuAnchor> anchors, List<SketchLayer> newLayers,
        out List<MatchEntry> matched, out List<MatchEntry> unmatched, out List<SketchLayer> orphanLayers);

    // 计算 DiffPlan；syncOptions 为 null 时按"使用 TextColorSetter"路线兼容旧调用
    public static DiffPlan BuildDiff(
        GameObject prefabRoot, SketchData newSketch, ColorPalette palette, string newSourceUrl,
        SyncOptions syncOptions = null);

    // 应用 DiffPlan；legacy 模式下额外清理命中文本节点上的 TextColorSetter
    public static int Apply(
        DiffPlan plan, GameObject prefabRoot, ColorPalette palette, string newJsonMd5,
        SyncOptions syncOptions = null);
}

public class SyncOptions
{
    // true：文本字段比对走 TextColorSetter（cN 语义化），调色板差异参与同步
    // false：使用旧版"直接组件"方式，调色板差异跳过；Apply 时清理命中文本节点上的 TextColorSetter
    public bool useTextColorSetter = true;

    // 关闭 TextColorSetter 时应用 OutlineLegacy 差异使用的策略
    public ITextStrokeStrategy strokeStrategy;

    // 关闭 TextColorSetter 时应用 GradientLegacy 差异使用的策略
    public ITextGradientStrategy gradientStrategy;
}
```

> Legacy 模式新增了两类 `DiffField`：`OutlineLegacy`（综合"是否有描边 / 颜色 / 宽度"为一条，apply 时按 `strokeStrategy` 重建 `Outline`）、`GradientLegacy`（综合渐变颜色对，apply 时按 `gradientStrategy` 重建 `LegacyTextGradient`）。文本颜色复用 `DiffField.TextColorRgb` 直接写 `Text.color`。

### LanhuBrowserWindow / LanhuSyncWindow EditorPrefs 共享键

| Key | 类型 | 默认 | 说明 |
|-----|------|------|------|
| `LanhuBrowser_UseTextColorSetter` | bool | `true` | 文本同步方式开关（浏览器 + 同步两窗口共享） |
| `LanhuBrowser_StrokeStrategyIndex` | int | 0 | 描边策略下拉选中项；同步窗口在 `useTextColorSetter=false` 时复用 |
| `LanhuBrowser_GradientStrategyIndex` | int | 0 | 渐变策略下拉选中项；同步窗口在 `useTextColorSetter=false` 时复用 |
| `LanhuBrowser_ForceDownloadAll` | bool | `false` | 是否强制重新下载图片资源（覆盖 `File.Exists` 缓存） |
