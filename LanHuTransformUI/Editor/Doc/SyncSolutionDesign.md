# 蓝湖 → Unity 预设增量同步方案设计

> 版本：v1.0  讨论稿
> 适用：`LanHuTransformUI` 拓展，将"一次性生成器"演进为"可重复同步的设计源"
> 关联模块：`LanhuApiClient` / `LanhuUIPrefabBuilder` / `LanhuBrowserWindow`

> ⚠️ **本文中关于 TextColorSetter / ColorPalette / cN 语义化的章节已废弃**（2026-05-12 起）。
> 相关组件、资源、窗口选项已全部移除，文本同步现统一走"直接组件"方式：
> - `Text.color` 直接同步 RGB
> - 描边走当前选定的 `ITextStrokeStrategy`（增删 `Outline`）
> - 渐变走当前选定的 `ITextGradientStrategy`（增删 `LegacyTextGradient`）
> - 阴影不处理
> 下方涉及 `TextColorSetter` / `ColorPalette` / `ColorIdResolver` / `TextColorDef` / `cN` 解析的章节（§6 / §9.3 / §11 等）仅作历史参考。

---

## 目录

1. [背景与目标](#1-背景与目标)
2. [核心矛盾](#2-核心矛盾)
3. [总体方案](#3-总体方案)
4. [LanhuAnchor — 节点锚点](#4-lanhuanchor--节点锚点)
5. [LanhuPrefabSource — 预设来源记录](#5-lanhuprefabsource--预设来源记录)
6. [ColorPalette + `cN` 约定 — 颜色语义化](#6-colorpalette--cn-约定--颜色语义化)
7. [节点查找策略（多策略 fallback）](#7-节点查找策略多策略-fallback)
8. [边界场景处理](#8-边界场景处理)
9. [字段同步规则](#9-字段同步规则)
10. [同步流程（用户视角）](#10-同步流程用户视角)
11. [数据模型变更](#11-数据模型变更)
12. [落地路线（Step 1 ~ 4）](#12-落地路线step-1--4)
13. [FAQ / 设计取舍](#13-faq--设计取舍)

---

## 1. 背景与目标

### 1.1 现状

`LanHuTransformUI` 当前是 **一次性生成器**：

- `LanhuApiClient.GetSketchData` → 拉取蓝湖 sketch JSON（artboard / board）
- `LanhuUIPrefabBuilder.Build` → 在 Canvas 下从 0 重建整棵 UI 节点树
- `NodeCreators` 系列按节点名/标签匹配，挂 `Image / Text / TextMeshProUGUI` 等组件

### 1.2 问题

进入项目迭代期，下面三件事会同时发生：

1. **美术在蓝湖里改设计** —— 改色、改字号、加节点、删节点、整张重传、换团队组等
2. **Unity 制作者在已生成的预设上做手工修改** —— 重命名节点、挂业务脚本、加子节点、复制节点出多份
3. **二者必须长期共存并互相同步** —— 不能每次美术改色都全量重生成（会冲掉手工修改），也不能放弃跟随蓝湖（会和最新设计偏离）

### 1.3 目标

- **快速** —— 美术只改了颜色/字号 → Unity 侧"一键同步"几秒完成
- **可控** —— 同步前能预览将改动哪些节点、哪些字段；可逐项取消
- **稳定** —— 节点匹配不依赖 name；Unity 侧的重命名、复制节点、加脚本、加子节点都不被破坏
- **可演化** —— 蓝湖侧整张重传、换团队组、节点级替换 等大改也能同步

---

## 2. 核心矛盾

| 矛盾 | 表现 | 解决方向 |
|---|---|---|
| 节点同一性追溯 | name 被 Unity 侧改后，下次同步认不出 | 引入 **稳定 ID（layerId）+ 多策略 fallback** |
| 一对多 | 同一蓝湖图层在 Unity 里被复制成多份 | 索引允许 1 layerId → N 节点，全部同步 |
| 颜色频繁微调 | 每次改 RGB 都要重生成 | **语义化** —— 预设只存 `ColorID`，色值集中在 `ColorPalette.asset` |
| 设计图大改 | layer id 全变 / project_id 都变 | 多策略匹配（layerName + parentName / path）+ 人工映射兜底 |
| 不能丢失手工修改 | 整跑生成会冲掉所有手工内容 | **增量同步**：仅修改命中节点的特定字段，不动 children、不动其他组件 |

---

## 3. 总体方案

```
┌─────────────────────────────────────────────────────────────────┐
│                     LanhuBrowserWindow                          │
│   ┌─────────┬─────────┬─────────────┐                            │
│   │ 生成    │ 配置    │ 同步变更（新） │                            │
│   └─────────┴─────────┴─────────────┘                            │
└──────┬──────────────────────────┬────────────────────────────────┘
       │                          │
       ▼                          ▼
┌───────────────┐      ┌───────────────────────────────────┐
│ 现有生成流程   │      │       LanhuSyncTool（新）         │
│ 整树重建      │      │  1. 拉新 sketch                    │
│               │      │  2. 索引 prefab 锚点               │
│ ↓ 增强        │      │  3. 多策略匹配 + 人工映射           │
│ 挂 LanhuAnchor│      │  4. 生成预览变更列表（diff）        │
│ 挂 Source 头  │      │  5. 用户取舍后 Apply               │
│ 解析 cN→ColorID│      │  6. 写回 anchor / TextColorSetter / │
│               │      │     Text / Image / RectTransform   │
└───────────────┘      └───────────────────────────────────┘

      运行时             ┌─────────────────────────────────┐
            ←─读 ────────│  ColorPalette.asset (15 色槽)    │
                         │  改一处 → 全部使用方实时生效     │
                         └─────────────────────────────────┘
```

---

## 4. LanhuAnchor — 节点锚点

### 4.1 组件定义

```csharp
namespace LanHuTransform.Runtime
{
    /// <summary>
    /// 蓝湖节点锚点。生成器自动挂在每个节点上，供同步工具回溯。
    /// 复制节点时此组件会随同复制（保留同一 layerId），由此实现 1 layer → N 节点的同步。
    /// </summary>
    public class LanhuAnchor : MonoBehaviour
    {
        [Header("当前认领信息（同步时会自动更新）")]
        public string lanhuLayerId;     // 蓝湖图层 id，如 "62:305"
        public string lanhuLayerName;   // 当前对应蓝湖图层 name
        public string lanhuParentName;  // 直接父图层 name
        public string lanhuLayerPath;   // 蓝湖里的完整层级路径
        public string lanhuLayerType;   // textLayer / shapeLayer / symbolInstence...

        [Header("同步控制")]
        public SyncMask allowSync = SyncMask.Default;

        [System.Flags]
        public enum SyncMask
        {
            None     = 0,
            Color    = 1 << 0,   // 文字色 / 描边色 / 渐变色
            Stroke   = 1 << 1,   // 描边宽
            Font     = 1 << 2,   // 字体 / 字号 / 对齐
            Text     = 1 << 3,   // 文本内容（默认不同步）
            Image    = 1 << 4,   // 切图 / 图片填充
            Size     = 1 << 5,   // 节点尺寸 / 圆角
            Position = 1 << 6,   // 节点位置
            All      = ~0,
            Default  = Color | Stroke | Font | Image | Size | Position,  // 不含 Text
        }
    }
}
```

### 4.2 关键约定

- **每个生成节点都挂一个**（不用轻量集中式 Index，方便 Inspector 直接看 / 改）
- **复制时随同复制**，全部副本共享同一 `lanhuLayerId` → 同步时全部一起改
- **想脱钩**：删除该 `LanhuAnchor` 组件，或在 `allowSync` 里 unset 对应位
- **同步成功后自动更新所有字段**（`lanhuLayerId/Name/ParentName/Path`），保持与蓝湖一致

---

## 5. LanhuPrefabSource — 预设来源记录

### 5.1 组件定义

```csharp
namespace LanHuTransform.Runtime
{
    /// <summary>
    /// 预设来源记录。生成器在 prefab 根节点挂一份，记录蓝湖来源 URL 和上次同步信息。
    /// </summary>
    public class LanhuPrefabSource : MonoBehaviour
    {
        [Header("来源（同步时校验）")]
        public string sourceUrl;        // 蓝湖项目页 URL（tid/pid），仅用于反填和换源校验
        public string imageId;          // 蓝湖设计图 image_id（同步拉数据时优先用此字段）
        public string projectName;      // 蓝湖项目名，调试用
        public string designName;       // 蓝湖设计图名

        [Header("上次同步")]
        public string lastSyncJsonMd5;  // 上次同步使用的 sketch JSON md5
        public string lastSyncTime;     // 上次同步时间（ISO 8601）
        public string lastSyncOperator; // 谁同步的（git user.name 或编辑器登录名）
    }
}
```

### 5.2 用途

- **检测换源**：同步时若用户输入的 URL 与 `sourceUrl` 不一致，弹警告（场景 2）
- **检测无变化**：拉到的 sketch JSON md5 与 `lastSyncJsonMd5` 相同 → "无变化，跳过"
- **追责 / 审计**：哪个 prefab 上次同步是谁、什么时候

---

## 6. ColorPalette + `cN` 约定 — 颜色语义化

### 6.1 与美术的命名约定

> **蓝湖 Variables 颜色名以 `cN` 结尾**（N = 1..15）  
> 例：`颜色/填充/c1白`、`颜色/描边/c4绿`、`颜色/c9纯白底`

### 6.2 解析规则

```
正则提取：颜色变量名 → ^.*c(\d+).*$
匹配成功且 1 ≤ N ≤ 15 → ColorID.ColorN
匹配失败 → 退化为 RGB 直填，不挂 TextColorSetter，同步报告标"未语义化"
```

### 6.3 ColorPalette.asset

```csharp
[CreateAssetMenu(fileName = "ColorPalette", menuName = "LanHuTransform/Color Palette")]
public class ColorPalette : ScriptableObject
{
    [System.Serializable]
    public struct Slot
    {
        public ColorID id;            // Color1..Color15
        public Color value;           // 实际色值
        public string lanhuVarName;   // 蓝湖变量名（备查）
        public string lanhuVarId;     // 蓝湖变量 id
    }

    public Slot[] slots = new Slot[15];

    public Color GetColor(ColorID id) { /* 查 slots */ }
}
```

### 6.4 TextColorDef 改造

```csharp
public static class TextColorDef
{
    static ColorPalette _palette;
    
    public static Color GetColor(ColorID id)
    {
        if (_palette == null)
            _palette = Resources.Load<ColorPalette>("ColorPalette");
        return _palette != null ? _palette.GetColor(id) : Color.white;
    }
}
```

### 6.5 同步时如何更新色值

- 同步工具读到 `boundVariables.color.value` 的 RGB
- 比对 `ColorPalette.slots[N - 1].value`，不同则在预览里列出"色值变更"
- Apply 时**只写 `ColorPalette.asset`**，不动任何 prefab（因为预设里只有 ColorID）

---

## 7. 节点查找策略（多策略 fallback）

### 7.1 算法

```
对 prefab 里每个 LanhuAnchor `anchor`，按下列顺序匹配新 sketch JSON：

策略 1 (95% 命中)：
    newLayer.id == anchor.lanhuLayerId
    AND newLayer.type == anchor.lanhuLayerType

策略 2 (整张重传场景)：
    newLayer.name == anchor.lanhuLayerName
    AND newLayer.parent.name == anchor.lanhuParentName
    AND newLayer.type == anchor.lanhuLayerType

策略 3 (路径稳定的兜底)：
    newLayer.absolutePath == anchor.lanhuLayerPath
    AND newLayer.type == anchor.lanhuLayerType

兜底：
    全部失败 → 进入"待人工映射"清单
    （不再做全局同名匹配，避免误中）
```

### 7.2 命中后的行为

- 任何一条策略命中 → **更新 anchor 的所有 4 个字段**（layerId / Name / ParentName / Path），保持与蓝湖最新数据一致
- 下次同步时绝大多数节点会重新落到策略 1（最快路径）

### 7.3 1 vs N 匹配处理

- prefab 索引：`Dictionary<string layerId, List<GameObject>>`（id 重复时全收）
- 命中后**遍历整个 List 全部应用**（因复制份理应一致）

---

## 8. 边界场景处理

### 8.1 场景 1：美术在蓝湖里整张重传新设计

**特征**：`image_id` 不变，但所有 `layer.id` 重新生成。

**处理**：
1. 策略 1 大面积失效
2. 策略 2/3 接管 —— layerName + parentName 通常仍稳定
3. 预览面板的「自动重新认领」区列出所有"新 id ← 旧 anchor"的对应
4. 用户确认 Apply → 所有 anchor 的 `lanhuLayerId` 被覆写为新 id，回到稳定状态

### 8.2 场景 2：换风格上传到新团队组

**特征**：`image_id / project_id / team_id` 全变，但语义同步关系不变。

**处理**：
1. 同步面板顶部输入框输入新蓝湖 URL
2. 工具检测到 URL 与 `LanhuPrefabSource.sourceUrl` 不一致 → 弹警告：
   > "检测到换源：旧 = ...   新 = ...   确认继续将更新 prefab 来源信息"
3. 用户点继续 → 走正常匹配流程（多半走策略 2/3）
4. Apply 时同步更新 `LanhuPrefabSource.sourceUrl`

### 8.3 场景 3：节点级替换

**特征**：美术删了某个节点 A，又新建了节点 B 来代替它的功能，A、B 的 layerId / 可能 name 都不同。

**处理**：
1. 旧 anchor 三策略全失败 → 进"待人工映射"区
2. 新图层 B 没人认领 → 进"未认领的新图层"区
3. 预览面板下半部分有拖拽 UI：
   ```
   待映射的旧 anchor              未认领的新图层
   ─────────────────             ─────────────────
   [Top/Coin/Icon]   ──拖──→    [Top/Coin/IconV2]
   ```
4. 拖拽后建立映射，**Apply 时同时写入全局 `LanhuMappingOverride.asset`**，下次同样的"A→B"映射自动生效

### 8.4 场景 4：蓝湖里图层被删了

**处理**：
- prefab 上 anchor 找不到新 layer → 列入"蓝湖里被删"区，**不动节点**，仅警告
- 同步报告中显式列出，用户自行决定是否手动清理

### 8.5 场景 5：蓝湖新增了图层

**处理**：
- 新 layer 没被任何 anchor 认领且不在 mapping override 中 → 自动按蓝湖原始父子关系插入到 prefab
- 父节点也是新增的 → 递归插入
- 列入"蓝湖新增"区，预览里默认勾选

---

## 9. 字段同步规则

### 9.1 字段映射表

| 源字段（蓝湖 sketch JSON） | 目标（Unity） | 同步方向 | allowSync 位 | 默认勾选 |
|---|---|---|---|---|
| `style.fills[0].color.boundVariables.color.name` | `TextColorSetter.textColor`（解析 cN） | 蓝湖→Unity | Color | ✅ |
| `style.fills[0].color.value` | `ColorPalette.asset[N].value` | 蓝湖→资产 | Color | ✅ |
| `style.borders[0].color.boundVariables.color.name` | `TextColorSetter.outlineColor` | 蓝湖→Unity | Color | ✅ |
| `style.borders[0].width` | `TextColorSetter.outlineWidth` 或 Outline 距离 | 蓝湖→Unity | Stroke | ✅ |
| `text.style.font.size` | `Text.fontSize` / `TMP_Text.fontSize` | 蓝湖→Unity | Font | ✅ |
| `text.style.font.size`（派生） | `Text.resizeTextForBestFit` + `resizeTextMinSize` + `resizeTextMaxSize`（公式 `LanhuTextStyle.ComputeBestFitRange`：`min = max(1, round(fs × 0.1))`、`max = max(1, round(fs × 1))`） | 蓝湖→Unity | Font | ✅ |
| `text.style.font.name` | `Text.font`（查 FontFamilyMap） | 蓝湖→Unity | Font | ✅ |
| `text.style.font.align` / `verticalAlignment` | `Text.alignment` | 蓝湖→Unity | Font | ✅ |
| `text.style.content` | `Text.text` | 蓝湖→Unity | **Text** | ❌（默认不同步） |
| `frame.{left,top,width,height}` | `RectTransform.anchored*` / `sizeDelta` | 蓝湖→Unity | Position+Size | ✅ |
| `radius.{topLeft,...}` | UI 圆角组件参数 / Mask | 蓝湖→Unity | Size | ✅ |
| `image.imageUrl` / `fillImageUrl` | 重新下载覆盖原 PNG（Image.sprite 引用不变） | 蓝湖→资产 | Image | ✅ |
| `boundVariables.fontFamily.name` | 通过 FontFamilyMap.asset 查 | 蓝湖→Unity | Font | ✅ |

### 9.2 同步报告里的"未语义化"提示

- 颜色变量名末尾**没有 `cN`** → 退化为 RGB 直填，预览面板里此节点标"未语义化（建议美术补 cN）"
- 字体名在 `FontFamilyMap.asset` 里没记录 → 标"字体未映射"

### 9.3 ColorPalette 写回时机

- 仅当变量名能解析出 cN 且 RGB 与 ColorPalette 当前色值不同时才写回
- 同一次同步内同一个 ColorN 多次出现 RGB 冲突（理论上不应该）→ 取第一次出现的值，警告

---

## 10. 同步流程（用户视角）

```
1. 蓝湖UI浏览器 → Tab「同步变更」
2. 拖入 prefab + 输入新蓝湖 URL（默认填 LanhuPrefabSource.sourceUrl）
3. 点「拉取并比对」
   ├─ 拉新 sketch JSON
   ├─ 计算 md5，与 lastSyncJsonMd5 比对：相同 → 提示"无变化"
   ├─ 解析 boundVariables → 提取颜色 cN / 描边宽度 / 字体变量
   ├─ 索引 prefab 上所有 LanhuAnchor → Dictionary<layerId, List<GameObject>>
   └─ 应用 7.1 节算法 → 5 类清单（自动命中/重新认领/待映射/新增/被删）
4. 同步预览面板：
   ┌─ 自动命中（策略 1） ── 默认全勾选 ──────────────────────────┐
   │ [v] Top/Coin/Text          textColor   #FFF → cN(#F8F8F8)  │
   │ [v] Bottom/Tab[3]/Text     fontSize    70   → 72            │
   ├─ 自动重新认领（策略 2/3） ── 默认全勾选 ─────────────────────┤
   │ [v] Top/Coin/Icon          重新认领 layerId 62:305 → 71:412 │
   ├─ 待人工映射 ── 拖拽建立 ───────────────────────────────────┤
   │ [Top/Coin/OldIcon]   ──拖──→  [Top/Coin/IconV2]            │
   ├─ 蓝湖新增 ── 默认全勾选 ────────────────────────────────────┤
   │ [v] Top/NewBadge        将插入到 Top 下                     │
   ├─ 蓝湖里被删 ── 仅警告 ──────────────────────────────────────┤
   │ ⚠ Bottom/OldBtn         保留 Unity 节点不动                  │
   ├─ ColorPalette 色值变更 ─────────────────────────────────────┤
   │ [v] Color1: #FF0000 → #FF1A1A                               │
   └─────────────────────────────────────────────────────────────┘
5. （可选）取消勾选不想要的修改，调整人工映射
6. 点「Apply」：
   ├─ 应用所有勾选的字段修改
   ├─ 更新 anchor.lanhuLayerId/Name/ParentName/Path
   ├─ 写 ColorPalette.asset
   ├─ 重新下载切图覆盖
   ├─ 更新 LanhuPrefabSource.sourceUrl / lastSyncJsonMd5 / lastSyncTime
   ├─ 持久化新建的人工映射到 LanhuMappingOverride.asset
   └─ AssetDatabase.SaveAssets
7. 完成弹窗显示"同步报告"摘要
```

---

## 11. 数据模型变更

### 11.1 SketchLayer 新增字段

```csharp
public class SketchLayer
{
    // ... 现有字段保持不变 ...

    // 蓝湖 Variables 绑定信息（boundVariables）
    public string fillColorVarName;     // 例 "颜色/填充/c1白"
    public string fillColorVarId;       // 例 "VariableID:55:555"
    public string borderColorVarName;
    public string borderColorVarId;
    public string textColorVarName;
    public string textColorVarId;
    public string strokeWidthVarName;
    public string strokeWidthVarId;
    public string fontFamilyVarName;
    public string fontFamilyVarId;

    // 渐变两端的变量绑定（数组与 gradientColor1/2 对齐）
    public string[] gradientStopVarNames;
    public string[] gradientStopVarIds;

    // 锚点信息（递归构建时填充）
    public string parentName;       // 直接父图层 name
    public string absolutePath;     // "背景图/顶部导航/金币/12345"
}
```

### 11.2 LanhuApiClient 改动

**新方法**：

```csharp
// 在 ParseLayer 内调用
void ParseBoundVariables(JToken token, SketchLayer layer)
{
    // boundVariables.fills[0].name → fillColorVarName
    // style.fills[0].color.boundVariables.color → fillColorVarId
    // style.borders[0].color.boundVariables.color → borderColorVarName/Id
    // text.style.color.boundVariables.color → textColorVarName/Id
    // boundVariables.strokeWeight → strokeWidthVarName/Id
    // boundVariables.fontFamily[0] → fontFamilyVarName/Id
    // style.fills[*].gradient.stops[*].color.boundVariables → gradientStopVarNames
}

// 在 ParseLayer 递归时传 parentName / 累积 path
SketchLayer ParseLayer(JToken token, float deviceScale, string parentName, string parentPath)
{
    layer.parentName = parentName;
    layer.absolutePath = string.IsNullOrEmpty(parentPath) ? layer.name : parentPath + "/" + layer.name;
    // ... 其余不变 ...
    foreach (child) ParseLayer(child, deviceScale, layer.name, layer.absolutePath);
}
```

### 11.3 NodeCreatorBase 改动

```csharp
public abstract class NodeCreatorBase
{
    // 现有方法 ...

    /// <summary>
    /// 子类 Create 末尾调用：挂锚点 + 设置 TextColorSetter
    /// </summary>
    protected static void AttachAnchor(GameObject go, SketchLayer layer)
    {
        var anchor = go.AddComponent<LanhuAnchor>();
        anchor.lanhuLayerId = layer.id;
        anchor.lanhuLayerName = layer.name;
        anchor.lanhuParentName = layer.parentName;
        anchor.lanhuLayerPath = layer.absolutePath;
        anchor.lanhuLayerType = layer.type;
    }

    /// <summary>
    /// 文本节点用：把变量名解析成 ColorID 写到 TextColorSetter
    /// </summary>
    protected static void ApplyTextColorSemantic(GameObject go, SketchLayer layer)
    {
        var setter = go.GetComponent<TextColorSetter>() ?? go.AddComponent<TextColorSetter>();
        setter.textColor    = ColorIdResolver.Resolve(layer.textColorVarName)   ?? ColorID.None;
        setter.outlineColor = ColorIdResolver.Resolve(layer.borderColorVarName) ?? ColorID.None;
        // ... 渐变同理 ...
    }
}
```

### 11.4 新工具类 ColorIdResolver

```csharp
public static class ColorIdResolver
{
    static readonly Regex CnPattern = new Regex(@"c(\d+)", RegexOptions.IgnoreCase);

    public static ColorID? Resolve(string lanhuVarName)
    {
        if (string.IsNullOrEmpty(lanhuVarName)) return null;
        var m = CnPattern.Match(lanhuVarName);
        if (!m.Success) return null;
        if (!int.TryParse(m.Groups[1].Value, out var n)) return null;
        if (n < 1 || n > 15) return null;
        return (ColorID)n;
    }
}
```

---

## 12. 落地路线（Step 1 ~ 4）

### Step 1：锚点 & 来源记录

**交付**：

- [ ] `Runtime/LanhuAnchor.cs`
- [ ] `Runtime/LanhuPrefabSource.cs`
- [ ] `Editor/LanhuDataModels.cs` 增加 `parentName / absolutePath`
- [ ] `Editor/LanhuApiClient.cs`：`ParseLayer` 递归填 parentName/absolutePath
- [ ] `Editor/NodeCreators/NodeCreatorBase.cs`：`AttachAnchor()` 工具方法
- [ ] 各 NodeCreator 子类的 `Create` 末尾调用 `AttachAnchor`
- [ ] `LanhuUIPrefabBuilder.Build` 在根节点挂 `LanhuPrefabSource`

**验证**：

- 重跑生成 → Hierarchy 里每个节点有 `LanhuAnchor` 且字段正确
- Ctrl+D 复制节点 → 副本保留同一 layerId
- Inspector 修改 anchor.allowSync → 字段保持

### Step 2：颜色语义化

**交付**：

- [ ] `Runtime/ColorPalette.asset`（ScriptableObject + 默认 15 色）
- [ ] `Runtime/TextColorDef.cs` 改造为查 ColorPalette.asset
- [ ] `Editor/ColorIdResolver.cs`
- [ ] `LanhuDataModels.cs` 增加 `*VarName` / `*VarId` 字段
- [ ] `LanhuApiClient.ParseBoundVariables` + 在 ParseTextInfo / ParseFillInfo / ParseBorderInfo / ParseGradientInfo 中调用
- [ ] 文本/形状创建器在 `Create` 末尾调用 `ApplyTextColorSemantic`

**验证**：

- 跑生成 → 文本节点 `TextColorSetter.textColor = Color1`，预设里 `Text.color` 不再硬编码
- 改 `ColorPalette.asset[Color1]` → 场景所有 ColorN 节点实时变色
- 美术变量名末尾无 cN → 节点退化 RGB 直填，日志/预览警告"未语义化"

### Step 3：同步引擎与 UI

**交付**：

- [ ] `Editor/LanhuSyncTool.cs` —— 多策略匹配、diff 计算、Apply
- [ ] `LanhuBrowserWindow` 新增 Tab「同步变更」
- [ ] 同步预览 UI（5 个分区：自动命中 / 自动重新认领 / 待映射 / 新增 / 被删 + 色值变更）
- [ ] 检测换源 + 警告对话框
- [ ] 同步报告（Console + 弹窗摘要）

**验证**：

- 改蓝湖某文本颜色变量 → 同步 → 仅 ColorPalette 被改，prefab 文件 git diff 为空
- 改字号 → 同步 → 仅 fontSize 字段改，其他无差异
- 修改 prefab 节点名 → 同步 → 节点仍被命中（策略 1）
- 复制节点 N 份 → 同步 → 全部同步
- 模拟整张重传（手动改 lanhu sketch JSON 里的 layer id）→ 同步 → 走策略 2/3 全部重新认领

### Step 4：人工映射 & 持久化

**交付**：

- [ ] `Editor/LanhuMappingOverride.asset`（ScriptableObject，全局一份）
- [ ] 同步预览 UI 里"待人工映射"区的拖拽交互
- [ ] Apply 时把映射写回 asset
- [ ] 工具加载时自动读取并参与匹配（在策略 1 之前还是兜底之后？详见 13.4）

**验证**：

- 模拟节点级替换 → 拖拽建立映射 → Apply
- 第二次同步同一份数据 → 映射自动生效，无需再拖

---

## 13. FAQ / 设计取舍

### 13.1 为什么不在生成器里就把所有字段都"语义化"？

会过度工程。**颜色**频繁微调且天然语义化（设计变量），**字号/尺寸/位置**通常一次性确定后改动少，直接覆盖 + `allowSync` 控制脱钩已足够。

### 13.2 为什么文本内容默认不同步？

游戏运行时 `Text.text = "10000"` 这类是动态赋值，蓝湖里的文字（`12345`、`Level 18`）多半是占位，全量覆盖反而干扰。需要时单独勾选。

### 13.3 为什么去掉"全局同名匹配"策略？

`Main_Box_line` 这种公共组件在一个设计图里出现 4 次以上很常见，全局匹配会把 4 个 anchor 全错匹到第一个新 layer。父节点限定（策略 2）才稳。

### 13.4 LanhuMappingOverride 在匹配链中的位置

放在策略 1 之前。理由：人工映射是"权威指定"，应优先于自动匹配。

```
策略 0：人工映射表（mapping override）
策略 1：layerId
策略 2：name + parentName
策略 3：absolutePath
```

### 13.5 切图重新下载会破坏 git history 吗？

会产生 png 二进制 diff。但因文件路径不变、Image.sprite 引用不变，prefab 文件本身没 diff，是预期行为。重要资源建议用 git LFS。

### 13.6 同一图层在 Unity 里被复制了 N 份后，其中一份的 allowSync 被改成只同步 Color，会怎样？

每份独立判断 allowSync。只同步颜色的那份，下次同步只改它的颜色，字号/尺寸保持原状。

### 13.7 为什么 ColorPalette 用 ScriptableObject 而不是直接改 cs 文件？

- 不污染源代码 git diff
- 所见即所得（Inspector 调色 → 实时刷新场景）
- 可以做多套 palette 切换（如黑/白主题）

---

## 14. 后续可选演进

- **多 prefab 批量同步** —— 选中目录批跑
- **CI 检查** —— PR 触发"是否所有 anchor 都能在最新蓝湖里命中策略 1/2"
- **运行时主题切换** —— ColorPalette 多套，运行时切换
- **更多 ID 体系** —— FontSizeID / SpacingID（如果美术真的也想语义化字号）

---

## 15. 同步选项（SyncOptions）与 Legacy 模式

§6 引入 `TextColorSetter` 后，部分项目仍需要回退到"直接挂 Outline / LegacyTextGradient"的旧版做法（例如已有运行时主题方案不希望多一层 setter，或需要兼容历史 prefab）。为此 `LanhuSyncTool` 暴露 `SyncOptions`，由「蓝湖 UI 浏览器」和「蓝湖 UI 同步」两个窗口共享同一份配置（EditorPrefs key：`LanhuBrowser_UseTextColorSetter`）。

### 15.1 SyncOptions 结构

```csharp
public class SyncOptions
{
    public bool useTextColorSetter = true;      // 默认沿用 §6 语义化路线
    public ITextStrokeStrategy strokeStrategy;  // OFF 时使用，从 LanhuBrowser_StrokeStrategyIndex 解析
    public ITextGradientStrategy gradientStrategy; // OFF 时使用，从 LanhuBrowser_GradientStrategyIndex 解析
}
```

`BuildDiff` 与 `Apply` 都接受可选 `SyncOptions`，未传时使用默认值（向后兼容旧调用）。

### 15.2 模式对照

| 维度 | ON（默认）TextColorSetter | OFF（Legacy）直接组件 |
|---|---|---|
| Build 阶段（`TextNodeCreator.Create`） | 末尾调 `ApplyTextColorSemantic`，挂 `TextColorSetter` 接管颜色 / 描边 / 渐变 / 阴影 | 末尾调 `ctx.gradientStrategy.ApplyGradient` + `ctx.strokeStrategy.ApplyStroke`，不挂 setter，不处理 Shadow（蓝湖无该字段） |
| Sync 阶段比对（`BuildTextDiffs`） | `TextColor` / `TextColorRgb`（cN 语义化）+ `OutlineColor` + `OutlineWidth`（写入 setter） | `TextColorRgb`（直接写 `Text.color`）+ `OutlineLegacy`（一条综合 diff，apply 时按策略重建 `Outline`）+ `GradientLegacy`（一条综合 diff，apply 时按策略重建 `LegacyTextGradient`） |
| Sync 阶段调色板回写（`BuildPaletteDiffs`） | 参与比对，写回 `ColorPalette.asset` | 跳过（legacy 模式不依赖 cN） |
| Sync 阶段 Apply 收尾 | 对 `setterTouched` 调一次 `setter.Apply()` 重建 Outline / Gradient | 遍历 `autoHit + reclaimed` 中所有 `textLayer` 锚点，`DestroyImmediate` 残留的 `TextColorSetter`，避免运行期 Awake 重建覆盖同步结果 |

### 15.3 `BuildContext` 在 Sync 时的最小化构造

Legacy 模式下，sync 的 apply lambda 需要调 `strokeStrategy.ApplyStroke(go, layer, ctx)` / `gradientStrategy.ApplyGradient(go, layer, ctx)`，但 sync 没有完整的 Builder 上下文。`LanhuSyncTool.MakeSyncBuildContext()` 提供最小化版本：

- `sx = sy = 1f`：依赖 `LanhuUIPrefabBuilder.EnsureCanvas` 在生成时已把 CanvasScaler `referenceResolution` 设为 boardSize，prefab 顶层与蓝湖 board 1:1
- `deviceScale = 1f` / `importTexts = true` / `importSlices = true`：策略目前不读这些字段，仅占位

如果未来策略需要 Builder 上下文中其它字段（如 `font`、`tmpFontAsset`），需要扩展 `MakeSyncBuildContext` 或者把它直接挂到 `SyncOptions` 上，由窗口构造时填入。

### 15.4 模式切换的边界

- 用户在同步窗口切换 `useTextColorSetter` 后，旧的 `DiffPlan` 立刻作废（`_plan = null`），UI 提示重新「拉取并比对」。这是因为字段差比对结果与所选模式强绑定（diff 类型不同、apply 闭包捕获的策略也不同）。
- **混合模式不被支持**：同一次 Apply 不能"部分节点走 setter，部分节点走 legacy"。若仓库里同时存在 setter 和无 setter 的 prefab，需分两次同步、分别切换开关。
- ON → OFF 后第一次 Apply 时，会把命中的所有文本节点上残留的 `TextColorSetter` 全部清理掉，并在 Console 输出 `[LanhuSync] 已清理 TextColorSetter（legacy 模式）：{path}`，方便审计。
- OFF → ON 不会自动给文本节点补回 `TextColorSetter`。若需要，请用「蓝湖 UI 浏览器」对应设计图重新生成一次预设。

### 15.5 命名约定与 EditorPrefs 共享键

| Key | 类型 | 默认 | 说明 |
|---|---|---|---|
| `LanhuBrowser_UseTextColorSetter` | bool | true | 浏览器 + 同步窗口共享 |
| `LanhuBrowser_StrokeStrategyIndex` | int | 0 | 描边策略下拉选中项 |
| `LanhuBrowser_GradientStrategyIndex` | int | 0 | 渐变策略下拉选中项 |
| `LanhuBrowser_ForceDownloadAll` | bool | false | 强制重新下载图片资源（覆盖 File.Exists 缓存） |
