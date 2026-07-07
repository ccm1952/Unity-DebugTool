# 蓝湖设计图分组 — 详细设计

> 版本：v1.1 讨论稿（基于真实 `project_sectors` endpoint；v1.0 因 API 假设错误已重写）
> 关联：[DesignListGrouping_Research.md](DesignListGrouping_Research.md)
> 触及模块：`LanhuApiClient.cs` / `LanhuDataModels.cs` / `LanhuBrowserWindow.cs`

---

## 目录

1. [设计目标](#1-设计目标)
2. [总体架构](#2-总体架构)
3. [数据模型变更](#3-数据模型变更)
4. [API 层改造](#4-api-层改造)
5. [分组装配算法（核心）](#5-分组装配算法核心)
6. [UI 改造](#6-ui-改造)
7. [关键伪代码](#7-关键伪代码)
8. [边界场景表](#8-边界场景表)
9. [兼容性与影响面](#9-兼容性与影响面)
10. [落地步骤建议](#10-落地步骤建议)
11. [v1 之后的可选扩展](#11-v1-之后的可选扩展)
12. [FAQ / 设计取舍](#12-faq--设计取舍)

---

## 1. 设计目标

| 目标 | 衡量 |
|---|---|
| **正确性** | 与蓝湖网页 sidebar 视觉完全一致：组名、组数量、组排序、"未分组"占位 |
| **零配置** | 用户不用点任何"分组开关"，加载项目后自动按蓝湖原生分组展示 |
| **可读** | 折叠头清晰，组内行渲染逻辑完全不变 |
| **可操作** | 组级「全选 / 反选」按钮，方便按业务批量勾 |
| **降级安全** | sectors 接口失败时优雅降级到扁平列表（与现有体验一致），状态栏给出原因 |
| **零回归** | 不破坏现有「批量下载 / 批量生成 / 详情面板 / 搜索 / 加载 / 历史记录」任何链路 |
| **不污染** | 不引入 EditorPrefs 新键；不需要数据迁移；不影响同步窗口 / Prefab Migrator |

---

## 2. 总体架构

```
┌─────────────────────────────────────────────────────────────────────┐
│                       LanhuBrowserWindow.OnGUI                      │
│   ┌─ DrawConfigSection ─────────────────────────────────────┐       │
│   ├─ DrawUrlInputSection ────────────────────────────────────┤       │
│   ├─ DrawHistorySection ──────────────────────────────────────┤       │
│   ├─ DrawDesignListPanel  ←── 本次改造主战场                  │       │
│   │     ├─ 顶部工具条（搜索 / 全选 / 取消 / 批量下载 / 批量生成）│       │
│   │     └─ Scroll:                                          │       │
│   │            ├─ 若 _groups 有内容 → 折叠树渲染              │       │
│   │            └─ 否（sectors 拉失败）→ 扁平 fallback         │       │
│   ├─ DrawDetailPanel ─────────────────────────────────────────┤       │
│   └─ DrawStatusBar ───────────────────────────────────────────┘       │
│                                                                     │
│   加载流程：LoadDesignsFromUrl                                      │
│     1) GetDesigns()        →  _designs                              │
│     2) GetProjectSectors() →  _sectors（失败则 null 并提示）         │
│     3) GroupingService.Build(_designs, _sectors) → _groups          │
└─────────────────────────────────────────────────────────────────────┘
```

模块边界：

```
LanhuApiClient
    ├─ GetDesigns()           → 既有，不动
    └─ GetProjectSectors(pid) → 新增：返回 List<SectorInfo>

LanhuDataModels
    ├─ DesignInfo             → 新增 sectorId, sectorName, sectorOrder（可选辅助字段）
    ├─ SectorInfo (新)        → { id, parentId, name, order, imageIds }
    └─ DesignGroup (新)       → { key, displayName, order, designIndices }

LanhuBrowserWindow
    ├─ _designs               → 既有（API 直出）
    ├─ _sectors               → 新增（API 直出；null = 拉失败）
    ├─ _groups                → 新增（GroupingService 装配；可能为空）
    ├─ _foldStates            → 新增（运行时 Dict<string,bool>，不持久化）
    ├─ _searchSavedFold       → 新增（搜索前的 _foldStates 备份）
    └─ GroupingService        → 新增静态类（纯函数，可单元测试）
```

---

## 3. 数据模型变更

修改文件：`LanhuDataModels.cs`

### 3.1 `DesignInfo` 扩展

```csharp
[Serializable]
public class DesignInfo
{
    public string id;
    public string name;
    public float  width;
    public float  height;
    public string url;
    public int    index;

    // ── 新增（运行时由 GroupingService 写入；API 不直接返回） ──
    // 不写 EditorPrefs / 不参与 JSON 序列化；仅用于 UI / 详情面板 / 日志方便查看归属
    public string sectorId;     // 例: "635e9edd-..."；null = 未分组
    public string sectorName;   // 例: "1.5.0"；null = 未分组
    public int    sectorOrder;  // 蓝湖排序权重；未分组 = int.MinValue（永远最末）
}
```

> 该三个字段是**冗余信息**（真正的归属信息存于 `DesignGroup.designIndices`）。冗余字段只为方便 detail 面板 / 日志显示，不参与归属计算。可选实施：v1 可以不加这三个字段，等 v2 需要再加。**简化方案：v1 不加，等真有展示需求再补**。

### 3.2 新增 `SectorInfo`（API 直出模型）

```csharp
[Serializable]
public class SectorInfo
{
    public string id;
    public string parentId;       // 父分组 ID，空串表示根级
    public string name;
    public int    order;          // 排序权重，降序：值越大越靠前
    public List<string> imageIds; // 该分组里的设计图 id 列表
}
```

### 3.3 新增 `DesignGroup`（视图模型）

```csharp
[Serializable]
public class DesignGroup
{
    /// <summary>组键：稳定唯一字符串，用于折叠状态 key。等于 sector.id；"未分组"用常量。</summary>
    public string key;

    /// <summary>显示用组名，标题行展示。</summary>
    public string displayName;

    /// <summary>排序权重；DESC。"未分组"固定为 int.MinValue 永远最末。</summary>
    public int order;

    /// <summary>组内设计图在 _designs 数组中的下标列表（保持 API 返回顺序）。</summary>
    public List<int> designIndices = new();
}
```

**为什么用 `designIndices` 而非直接持 `DesignInfo` 引用？**
- 现有勾选状态用 `_selectedDesigns: HashSet<int>`，记的是 `_designs` 下标
- 详情面板用 `_detailDesignIndex: int`，同样是 `_designs` 下标
- 用 index 作为唯一身份，可零成本兼容已有勾选 / 详情逻辑

---

## 4. API 层改造

修改文件：`LanhuApiClient.cs`

### 4.1 新增方法 `GetProjectSectors`

放在 `#region Public API: designs` 之后、`#region Public API: slices` 之前：

```csharp
#region Public API: sectors

/// <summary>
/// 拉取蓝湖项目「分组列表」（对应网页 sidebar 的 1.5.0 / UI / 竞品 等）。
/// 注意：本接口只需 project_id，不要 team_id。
/// 返回 null 表示拉取失败（401 / 30002 / 网络错误等），调用方应降级为扁平展示。
/// </summary>
public async Task<List<SectorInfo>> GetProjectSectors(string projectUrl)
{
    ParseUrlParams(projectUrl, out var projectId, out _, out _);
    if (string.IsNullOrEmpty(projectId))
    {
        Debug.LogWarning($"{Tag} GetProjectSectors: cannot parse project_id from {projectUrl}");
        return null;
    }

    var apiUrl = $"{LanhuBase}/api/project/project_sectors?project_id={projectId}";

    JObject json;
    try { json = await LanhuGet(apiUrl); }
    catch (Exception e)
    {
        Debug.LogWarning($"{Tag} GetProjectSectors failed: {e.Message}");
        return null;
    }

    if (json.Value<string>("code") != "00000")
    {
        Debug.LogWarning($"{Tag} GetProjectSectors API error: code={json.Value<string>("code")} msg={json.Value<string>("msg")}");
        return null;
    }

    var arr = json.SelectToken("data.sectors") as JArray;
    if (arr == null) return new List<SectorInfo>();   // 项目存在但未创建任何分组

    var result = new List<SectorInfo>();
    foreach (var s in arr)
    {
        var sector = new SectorInfo
        {
            id       = s.Value<string>("id") ?? "",
            parentId = s.Value<string>("parent_id") ?? "",
            name     = s.Value<string>("name") ?? "",
            order    = s.Value<int?>("order") ?? 0,
            imageIds = new List<string>()
        };
        var imgs = s["images"] as JArray;
        if (imgs != null)
            foreach (var iid in imgs) sector.imageIds.Add(iid.Value<string>());
        result.Add(sector);
    }

    Debug.Log($"{Tag} GetProjectSectors OK: {result.Count} sectors, total images={result.Sum(x => x.imageIds.Count)}");
    return result;
}

#endregion
```

### 4.2 不动 `GetDesigns`

`GetDesigns` 已经返回 `List<DesignInfo>`，本次**不解析** `images[i].group` 字段（与 sectors 无关），保持原状。

### 4.3 不走 MCP

lanhu-mcp 上游**没有**对应 sectors 的工具（已通过源码 grep 确认）。`GetProjectSectors` 直接走 REST（与 `GetDesignsDirect` 等同的 cookie 鉴权路径），不再尝试 MCP fallback。

---

## 5. 分组装配算法（核心）

新增静态类 `GroupingService`（建议放在 `LanhuBrowserWindow.cs` 末尾或单独追加在 `LanhuDataModels.cs` 同文件）。

### 5.1 入口

```csharp
internal static class GroupingService
{
    public const string UngroupedKey  = "__ungrouped__";
    public const string UngroupedName = "未分组";
    public const int    UngroupedOrder = int.MinValue;

    /// <summary>
    /// 装配设计图分组列表。
    /// - 若 sectors == null（拉取失败）→ 返回 null，调用方应降级扁平
    /// - 若 sectors.Count == 0（项目未建过分组）→ 返回单个"未分组"组，包含所有图
    /// - 否则按 sector 顺序分组 + 末尾追加"未分组"虚拟组（包含未归属到任何 sector 的图）
    /// </summary>
    public static List<DesignGroup> Build(List<DesignInfo> designs, List<SectorInfo> sectors);
}
```

### 5.2 完整流程

```
Build(designs, sectors):
  if sectors == null:                       # API 拉取失败
    return null                             # ← 调用方降级扁平

  # 建立反查表：imageId → 在 _designs 数组中的下标
  idToIndex = {}
  for i in 0..designs.Count-1:
    idToIndex[designs[i].id] = i

  # 已被任意 sector 引用的设计图 id 集合（用于计算"未分组"）
  assignedIds = HashSet<string>

  # 第一遍：把每个 sector 转成 DesignGroup
  groups = []
  for s in sectors:
    g = DesignGroup {
      key = s.id,                            # 直接用 sector.id；杜绝同名歧义
      displayName = string.IsNullOrEmpty(s.name) ? $"(未命名 #{s.order})" : s.name,
      order = s.order,
      designIndices = []
    }

    # 维持 sector.imageIds 给定的顺序（蓝湖网页里组内顺序是用户拖出来的）
    for imgId in s.imageIds:
      if idToIndex.TryGetValue(imgId, out idx):
        if not assignedIds.Contains(imgId):  # 同图跨 sector 时取首个（multi_first）
          g.designIndices.Add(idx)
          assignedIds.Add(imgId)
      else:
        # sector 列表里的 imageId 在 _designs 里找不到（罕见，可能图被删但 sector 未刷新）
        Debug.LogWarning($"{Tag} sector '{s.name}' references unknown imageId {imgId}, skipping")

    groups.Add(g)

  # 第二遍：计算"未分组"组（imageId not in assignedIds）
  ungrouped = DesignGroup {
    key = UngroupedKey, displayName = UngroupedName, order = UngroupedOrder, designIndices = []
  }
  for i in 0..designs.Count-1:
    if not assignedIds.Contains(designs[i].id):
      ungrouped.designIndices.Add(i)

  # 排序：sectors 按 order DESC；ungrouped 永远末尾（order = int.MinValue）
  groups.Sort((a, b) => b.order.CompareTo(a.order))

  # "未分组"始终展示（即便成员为 0）
  groups.Add(ungrouped)

  return groups
```

### 5.3 嵌套 sector（`parent_id`）的临时处理

v1 不构建树形。所有 sector（无论 `parent_id` 是否为空）都按 `order DESC` 排成一级。

- 当前实测样本所有 sector 的 `parent_id == ""`，扁平等于真实结构
- 未来如发现 `parent_id != ""` 的项目，UI 上仍可见但**层级关系丢失**（v2 修复）
- 这是一个**已知缺陷**，文档明确标注 → 避免实施后被当成 bug 报回来

### 5.4 "未分组" 始终存在

- 即使 `ungrouped.designIndices.Count == 0`，仍展示该组标题行（与蓝湖网页 sidebar 完全一致）
- 当前样本：实测"未分组"为 0，但前端 sidebar 仍显示「未分组 (0)」 → 客户端跟随

### 5.5 sectors 拉取失败的降级

- `GetProjectSectors` 返回 null → `_groups = null`
- `DrawDesignListPanel` 检测 `_groups == null` → 回退到**与改造前完全相同**的扁平 for 循环
- 状态栏（`_statusMsg`）追加一行：`分组数据加载失败，已降级为扁平列表`

---

## 6. UI 改造

### 6.1 顶部工具条（保持不变）

`DrawDesignListPanel` 顶部「全选 / 取消 / 批量下载 / 批量生成」按钮**完全不动**，仍作用于 `_selectedDesigns` 全局集合。

### 6.2 主列表 — 折叠树

替换 `DrawDesignListPanel` 中 `_designScroll` 之后的扁平 for 循环段。

伪布局：

```
└── ScrollView (_designScroll)
    ├── ▼  1.5.0  (8)         [全选]  [反选]
    │   ├─ [✓] [1] 收藏_展开书      (1080x2338)
    │   ├─ [ ] [2] 收藏_闭合书      (1080x2338)
    │   └─ ...
    ├── ▶  1.4.0  (7)         [全选]  [反选]
    │     （折叠时不绘制组内行）
    ├── ▼  1.3.0  (14) [全选] [反选]
    │   └─ ...
    ├── ▼  1.2.0  (3)  ...
    ├── ▼  UI     (36) ...
    ├── ▼  竞品   (1)  ...
    └── ▼  未分组 (0)         [全选(灰)] [反选(灰)]
          （成员为 0 时显示一行 mini label "(无未分组设计图)"）
```

**标题行元素：**

| 元素 | 行为 |
|---|---|
| `▼ / ▶` | 折叠箭头（`EditorGUILayout.Foldout`） |
| `{displayName} ({count})` | 组名 + 当前**搜索可见**成员数（搜索时数字会变） |
| `[全选]` | 把组内所有可见 `designIndices` 加到 `_selectedDesigns` |
| `[反选]` | 翻转组内每个可见 index 的勾选状态 |

成员为 0 的"未分组"组：标题行仍画，但「全选/反选」按钮 disable；组内显示一行灰色 mini label `"(无未分组设计图)"`，与蓝湖网页 sidebar 体验对齐。

### 6.3 sectors 失败的扁平 fallback

```csharp
if (_groups == null)
{
    // 与改造前完全相同的扁平渲染（保留作为 fallback）
    for (int i = 0; i < _designs.Count; i++) {
        // ... 原有 i == _detailDesignIndex 高亮 + Toggle + 设计图行 ...
    }
}
else
{
    // 折叠树渲染（详见 §7.2）
}
```

### 6.4 搜索行为（`search_force_expand`）

```
on _searchFilter changed:
  if filter just became non-empty:
    _searchSavedFold = clone(_foldStates)
    _foldStates = {} (空 = 全部展开)
  elif filter just became empty:
    _foldStates = _searchSavedFold ?? {}
    _searchSavedFold = null
```

- 搜索期间不修改持久化（本来也不持久化），仅运行时备份字典
- 命中过滤的是设计图名（与现有逻辑一致）
- 组内 0 个命中时，标题行整体隐藏；搜索清空后恢复
- 不实现"组名命中" — 保持最小行为

### 6.5 不持久化的运行时状态（`pers_none`）

| 字段 | 类型 | 生命周期 |
|---|---|---|
| `_sectors` | `List<SectorInfo>`（或 null） | 与 `_designs` 同生命周期；每次 `LoadDesignsFromUrl` 重拉 |
| `_groups` | `List<DesignGroup>`（或 null） | 由 `_designs + _sectors` 派生；每次重建 |
| `_foldStates` | `Dictionary<string, bool>` | 同上；窗口关闭即丢 |
| `_searchSavedFold` | `Dictionary<string, bool>` | 搜索期间临时备份 |

### 6.6 详情面板 / 历史记录 / 项目选择器（不变）

- `DrawDetailPanel`、`DrawHistorySection`、`DrawProjectPicker`：**完全不修改**
- `_detailDesignIndex` 仍指 `_designs` 下标，组内点击进入详情逻辑保留

---

## 7. 关键伪代码

### 7.1 `LoadDesignsFromUrl` 改造

```csharp
void LoadDesignsFromUrl(string url)
{
    // ... 既有 Cookie 校验 / 团队选择器分支不动 ...

    EditorPrefs.SetString(PK_LastUrl, url);
    _showProjectPicker = false;
    _teamProjects.Clear();

    RunAsync("加载设计图列表...", async () =>
    {
        UpdateProgress("蓝湖 UI 浏览器", "获取设计图列表...", 0.3f);
        string resolvedName = null;
        var designs = await _api.GetDesigns(url, name => resolvedName = name);

        UpdateProgress("蓝湖 UI 浏览器", "获取分组列表...", 0.7f);
        var sectors = await _api.GetProjectSectors(url);   // ← 新增

        EditorApplication.delayCall += () =>
        {
            _designs = designs;
            _sectors = sectors;
            _selectedDesigns.Clear();
            _detailDesignIndex = -1;
            _slices.Clear();
            _sketchData = null;

            // ── 重建分组视图 ──
            _groups = sectors == null
                ? null
                : GroupingService.Build(designs, sectors);
            _foldStates.Clear();
            _searchSavedFold = null;
            if (sectors == null)
                SetStatus("分组数据加载失败，已降级为扁平列表（其余功能不受影响）");

            if (!string.IsNullOrEmpty(resolvedName))
                _projectName = resolvedName;
            else if (string.IsNullOrEmpty(_projectName))
                _projectName = pid;

            AddHistory(url, pid, tid);
            Repaint();
        };
    });
}
```

### 7.2 `DrawDesignListPanel` 主循环替换段

```csharp
_designScroll = EditorGUILayout.BeginScrollView(_designScroll);
bool isSearching = !string.IsNullOrEmpty(_searchFilter);

if (_groups == null)
{
    // ── Fallback：与改造前完全一致的扁平渲染 ──
    for (int i = 0; i < _designs.Count; i++)
    {
        var d = _designs[i];
        if (isSearching && d.name.IndexOf(_searchFilter, StringComparison.OrdinalIgnoreCase) < 0)
            continue;
        DrawDesignRow(i, d);   // 提取出来的辅助函数，与现有行渲染等价
    }
}
else
{
    // ── 折叠树渲染 ──
    foreach (var g in _groups)
    {
        var visibleIndices = isSearching
            ? g.designIndices.Where(i =>
                _designs[i].name.IndexOf(_searchFilter, StringComparison.OrdinalIgnoreCase) >= 0).ToList()
            : g.designIndices;

        // 搜索时空组隐藏；"未分组"无成员时仍展示（占位行为与蓝湖一致）
        if (isSearching && visibleIndices.Count == 0) continue;

        bool expanded = !_foldStates.TryGetValue(g.key, out var v) || v;
        if (isSearching) expanded = true;

        using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
        {
            var newExpanded = EditorGUILayout.Foldout(expanded,
                $"{g.displayName} ({visibleIndices.Count})", true);
            if (!isSearching && newExpanded != expanded)
                _foldStates[g.key] = newExpanded;

            EditorGUI.BeginDisabledGroup(visibleIndices.Count == 0);
            if (GUILayout.Button("全选", GUILayout.Width(40)))
                foreach (var i in visibleIndices) _selectedDesigns.Add(i);
            if (GUILayout.Button("反选", GUILayout.Width(40)))
                foreach (var i in visibleIndices)
                    if (!_selectedDesigns.Remove(i)) _selectedDesigns.Add(i);
            EditorGUI.EndDisabledGroup();
        }

        if (!expanded) continue;

        EditorGUI.indentLevel++;
        if (visibleIndices.Count == 0)
        {
            EditorGUILayout.LabelField("(无未分组设计图)", EditorStyles.miniLabel);
        }
        else
        {
            foreach (var i in visibleIndices)
                DrawDesignRow(i, _designs[i]);
        }
        EditorGUI.indentLevel--;
    }
}

EditorGUILayout.EndScrollView();
```

`DrawDesignRow(int i, DesignInfo d)` 是从现有 for 内部抽出的辅助函数，与当前实现等价（保留 `i == _detailDesignIndex` 高亮 + Toggle + 点击进入详情逻辑）。

### 7.3 搜索切换逻辑

```csharp
EditorGUI.BeginChangeCheck();
_searchFilter = EditorGUILayout.TextField(_searchFilter, EditorStyles.toolbarSearchField);
if (EditorGUI.EndChangeCheck())
{
    bool nowSearching = !string.IsNullOrEmpty(_searchFilter);
    bool wasSearching = _searchSavedFold != null;
    if (nowSearching && !wasSearching)
    {
        _searchSavedFold = new Dictionary<string, bool>(_foldStates);
        _foldStates.Clear();
    }
    else if (!nowSearching && wasSearching)
    {
        _foldStates = _searchSavedFold;
        _searchSavedFold = null;
    }
}
```

---

## 8. 边界场景表

| # | 场景 | 数据特征 | 预期行为 |
|---|---|---|---|
| 1 | sectors 拉取失败（401 / 30002 / 网络错误） | `_sectors == null` | 列表降级扁平；状态栏提示"分组数据加载失败，已降级为扁平列表" |
| 2 | 项目存在但未建任何分组 | `_sectors.Count == 0` | 仅展示「未分组」一个组，包含所有图（蓝湖网页此情况也只显示「未分组」） |
| 3 | 全部图均归到 sectors | `assignedIds == allImageIds`（实测样本就是这种） | 各 sector 正常分组，"未分组 (0)" 始终展示在末尾 |
| 4 | 部分图归到 sectors，部分未归 | 混合 | 已归图按 sector 展示，未归图归入「未分组」 |
| 5 | sector 名为空串 | `name == ""` | 显示成 `(未命名 #{order})` |
| 6 | sector 内图 id 在 designs 中找不到 | sector.imageIds 含未知 id | 跳过该 id 并 LogWarning；其余正常 |
| 7 | 同名 sector（不同 id） | 极罕见 | `DesignGroup.key` 用 `sector.id`，杜绝同 key 冲突；标题行名字相同但内部独立 |
| 8 | 同一图被多个 sector 引用 | 实测样本未出现 | 取首个出现的 sector 归属（`multi_first`）；后续 sector 跳过 |
| 9 | sector 含 `parent_id != ""` | 嵌套子分组 | v1 仍按扁平按 `order` 排序展示，**层级丢失但不报错**；v2 修复 |
| 10 | 设计图列表为空 | `_designs.Count == 0` | 展示「未分组 (0)」一行，或全空 ScrollView |
| 11 | 单个 sector + 全图都归此 sector | 极简项目 | 一个 sector 组 + "未分组 (0)" 占位行 |
| 12 | 搜索关键词命中 0 行 | `_searchFilter` 极偏 | 所有 sector 组被隐藏；"未分组"组也隐藏；列表显示空白 |
| 13 | 搜索期间切换分组 | 实测 N/A | 折叠状态字典不受搜索期间操作污染（清空 + 搜索结束还原） |
| 14 | 切换不同项目 | `LoadDesignsFromUrl` | `_designs`/`_sectors`/`_groups`/`_foldStates` 全部清空；不持久化跨项目状态 |
| 15 | 列表数千张 / sectors 数百 | 性能 | Foldout 收起时不绘制组内行；`GroupingService.Build` 为 O(总图数 + sector 总成员数)，几千量级 < 10ms |
| 16 | sectors API 返回 200 但 `data.sectors` 为 null | 异常 | `GetProjectSectors` 返回空 List；走"未建过分组"分支（场景 #2） |

---

## 9. 兼容性与影响面

### 9.1 不动的链路

| 链路 | 不动的原因 |
|---|---|
| `BatchDownloadSlices` / `BatchBuild` | 读 `_selectedDesigns`（全局集合）+ `_designs[index]`，分组仅是视图层概念 |
| `BuildSingleDesign` / `DownloadSlicesForDesign` | 参数仍是单个 `DesignInfo`，与分组无关 |
| `LoadDesignDetail` / `DrawDetailPanel` | 完全独立于分组 |
| `LanhuSyncWindow` / `LanhuPrefabMigrator` | 不读取 sectors；不受影响 |
| 文件命名 / 切图下载路径 | 与分组无关 |
| 历史记录 / EditorPrefs 现有 keys | 0 修改、0 新增、0 迁移 |

### 9.2 唯一需要小心的链路

`DrawDesignListPanel` 顶部"全选 / 取消"按钮：

- "全选"仍是 `for i in 0.._designs.Count` 添加所有 index → 维持原语义（跨组全选）
- "取消"清空 `_selectedDesigns` → 维持原语义
- **不引入"只全选搜索可见"等模糊语义**，避免与组级"全选"按钮混淆

### 9.3 单元测试建议（可选）

`GroupingService.Build` 是纯函数，建议为以下用例补 EditMode 测试：

1. sectors == null → 返回 null
2. sectors 空数组 → 单一"未分组"组含全部图
3. 部分图归到 sectors（实测样本 1.5.0 ... 竞品 + 0 张未分组）
4. 部分图未归到任何 sector → 落入"未分组"
5. sector 内有未知 imageId → 跳过 + LogWarning
6. 多 sector 引用同图 → 取首个
7. `order` 字段降序排序正确性
8. "未分组"永远最末

> 若工程目前没有该插件的 EditMode 测试 asmdef，本次不强求新增；可作为后续 hardening 项。

---

## 10. 落地步骤建议

> 推荐分两个 commit 落地，便于回归。

### Step 1：数据层（不改 UI）

1. `LanhuDataModels.cs`：新增 `SectorInfo`、`DesignGroup`（暂不改 `DesignInfo`）
2. `LanhuApiClient.cs`：实现 `GetProjectSectors`
3. （可选）新增 `GroupingService.Build` 与若干 EditMode 单元测试
4. **此时窗口 UI 完全不变**：API 拿了 sectors 但暂未消费，旧行为完全保留

**验收点：**
- 现有功能 100% 回归通过
- 加载 Jigsolitaire 项目后，Console 出现 `[LanhuApiClient] GetProjectSectors OK: 6 sectors, total images=69`
- 加载用户自己工程，确认是否有 sectors 数据（如有则 OK，如无则会有 warning，按场景 #2 处理）

### Step 2：UI 层

1. `LanhuBrowserWindow.cs`：增加 `_sectors` / `_groups` / `_foldStates` / `_searchSavedFold` 字段
2. 改造 `LoadDesignsFromUrl`：在 `_designs = designs` 之后并发拉 sectors，组装 `_groups`
3. 替换 `DrawDesignListPanel` 主循环（含 fallback 扁平分支）
4. 处理搜索切换、组内全选/反选、组标题渲染

**验收点（手动测试 case）：**

| 用例 | 预期 |
|---|---|
| Jigsolitaire 项目加载 | 看到 1.5.0(8) / 1.4.0(7) / 1.3.0(14) / 1.2.0(3) / UI(36) / 竞品(1) / 未分组(0)，顺序与蓝湖网页一致 |
| Cookie 无效 / sectors 403 | 列表降级扁平；状态栏出现"分组数据加载失败，已降级为扁平列表" |
| 跨组勾选 + 批量生成 | 批量生成成功，与改造前等价 |
| 输入搜索关键词 "首页" | 所有命中项的组自动展开；清空后恢复原折叠状态 |
| 组内"全选"按钮 | `_selectedDesigns` 仅追加该组内的 index |
| 切换不同项目 | 旧折叠状态被清掉 |

### Step 3：文档同步

完成实施后，在 [`UserGuide.md`](UserGuide.md) 「设计图列表面板（左侧）」一节追加："设计图分组"小节，简要说明：

- 列表按蓝湖项目的"分组"sidebar 自动分组展示
- 顺序与蓝湖网页一致
- 提供折叠 / 组内全选 / 搜索时强制展开
- sectors 拉取失败时降级扁平，其他功能不受影响

---

## 11. v1 之后的可选扩展

| 扩展 | 触发条件 | 实现成本 |
|---|---|---|
| 嵌套 sector 树形展示 | 真实出现 `parent_id != ""` 的项目 | 把 `GroupingService.Build` 改成构建 `DesignGroup` 树；UI 递归绘制嵌套 Foldout |
| 持久化折叠状态 | 用户反馈"每次都得重新展开很烦" | 加 1 个 EditorPrefs key 存 `Dictionary<projectId+sectorId, bool>` JSON |
| 组级"批量下载 / 批量生成"按钮 | 用户反馈"全选反选不够直观" | 标题行加 2 个按钮，函数体复用 `BatchDownloadSlices` / `BatchBuild` |
| 组级颜色 / 图标 | 视觉强化 | 蓝湖未暴露此元数据，需要本地配置 |
| 用户自定义正则分组（按名称） | 命名混乱且未在蓝湖侧分组的项目 | 新增可选 strategy；保留 sectors 优先 |
| 跨项目"项目级分组" | 多项目导入场景 | `data.folder_name` 字段可用，但属于团队/文件夹维度 |

---

## 12. FAQ / 设计取舍

### Q1：为什么 v1 不做"按名称前导数字"fallback？

v1.0 版本曾设计 A 规则作为 fallback；但实测样本（Jigsolitaire）的设计图名（"收藏_展开书"、"标题"、"首页_美食"...）**完全没有数字前缀**，A 规则会把全部图归到"未分组"——比扁平体验更差。用户决策 `drop_A`：sectors 拉不到就老老实实扁平展示，不引入任何启发式。

### Q2：为什么折叠状态不持久化？

用户明确选了 `pers_none`。理由：

- 多数操作在同一次窗口会话内完成，重开窗口次数有限
- 设计图列表迭代很快，固化折叠状态可能掩盖新加的组
- 后续如果用户反馈需要，再加（[§11](#11-v1-之后的可选扩展)）

### Q3：sectors 接口为什么不需要 `team_id`？

抓包实测就是 `?project_id={pid}`，单参数。猜测：sector 是项目级实体，蓝湖后端只用 `project_id` 即可唯一定位；而 `/api/project/images` 需要 `team_id` 可能是历史/权限校验原因。**不深究**，按抓包结果照做。

### Q4：MCP 端 `lanhu_get_designs` 不返回 sectors，怎么办？

直接走 REST：

- `GetProjectSectors` 使用 `LanhuGet`（已有的直接 HTTP 通道）
- 不再尝试 MCP fallback（lanhu-mcp 源码确认它没有 sectors 工具）
- 不依赖任何 lanhu-mcp 升级；v1 完全自洽

### Q5：sector 内图的顺序怎么定？

按 `sector.imageIds` 数组的**原顺序**（这是蓝湖网页里用户拖拽 sector 内图的实际顺序）。不再按 `_designs` 数组下标重排。

### Q6：会不会和「同步窗口」/「Prefab Migrator」冲突？

不会。这两个工具都不读取 `SectorInfo` / `DesignGroup`，也不依赖 `LanhuBrowserWindow` 的列表 UI 状态。新增字段是只增不删，向后兼容。

### Q7：实测样本里"未分组 (0)" 是空的，文档里还要写"始终展示"吗？

要。理由：

- 与蓝湖网页 sidebar **完全对齐**（蓝湖也是 0 也显示）
- 让用户对"哪些图没有归属"有稳定的检查入口
- 当未来美术新加图但忘记归组时，"未分组"会立即显示数字 ≥ 1，作为提醒信号

### Q8：嵌套 sector 在 v1 怎么不报错？

v1 简单地把所有 sector（不论 parent_id）按 `order DESC` 排扁平展示。这意味着：

- 父 sector 和子 sector 会被并列展示（层级关系丢失）
- 子 sector 内图也能正常勾选 / 批量
- **没有功能损坏**，仅视觉层级丢失
- 文档 [§8 边界场景 #9] 已明确标注，避免被当成 bug 报回来

### Q9：为什么不在 `DesignInfo` 上加 `sectorId/sectorName/sectorOrder`？

[§3.1](#31-designinfo-扩展) 写了这个扩展但**默认不实现**：

- 这三个字段是冗余信息，真正归属在 `DesignGroup.designIndices`
- 不加可以让 v1 改动面更小
- 等后续详情面板要展示"图所属分组"等需求时再补

---

## 相关文档

- [DesignListGrouping_Research.md](DesignListGrouping_Research.md) — 需求调研、API 实测、决策依据
- [UserGuide.md](UserGuide.md) — 用户指南（待补"设计图分组"章节）
- [SyncSolutionDesign.md](SyncSolutionDesign.md) — 同步方案（独立，本次不动）
