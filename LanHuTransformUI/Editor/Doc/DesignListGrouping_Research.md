# 蓝湖设计图分组 — 需求与现状调研

> 版本：v1.1 讨论稿（基于真实 endpoint 实测；v1.0 因 API 假设错误已重写）
> 适用：`LanHuTransformUI` → `LanhuBrowserWindow` 设计图列表面板
> 关联模块：`LanhuBrowserWindow.cs` / `LanhuApiClient.cs` / `LanhuDataModels.cs`
> 关联设计文档：[DesignListGrouping_Design.md](DesignListGrouping_Design.md)

---

## 目录

1. [背景与痛点](#1-背景与痛点)
2. [用户决策结论](#2-用户决策结论)
3. [蓝湖侧数据现状（真实 API 实测）](#3-蓝湖侧数据现状真实-api-实测)
4. [本工程命名约定样本（仅参考）](#4-本工程命名约定样本仅参考)
5. [本次实施范围](#5-本次实施范围)
6. [待跟踪 / 未知项](#6-待跟踪--未知项)
7. [v1.0 调研错误复盘](#7-v10-调研错误复盘)

---

## 1. 背景与痛点

### 1.1 现状

`LanhuBrowserWindow` 左侧「设计图列表」目前为**单层扁平展示**：

- 数据来源：`LanhuApiClient.GetDesigns` → 蓝湖 `api/project/images?project_id=…` → `data.images[]`
- 结构：`DesignInfo { id, name, width, height, url, index }`
- 渲染：`DrawDesignListPanel`（`LanhuBrowserWindow.cs` line 565～625）
  - 每行：`[Toggle] [{index}] {name} ({width}x{height})`
  - 仅支持「名称模糊搜索 + 全选 / 取消」「批量下载 / 批量生成」

### 1.2 痛点

随着单个项目设计图数量增长（实测样本 69 张），扁平列表带来：

| 痛点 | 描述 |
|---|---|
| **列表过长** | 滚动找一个界面要翻很多屏 |
| **跨业务穿插** | 不同版本（1.5.0 / 1.4.0 ...）、不同分类（UI / 竞品）混在一起 |
| **批量勾选粒度太粗** | 只能逐个勾或全选，没法"先勾一个版本下的全部" |
| **无法对齐蓝湖网页视觉** | 蓝湖网页 sidebar 里美术拖出的"分组"在 Unity 端完全丢失 |

---

## 2. 用户决策结论

> 本节是 2026-05-13 与用户三轮 `AskQuestion` 后明确锁定的设计输入；
> 第三轮（v1.0 调研错误后追加）替换了第一/二轮关于 fallback 规则的决策，是当前权威。

| 决策项 | 选定方案 | 备注 |
|---|---|---|
| **唯一分组维度** | 蓝湖原生 sectors（`project_sectors` 接口） | v1 **不再做** A 规则（按名称前导数字）fallback |
| **拿不到 sectors 时怎么办** | **降级为扁平列表**（即现有行为），并在状态栏给出 warning | 不自动 fallback 到任何启发式分组 |
| **UI 形式** | Foldout 折叠列表（每组一个可展开/收起的标题行） | 不做 Tab、不做 Sticky Header |
| **分组级操作** | 仅「组内全选 / 反选」一个按钮 | 不在组级别提供"批量下载/批量生成"按钮（仍走全局按钮） |
| **多 sector 归属** | API 实测：每图最多归一个 sector（实测 8+7+14+3+36+1=69=总数）；保守起见代码仍按"多归属取首个"兼容写 | 即决策 `multi_first` 保留 |
| **嵌套子分组（`parent_id`）** | v1 **扁平展示**：所有 sector（不论 parent_id 是否为空）都按 `order DESC` 排成一级 | v2 再扩展为树形 |
| **"未分组"组的展现** | 始终显式展示（即便成员为 0），名称固定"未分组"，**永远在最后** | 与蓝湖网页 sidebar 一致 |
| **组间排序** | 按 `sector.order` **降序**（蓝湖网页 sidebar 完全一致） | "未分组"放最末 |
| **搜索行为** | 搜索期间**强制全部展开**并保持折叠状态备份；清空搜索后恢复原折叠状态 | 关键词仅作用于设计图名 |
| **持久化** | **均不持久化**：每次重开窗口默认全部展开 | 不写新的 EditorPrefs key |
| **文档形式** | 拆为两份：本调研文档 + 详细设计文档 | — |
| **本次范围** | **仅产出文档**，确认设计后再讨论实施时机 | 不在本轮提交代码 |

---

## 3. 蓝湖侧数据现状（真实 API 实测）

### 3.1 关键 endpoint —— `project_sectors`（**正确答案**）

> 来源：2026-05-13 用户在蓝湖网页 F12 抓包提供的真实请求/响应。

**请求：**

```
GET https://lanhuapp.com/api/project/project_sectors?project_id={pid}
Cookie: <蓝湖登录 cookie>
```

注意点：

- 只需 `project_id`，**不需要 `team_id`**（与 `/api/project/images` 不同，这点是本接口的特例）
- 蓝湖前端发请求时带 `request-from: web`、`real-path: /item/project/...` 等额外 header，未知是否强制要求；保险起见客户端按 `LanhuApiClient.CreateLanhuRequest` 的现有 header 集合走，必要时再补

**响应（结构化示例，来自真实抓包）：**

```json
{
  "code": "00000",
  "msg":  "success",
  "data": {
    "order_type": "",
    "sectors": [
      {
        "id":        "635e9edd-4560-4300-b1ec-f78de615b02a",
        "parent_id": "",
        "name":      "1.5.0",
        "order":     50000,
        "images":    [ "954bb43a-...", "469e1cbf-...", /* 共 8 个 */ ]
      },
      { "id": "...", "parent_id": "", "name": "1.4.0", "order": 40000, "images": [ /* 7 */ ] },
      { "id": "...", "parent_id": "", "name": "1.3.0", "order": 30000, "images": [ /* 14 */ ] },
      { "id": "...", "parent_id": "", "name": "1.2.0", "order": 20000, "images": [ /* 3 */ ] },
      { "id": "...", "parent_id": "", "name": "UI",    "order": 10000, "images": [ /* 36 */ ] },
      { "id": "...", "parent_id": "", "name": "竞品",  "order": 0,     "images": [ /* 1 */ ] }
    ]
  }
}
```

### 3.2 字段语义

| 字段 | 类型 | 语义 |
|---|---|---|
| `data.sectors` | `Sector[]` | 分组列表 |
| `sectors[i].id` | string (UUID) | 分组自身 ID |
| `sectors[i].parent_id` | string (UUID 或 `""`) | 父分组 ID；空串表示根级；**支持嵌套**但本项目未使用 |
| `sectors[i].name` | string | 分组显示名（如 "1.5.0" / "UI" / "竞品"） |
| `sectors[i].order` | int | **排序权重，降序**：实测 50000 → 40000 → 30000 → 20000 → 10000 → 0（与蓝湖网页 sidebar 顺序完全一致） |
| `sectors[i].images` | string[] | 该分组里的设计图 `id` 数组（与 `/api/project/images` 的 `images[i].id` 关联） |
| `data.order_type` | string | 含义未知，本次样本为 `""`，暂不使用 |

### 3.3 "未分组" 是前端伪造的虚拟组

- API 响应**只包含真实创建的 6 个 sectors**，并不包含"未分组"项
- 蓝湖网页 sidebar 里第 7 个"未分组 (0)"是前端逻辑：
  ```
  ungrouped = allImages.id 集合 − union(sectors[*].images)
  ```
- 本项目特殊：6 个 sectors 的 images 总和 = 8+7+14+3+36+1 = **69**，正好等于项目总图数，因此"未分组"为 0
- 客户端必须实现这个伪造逻辑（详见 [Design.md §5.4](DesignListGrouping_Design.md)）

### 3.4 关系基数

- 实测：**每图最多归 1 个 sector**（基数证据：sectors 内图数之和 = 总图数；若 N:M 则总和 > 总数）
- 但**不保证**所有项目都遵循这一规则；保险起见客户端按"多归属取首个"实现，与 [Design §5.3](DesignListGrouping_Design.md) 对齐

### 3.5 `images[i].group` 字段（与本次分组**无关**）

`/api/project/images` 响应里 `images[i].group: []` 字段，本次实测全为空数组，**含义不明**：

- 与 sidebar 分组（sectors）**毫无关系**：v1.0 调研把它当作分组的来源是错误判断
- 推测可能是：图片自身的"标签 tag"列表 / 已废弃字段 / 跨场景的视觉标注
- v1 实施层面：**完全忽略**该字段，不解析、不使用

---

## 4. 本工程命名约定样本（仅参考）

> 摘自 `Assets/LanHuUI/927/Prefabs/`（最近一次蓝湖同步导出的产物）。

```
101_loading
102_game
103_setting
104_NewbieReward_1
104_NewbieReward_2
105GeneralReward
105_GeneralReward
107_Recruitment
108_Daily Tasks
109_checkin
110_Record
111 WITHDRAW
111_Withdraw
112_WithdrawalSuccessful
113_StarterPack
```

**规律：** 3 位编号前缀 + 业务模块名。

**对本次分组实现的关系：**

- v1.0 曾推荐"按前导数字分组"（A 规则）作为 fallback，但 [§2 决策表](#2-用户决策结论) 第二轮已弃用此方案
- 本工程命名规律仍是好实践，但**v1 仅由蓝湖侧 sectors 驱动分组**，不解析图名
- 该工程在蓝湖里**实际是否分了 sectors** 未确认；如果分了 → 走 sectors，命名规律不参与；如果没分 → 降级扁平展示，命名规律也不参与

---

## 5. 本次实施范围

| 范围 | 说明 |
|---|---|
| **In** | 1. `LanhuApiClient` 新增 `GetProjectSectors(projectId)` 方法<br/>2. `DesignInfo` 增加 `sectorId` / `sectorName` / `sectorOrder` 字段<br/>3. 新增 `DesignGroup` 视图模型<br/>4. `LanhuBrowserWindow.DrawDesignListPanel` 改造为折叠树<br/>5. 组级「全选 / 反选」按钮<br/>6. 搜索期间强制全展开 + 还原<br/>7. sectors 拉取失败时降级扁平 + 状态栏提示 |
| **Out** | 1. 不做"按名称前导数字"等任何启发式 fallback（用户决策 `drop_A`）<br/>2. 不做组级独立的"批量下载 / 批量生成"按钮<br/>3. 不持久化折叠状态、不新增 EditorPrefs key<br/>4. 不解析 `images[i].group` 字段（与 sectors 无关）<br/>5. 不支持嵌套子分组（`parent_id != ""` 暂按扁平处理；v2 再做）<br/>6. 不改 `LanhuApiClient.GetSlices` / `GetSketchData` / `LanhuSyncWindow` / `LanhuPrefabMigrator` |

---

## 6. 待跟踪 / 未知项

| 序号 | 待跟踪事项 | 影响 | 跟踪方法 |
|---|---|---|---|
| 1 | MCP 路径下能否拿到 sectors | 影响是否需要 lanhu-mcp 上游 PR | 实测 lanhu-mcp 不提供 sectors 工具；v1 直接走 REST（`LanhuApiClient.LanhuGet`），绕过 MCP 这一支 |
| 2 | `parent_id != ""` 真实出现概率 | 影响 v2 树形排期 | 本次仅扁平兼容；后续如发现真实嵌套样本，开启 v2 |
| 3 | sectors 出现但**部分 sector 缺少 name**（异常数据） | 解析鲁棒性 | `name` 为空时显示成 `"(未命名 #{order})"`，不阻断 |
| 4 | 同名 sector（罕见） | 显示混淆 | `DesignGroup.key` 用 `sector.id` 而非 `name`，杜绝歧义 |
| 5 | sectors 接口需要的最小 header 集合 | 失败时排错 | 实施时观察 Console 中实际返回 code；遇到 401 / 30002 时按需追加 `request-from` / `real-path` header |
| 6 | `data.order_type` 字段含义 | 未来排序扩展 | 本次记录原值但不消费；如未来发现非空样本再研究 |

---

## 7. v1.0 调研错误复盘

> 留作本文档自身的"教训登记"，避免下次再犯。

| 错误 | 后果 | 修正 |
|---|---|---|
| 把 `images[i].group: []` 字段当成 sidebar 分组数据 | 推断"该项目未分组" → 全文设计建立在错误前提上 | [§3.5](#35-imagesigroup-字段与本次分组无关)：该字段与 sectors 无关，完全忽略 |
| 探测 36 个候选 API 路径全部失败，便下结论"独立分组 API 不存在" | 错过真实 endpoint（`/api/project/project_sectors`） | 永远以 F12 抓包为权威，候选猜路径仅作辅助 |
| 引入"按名称前导数字"作为 fallback | 对 Jigsolitaire 这种命名风格（"收藏_展开书"、"标题"、"首页_美食"…）完全失效，会把全部图归到"未分组"——比扁平体验更差 | v1 删除任何启发式 fallback；sectors 拉不到就保持扁平 |

---

## 相关文档

- [DesignListGrouping_Design.md](DesignListGrouping_Design.md) — 详细设计、数据模型、UI、伪代码、边界处理
- [UserGuide.md](UserGuide.md) — 用户使用指南（实施完成后需补一节"设计图分组"）
- [SyncSolutionDesign.md](SyncSolutionDesign.md) — 同步方案（不受本次改动影响）
