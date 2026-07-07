# 蓝湖 UI 浏览器 — 使用指南

> ⚠️ **TextColorSetter 已废弃**（2026-05-12 起）
>
> 历史上工具支持"使用 TextColorSetter 接管文本颜色 / 描边 / 渐变 / 阴影"的语义化（cN）路线，
> 涉及 `TextColorSetter` / `TextColorDef` / `ColorPalette` / `ColorIdResolver` / `ColorPaletteBootstrap` 等组件 / 资源 / 窗口选项均已移除。
>
> 现行文本同步路径只保留**直接组件**方式，按节点上实际挂的文本组件类型分发：
> - **挂 `UnityEngine.UI.Text`** → Legacy 路径
>   - 颜色：直接写 `Text.color`（按蓝湖 `layer.textColor` 同步）
>   - 描边：按当前选定的描边策略增删 `Outline`
>   - 渐变：按当前选定的渐变策略增删 `LegacyTextGradient`
>   - 阴影：不处理（蓝湖数据无 shadow 字段）
> - **挂 `TMPro.TextMeshProUGUI`** → TMP 路径
>   - 颜色：直接写 `tmp.color`
>   - 字号 / autoSizing：写 `tmp.fontSize` + `enableAutoSizing` + `fontSizeMin/Max`（与 Legacy 共用 `LanhuTextStyle` 公式）
>   - 描边：材质 `OUTLINE_ON keyword` + `_OutlineWidth`（SDF 归一化）+ `_OutlineColor`，写回走 `fontMaterial`（lazy instantiate，不污染共享字体材质）
>   - 渐变：`enableVertexGradient + colorGradient(c1,c1,c2,c2)` 两端简化（手改过的 4 角差异化会被回归为两端模式）
>   - 阴影：不处理
> - **同一 prefab 内 Text / TMP 节点可混合存在**，按节点级分发各走各的；同一节点同时挂 Text + TMP 时按 Text 路径走并 LogWarning
> - TMP 描边 SDF 系数：与浏览器窗口的「TMP 描边系数」共享 `EditorPrefs("LanhuBrowser_TmpOutlineFactor")`，默认 2.0
> - 参考 prefab 与目标 prefab 文本组件类型不一致（如参考 TMP、目标 Text）：顶部黄色 warning 提示，不阻塞；Effect Remove 在此情况下自动跳过该节点以避免误删
>
> 下文中所有提到"使用 TextColorSetter"开关、调色板分区、`ColorPalette.asset`、`TextColorDef.GetColor` 等内容仅作历史参考，**当前版本已无对应功能**。

## 目录

1. [功能概述](#功能概述)
2. [前置准备](#前置准备)
   - [环境要求](#环境要求)（含 Newtonsoft.Json 安装、Canvas 准备）
   - [安装蓝湖 MCP 服务](#安装蓝湖-mcp-服务)
3. [获取蓝湖 Cookie](#获取蓝湖-cookie)（含 Cookie 两处填写位置说明）
4. [获取蓝湖项目 URL](#获取蓝湖项目-url)
5. [启动蓝湖 MCP 服务](#启动蓝湖-mcp-服务)
6. [修改 MCP 端口](#修改-mcp-端口)
7. [窗口功能介绍](#窗口功能介绍)
8. [常见操作流程](#常见操作流程)
9. [蓝湖图层命名规范](#蓝湖图层命名规范)
10. [文件输出规则](#文件输出规则)
11. [常见问题](#常见问题)

---

## 功能概述

「蓝湖 UI 浏览器」是一个 Unity Editor 窗口工具，可以直接在 Unity 中浏览蓝湖设计稿、下载切图资源，并自动生成对应的 UGUI 节点树（Canvas 下的 GameObject 层级），包括：

- 图片节点（Image）
- 文本节点（Legacy Text 或 TextMeshPro），支持描边和渐变
- 蒙版节点（Mask）
- 容器节点（空 RectTransform）
- 形状节点（九宫格 Image）

## 前置准备

### 环境要求

| 项目 | 要求 |
|------|------|
| Unity 版本 | 2021.3 或更高 |
| 依赖包 | Newtonsoft.Json |
| 场景要求 | 自动创建（如果场景中已有 Canvas 则复用） |
| 网络 | 需要能访问 `lanhuapp.com` 和蓝湖 MCP 本地服务 |

#### 安装 Newtonsoft.Json

**Window → Package Manager** → 左上角 **+** → **Add package by name** → 输入：

```
com.unity.nuget.newtonsoft-json
```

点击 **Add** 等待安装完成。如果项目中已通过其他方式引入 Newtonsoft.Json（如 DLL 直接引用），可跳过此步。

#### 场景 Canvas（自动创建）

工具在生成前会自动检查场景，按需创建缺少的节点：

| 检查项 | 缺少时的自动处理 |
|-------|--------------|
| **Canvas** | 创建 Canvas（ScreenSpaceCamera 模式）+ CanvasScaler + GraphicRaycaster |
| **CanvasScaler** | 在已有 Canvas 上添加，`ScaleWithScreenSize` 模式，每次生成时 `referenceResolution` 自动同步为当前设计图的 board 尺寸 |
| **UICamera** | 创建正交 Camera，仅渲染 UI 层，depth=10，clearFlags=Depth |
| **EventSystem** | 创建 EventSystem + StandaloneInputModule |

所有自动创建的节点均注册到 Undo 栈，可通过 `Ctrl+Z` 撤销。

> 每次生成 UI 时，工具会将 CanvasScaler 的 `referenceResolution` 自动同步为当前设计图的 board 尺寸（如 PSD 的 1080×2338），确保所有坐标、尺寸、圆角等数据 1:1 还原，不会因 Canvas 分辨率不匹配而产生缩放或拉伸。

### 蓝湖 MCP 服务

本工具通过 **蓝湖 MCP（Model Context Protocol）** 本地服务获取设计稿数据。使用 command 模式时由 Cursor 自动管理，无需手动启动；使用 url 模式时需在本地手动运行，默认监听 `http://localhost:8100/mcp`。

> 仓库地址：[https://github.com/dsphper/lanhu-mcp](https://github.com/dsphper/lanhu-mcp)
> 详细文档请参阅仓库 [README](https://github.com/dsphper/lanhu-mcp#readme)、[AI 安装指南](https://github.com/dsphper/lanhu-mcp/blob/main/ai-install-guide.md) 和 [Cookie 获取教程](https://github.com/dsphper/lanhu-mcp/blob/main/GET-COOKIE-TUTORIAL.md)。

### 安装蓝湖 MCP 服务

#### 方式一：让 AI 帮你安装（推荐）

在 AI 助手中直接说：

```
帮我克隆并安装 https://github.com/dsphper/lanhu-mcp 项目
```

AI 会自动完成：克隆项目 → 安装依赖 → 引导获取 Cookie → 配置并启动服务。

#### 方式二：Docker 部署

前置要求：已安装 Docker 和 Docker Compose。

```bash
# 1. 克隆项目
git clone https://github.com/dsphper/lanhu-mcp.git
cd lanhu-mcp

# 2. 交互式配置环境（引导输入 Cookie，自动生成 .env 文件）
bash setup-env.sh        # Linux/Mac
# 或
setup-env.bat            # Windows

# 3. 启动服务
docker-compose up -d

# 查看日志
docker-compose logs -f

# 停止服务
docker-compose down
```

#### 方式三：源码运行

前置要求：Python 3.10+

```bash
# 1. 克隆项目
git clone https://github.com/dsphper/lanhu-mcp.git
cd lanhu-mcp

# 2. 一键安装（推荐，自动安装依赖 + 引导配置 Cookie）
bash easy-install.sh        # Linux/Mac
# 或
easy-install.bat            # Windows

# 3. 启动服务
python lanhu_mcp_server.py
```

如需手动安装依赖：

```bash
pip install -r requirements.txt
playwright install chromium
```

#### 配置 Cookie（源码运行时必需）

```bash
export LANHU_COOKIE="your_lanhu_cookie_here"
```

Cookie 的获取方法见下方「获取蓝湖 Cookie」章节。

#### 连接到 Cursor

**方式一：command 模式（推荐，Cursor 自动管理服务生命周期）**

在 `~/.cursor/mcp.json` 中配置：

```json
{
  "mcpServers": {
    "lanhu": {
      "command": "/path/to/lanhu-mcp/.venv/bin/python",
      "args": ["/path/to/lanhu-mcp/lanhu_mcp_server.py", "--stdio"]
    }
  }
}
```

此模式下 Cursor 启动时自动运行服务，无需手动启动。服务通过 `load_dotenv` 自动读取 `.env` 中的 Cookie。

**方式二：url 模式（手动管理服务）**

先手动启动 MCP 服务，然后在 `~/.cursor/mcp.json` 中配置：

```json
{
  "mcpServers": {
    "lanhu": {
      "url": "http://localhost:8000/mcp?role=Developer&name=YourName"
    }
  }
}
```

| URL 参数 | 说明 |
|---------|------|
| `role` | 用户角色（Developer / Frontend / Backend / Tester / Product 等） |
| `name` | 用户姓名（用于协作追踪和 @提醒，建议使用英文） |

#### 验证安装

服务启动后会看到：

```
Uvicorn running on http://0.0.0.0:8000
```

验证服务正常：

```bash
curl http://localhost:8000/health
```

## 获取蓝湖 Cookie

### 获取步骤

1. 在浏览器中打开 [https://lanhuapp.com](https://lanhuapp.com) 并登录
2. 按 **F12** 打开开发者工具
3. 切换到 **Network（网络）** 标签
4. 刷新页面
5. 点击任意一个请求（如 `team_projects`）
6. 在 **Request Headers（请求头）** 中找到 `Cookie` 字段
7. 复制整个 Cookie 值

> **安全提示**：Cookie 包含登录凭证，请勿分享或提交到版本控制。Cookie 通常有效期为数天到数周，过期后需要重新获取。
>
> Cookie 过期的典型表现：加载设计图列表为空，或 Console 中出现 401/403 错误日志。

### Cookie 填写位置说明

本工具有两个地方需要 Cookie，用途不同：

| 位置 | 用途 | 说明 |
|------|------|------|
| **蓝湖 MCP 服务**（环境变量 `LANHU_COOKIE`） | MCP 服务端代理蓝湖 API | 安装 MCP 服务时配置一次，MCP 服务启动后持续生效 |
| **Unity 窗口**（配置区 Cookie 字段） | 本工具直接调用蓝湖 REST API | 每次打开窗口自动读取上次保存的值，过期后需在窗口中更新 |

两处 Cookie 值相同（都是蓝湖登录 Cookie），但需要分别填写。如果只使用其中一种连接方式，另一处可留空。

## 获取蓝湖项目 URL

在蓝湖网页中打开目标项目后，从**浏览器地址栏**复制 URL：

**项目页 URL 格式**（推荐）：

```
https://lanhuapp.com/web/#/item/project/stage?tid=xxx&pid=xxx
```

**设计图详情页 URL 格式**（也支持）：

```
https://lanhuapp.com/web/#/item/project/detailDetach?tid=xxx&pid=xxx&project_id=xxx&image_id=xxx
```

如果粘贴的 URL 只包含 `tid`（团队 ID），窗口会弹出项目选择列表让你选择。

## 启动蓝湖 MCP 服务

每次使用本工具前，需确保蓝湖 MCP 服务正在运行。安装方法见上方「安装蓝湖 MCP 服务」。

如果使用 command 模式（`--stdio`），Cursor 会自动启动和管理服务，无需手动操作。

如果使用 url 模式，需手动启动。lanhu-mcp 通过环境变量 `SERVER_PORT` 控制监听端口（默认 8100）。

```bash
# 源码方式（默认端口 8100）
cd /path/to/lanhu-mcp
.venv/bin/python lanhu_mcp_server.py

# 源码方式（指定端口，如 8088）
cd /path/to/lanhu-mcp
SERVER_PORT=8088 .venv/bin/python lanhu_mcp_server.py

# Docker 方式
cd /path/to/lanhu-mcp
docker-compose up -d
```

启动成功后会看到：
```
Uvicorn running on http://0.0.0.0:<端口号>
```

如需修改端口，请参考 [修改 MCP 端口](#修改-mcp-端口)。

## 修改 MCP 端口

当默认端口 8100 与其他服务冲突时，可修改 MCP 端口。修改涉及三处联动：Unity 插件地址、Cursor MCP 配置、lanhu-mcp 服务进程，需要按以下步骤操作。

> 注意：如果使用 command 模式（`--stdio`），Cursor 直接通过标准输入输出通信，不涉及端口配置。以下操作仅适用于 url 模式。

### 操作步骤

#### 第一步：在 Unity 窗口中修改端口

1. 打开 **Tools → 蓝湖UI → 浏览器**
2. 展开「配置」折叠区
3. 在「MCP 端口」输入框中填入新端口号（如 `8088`）
4. 点击 **「确认并重启」** 按钮

点击后工具会自动完成：
- 更新窗口中的 MCP 地址（URL 中的端口部分替换为新值）
- 持久化保存到 EditorPrefs
- 修改 `~/.cursor/mcp.json` 中 `mcpServers.lanhu.url` 的端口
- 重置插件的 MCP 连接会话（下次操作时自动用新端口重连）

#### 第二步：重启 lanhu-mcp 服务

端口修改后，lanhu-mcp 服务端仍在旧端口运行，需要手动重启。

```bash
# 1. 查找并杀掉旧进程
lsof -iTCP:<旧端口> -sTCP:LISTEN -P -n
# 记下 PID，然后
kill <PID>

# 2. 以新端口启动
cd /path/to/lanhu-mcp
SERVER_PORT=<新端口> .venv/bin/python lanhu_mcp_server.py

# 3. 确认启动成功
lsof -iTCP:<新端口> -sTCP:LISTEN -P -n
```

**实际示例（端口从 8000 改为 8088）：**

```bash
# 查找旧进程
lsof -iTCP:8000 -sTCP:LISTEN -P -n
# 输出示例：Python 56615 chen 8u IPv4 ... TCP *:8000 (LISTEN)

# 杀掉旧进程
kill 56615

# 以新端口启动
cd /Users/chen/Desktop/Dev/lanhu-mcp
SERVER_PORT=8088 .venv/bin/python lanhu_mcp_server.py

# 验证
lsof -iTCP:8088 -sTCP:LISTEN -P -n
# 输出示例：Python 86363 chen 8u IPv4 ... TCP *:8088 (LISTEN)
```

#### 第三步：刷新 Cursor MCP 连接

第一步已自动修改了 `~/.cursor/mcp.json`，但 Cursor 不一定会实时感知配置变更。需要手动刷新：

1. 在 Cursor 中按 `Cmd + Shift + P`（macOS）或 `Ctrl + Shift + P`（Windows）
2. 输入并执行 **"Developer: Reload Window"**
3. 等待窗口重载完成，Cursor 会重新读取 `mcp.json` 并连接到新端口

### AI 辅助执行指南

如果你正在通过 AI 助手（如 Cursor Agent）执行端口修改，以下是 AI 应执行的操作序列：

```
1. 查找旧 lanhu-mcp 进程：
   lsof -iTCP:<旧端口> -sTCP:LISTEN -P -n

2. 杀掉旧进程（用上一步输出的 PID）：
   kill <PID>

3. 找到 lanhu-mcp 安装目录和虚拟环境：
   - 查看进程的工作目录：lsof -p <PID> | grep cwd
   - 虚拟环境通常在 .venv/bin/python

4. 以新端口启动：
   cd <lanhu-mcp目录>
   SERVER_PORT=<新端口> .venv/bin/python lanhu_mcp_server.py

5. 确认启动成功（看到 "Uvicorn running on http://0.0.0.0:<新端口>"）

6. 提示用户在 Cursor 中执行 "Developer: Reload Window" 刷新 MCP 连接
```

> **注意**：`~/.cursor/mcp.json` 已由 Unity 插件自动更新，AI 不需要手动编辑该文件。

### 端口配置对照表

| 配置位置 | 文件/设置 | 更新方式 |
|---------|----------|---------|
| Unity 插件 | `EditorPrefs` 中的 `LanhuBrowser_McpUrl` 和 `LanhuBrowser_McpPort` | 窗口中点击「确认并重启」自动更新 |
| Cursor MCP | `~/.cursor/mcp.json` → `mcpServers.lanhu.url` | 窗口中点击「确认并重启」自动更新 |
| lanhu-mcp 服务 | 启动时的环境变量 `SERVER_PORT` | 需手动杀进程并以新端口重启 |

## 窗口功能介绍

通过菜单 **Tools → 蓝湖UI → 浏览器** 打开窗口。同一菜单组下还有：
- **Tools → 蓝湖UI → 同步**：将蓝湖侧的最新设计差异增量同步到已生成的 Prefab
- **Tools → 蓝湖UI → 打开调色板资产**：定位 `Resources/ColorPalette.asset`
- **Tools → 蓝湖UI → 重置调色板为默认值**：用内置默认 15 色覆盖调色板

### 配置区域

| 配置项 | 说明 |
|--------|------|
| **Cookie** | 蓝湖登录 Cookie（密码输入框，不可见） |
| **MCP 地址** | 本地 MCP 服务地址，默认 `http://localhost:8000/mcp`，支持直接编辑完整 URL |
| **MCP 端口** | 快捷修改端口号。修改后需点击「确认并重启」按钮，详见 [修改 MCP 端口](#修改-mcp-端口) |
| **资源输出路径** | 切图和资源的保存根目录，默认 `Assets/LanHuUI` |
| **文本组件** | 选择文本渲染方式：`Legacy Text`（默认）或 `TextMeshPro`。切换后对应的字体选择器和文本效果设置会自动变化 |
| **默认字体** | Legacy Text 模式下使用的字体（`Font`），为空则使用系统默认字体 |
| **TMP 字体** | TextMeshPro 模式下使用的字体资源（`TMP_FontAsset`），为空则使用 TMP 默认字体。仅当选择 TextMeshPro 模式时显示 |
| **TMP 描边系数** | TextMeshPro 模式下，蓝湖像素描边转换为 TMP SDF 归一化值的系数（0.5~5，默认 2）。调整后自动存档。仅当选择 TextMeshPro 模式时显示 |
| **默认字号** | 当蓝湖数据中字号异常（为 0 或负数）时使用的回退字号，默认 24 |
| **导入切图 (Image)** | 是否生成图片节点 |
| **导入文本 (Text)** | 是否生成文本节点 |
| **强制重新下载图片** | 默认关闭。开启后下载切图 / 图片填充时无视本地是否已存在，全部重新下载并覆盖；关闭时本地已有同名文件则跳过该次下载（`_com` 公共资源始终重新拉取）。如果多个资源会写入同一路径，工具会先打开资源预览窗口并等待选择，不会直接盲目覆盖 |
| **使用 TextColorSetter** | 默认开启，详见下方「文本同步方式」。控制 Legacy Text 节点的颜色 / 描边 / 渐变 / 阴影是否由 `TextColorSetter` 统一接管；与「蓝湖 UI 同步」窗口共用同一份配置 |
| **文件名拼接设计图名** | 非通用资源（不含 `_com`）的文件名是否拼接设计图名。开启时为 `{节点名}_{设计图名}.{格式}`，关闭时为 `{节点名}.{格式}`。默认开启 |
| **保存为 Prefab** | 生成完成后是否自动保存为 Prefab |
| **Prefab 路径** | Prefab 保存目录（仅开启保存时显示） |

### 文本同步方式（TextColorSetter 开关）

工具提供两套互斥的文本同步路径，由「使用 TextColorSetter」开关控制（仅 Legacy Text 模式有效，TMP 模式始终走 TMPTextNodeCreator 内部逻辑）：

| 模式 | 写入对象 | 颜色语义化 | 描边 / 渐变实现 | Shadow |
|------|---------|------------|-----------------|--------|
| **ON（默认）TextColorSetter** | 给文本节点统一挂 `TextColorSetter`（Runtime 组件），由它在 Awake / Inspector「刷新预览」时按 `cN` 解析出最终色值并重建 Outline / LegacyTextGradient / Shadow | 是，按蓝湖变量名末尾 `cN` 绑定到 `ColorPalette` 调色板 | TextColorSetter 内部按 `outlineWidth` 切片成最多两个 Outline，渐变由 LegacyTextGradient 重建 | 由 TextColorSetter 的 `enableShadow` 控制 |
| **OFF（旧版）直接组件** | 直接写 `Text.color`，按下方所选策略增删 `Outline` / `LegacyTextGradient`；同步阶段 Apply 时还会清理 prefab 上残留的 `TextColorSetter` 以避免运行期 Awake 重建覆盖结果 | 否，全部走 RGB 直填 | 由所选「描边方式」/「渐变方式」策略实现（如多重 Outline） | 不处理（蓝湖数据无 shadow 字段） |

> 开关在「蓝湖 UI 浏览器」和「蓝湖 UI 同步」两个窗口共用一份 EditorPrefs 配置（`LanhuBrowser_UseTextColorSetter`）。在同步窗口切换该开关后，旧的比对结果会自动作废，需要重新点「拉取并比对」。

> 关闭 TextColorSetter 后，浏览器窗口里的「文本效果设置」折叠区会显示出来，必须挑选好描边 / 渐变策略；同步窗口也会显示对应下拉。

### 文本效果设置

> 仅在「使用 TextColorSetter」关闭时显示。

#### Legacy Text 模式

选择 Legacy Text 时显示「文本效果设置」折叠区域，包含两个策略选择器：

| 设置项 | 说明 |
|--------|------|
| **描边方式** | 文本描边策略下拉列表，默认「多重 Outline」 |
| **渐变方式** | 文本渐变策略下拉列表，默认「LegacyTextGradient」 |

**多重 Outline 参数**（选中时展开）：

- **最大 Outline 层数**：叠加的 Outline 组件最大数量（1~5，默认 2）
- **第 N 层最大宽度**：每层 Outline 的 `effectDistance` 上限（0.5~5）
  - 默认第 1 层上限 = 1，第 2 层上限 = 2
- **最大可覆盖描边宽度**：所有层上限之和（只读显示）

#### TextMeshPro 模式

选择 TextMeshPro 时，「文本效果设置」折叠区域隐藏（TMP 描边和渐变由 TMPTextNodeCreator 内部自动处理）。相关配置项显示在主配置区域中：

| 设置项 | 说明 |
|--------|------|
| **TMP 字体** | `TMP_FontAsset` 字体资源，为空则使用 TMP 默认字体 |
| **TMP 描边系数** | 蓝湖像素描边值转 TMP SDF 归一化值的乘数（范围 0.5~5，默认 2）。调整后自动保存到 EditorPrefs |

描边系数说明：蓝湖描边为像素值，TMP 描边为 SDF 归一化值（0 = 无描边，0.5 = 最大描边）。换算公式为 `borderWidth / fontSize × 系数`，结果 clamp 到 0~0.5。

#### TextMeshPro 前置要求

使用 TMP 模式前需满足以下条件，否则「生成 UI 预设」和「批量生成」按钮将被禁用：

| 条件 | 检查方式 | 不满足时提示 |
|------|---------|------------|
| TMP 包已安装 | 项目中存在 `com.unity.textmeshpro` 包（自动定义 `HAS_TMP` 宏） | 警告提示安装 TMP |
| TMP 基础资源已导入 | `TMP_Settings.instance` 和 `TMP_Settings.defaultFontAsset` 非 null | 警告提示导入 TMP Essential Resources |

### 项目 URL 输入

粘贴蓝湖项目 URL 后点击「加载」。支持的 URL 格式：

- 项目 URL：`https://lanhuapp.com/web/#/item/project/stage?tid=xxx&pid=xxx`
- 团队 URL（仅 tid）：`https://lanhuapp.com/web/#/item/project/stage?tid=xxx`
  - 此时会弹出项目选择列表

### 设计图列表面板（左侧）

- **搜索过滤**：按名称模糊搜索
- **全选 / 取消**：批量勾选
- **预览资源**：分析当前勾选设计图的图片资源、目标路径、已有文件和覆盖冲突，不执行下载
- **批量下载**：下载选中设计图的导出切图和图片填充资源到输出目录
- **批量生成**：下载资源 + 在场景中生成 UI 节点树
- 点击设计图名称可在右侧查看详情

### 详情面板（右侧）

- 显示设计图尺寸、切图列表、图层树
- **预览资源**：分析当前设计图的图片资源、目标路径、已有文件和覆盖冲突，不执行下载
- **下载资源**：下载当前设计图的图片资源
- **生成 UI 预设**：下载资源后在场景中创建 UI 节点树

### 状态栏

底部显示当前操作状态和 MCP 连接状态。

## 常见操作流程

### 流程一：批量生成 UI

1. 打开窗口，填写 Cookie 和 MCP 地址
2. 粘贴项目 URL，点击「加载」
3. 在设计图列表中勾选需要的设计图
4. 点击「批量生成」
5. 等待进度条完成，场景中会自动创建对应的 UI 节点树

### 流程二：仅下载图片资源

1. 加载项目后，勾选设计图
2. 点击「批量下载」
3. 导出切图和图片填充资源会保存到 `资源输出路径/项目名/设计图名/UI/` 或 `Common/UI/` 目录

### 流程三：使用蒙版

1. 在蓝湖中将需要做蒙版的图层名称中包含 `_mask`（不区分大小写）
2. 生成时会自动创建 Mask 节点，并在最后添加一个空 Image 占位子节点
3. 在 Unity 中将实际纹理拖入占位 Image 的 Sprite 字段即可

### 流程四：使用九宫格

1. 在蓝湖中按以下规则命名图层（标签不区分大小写，使用包含匹配）：

```
按钮背景_9s
├── 按钮背景_9s_src              ← 切图资源来源，需标记切图导出
├── 按钮背景_9s_ref_55_35_40_45  ← 尺寸/颜色参考 + 九宫格 border（上55 下35 左40 右45）
└── ...                           ← 其他子节点会被忽略

通用九宫格示例（切图源带 _com，存到 Common 目录）：
按钮背景_9s
├── 按钮背景_com_9s_src          ← 同时含 _com 和 _9s_src，通用切图源
├── 按钮背景_9s_ref_20_20_20_20
```

2. `_9s_src` 节点需要在蓝湖中标记为"导出切图"
3. `_9s_ref` 节点名称后追加 `_{上}_{下}_{左}_{右}` 指定九宫格四边像素值（纹理像素，不做缩放）
4. 生成时会自动：
   - 使用 `_9s_ref` 的位置、大小、颜色创建 Image 节点
   - 加载 `_9s_src` 的切图作为 Sprite
   - 从 `_9s_ref` 名称后缀解析 `spriteBorder`（如 `_9s_ref_55_35_40_45` → 上55 下35 左40 右45）
   - Image 类型设为 `Sliced`
5. 如果找不到 `_9s_src` 或 `_9s_ref` 子节点，会降级为普通 Image 并在 Console 报错
6. 如果 `_9s_ref` 名称中没有有效的 border 值，Console 会报错提示

### 流程五：蒙版 + 九宫格

当蒙版需要使用九宫格拉伸时，在节点名称中同时包含 `_mask` 和 `_9s`（顺序不限）：

```
card_mask_9s                         ← 或 card_9s_mask，顺序不限
├── card_9s_src                      ← 切图源，需标记切图导出
├── card_9s_ref_30_30_30_30          ← 参考节点 + border（上30 下30 左30 右30）
└── 被蒙版裁剪的内容子节点...        ← 正常递归创建，受 Mask 裁剪
```

- `_9s_src` 和 `_9s_ref` 子节点不会被创建为 UI 节点（自动跳过）
- Image 类型为 `Sliced`，同时添加 `Mask` 组件裁剪子节点
- 位置/大小取自 `_9s_ref`，颜色取自 `_9s_ref` 的 fillColor
- 末尾同样追加全拉伸占位 Image
- 如果缺少 `_9s_src` 或 `_9s_ref`，降级为普通蒙版（Simple）

## 蓝湖图层命名规范

通过图层名称中包含的**标签**控制 Unity 中的节点类型（标签不区分大小写，使用「包含」匹配，多个标签可自由组合）：

| 标签 | 功能 | 说明 |
|------|------|------|
| `_mask` | 蒙版节点 | 创建 Image + Mask，子节点被裁剪，末尾追加空 Image 占位。可与 `_9s` 组合 |
| `_9s` | 九宫格节点 | 容器节点，需包含 `_9s_src` 和 `_9s_ref` 子节点，**不允许同时带 `_com`** |
| `_9s_src` | 九宫格切图源 | 需标记切图导出 |
| `_9s_ref` | 九宫格参考 | 提供位置/大小/颜色，名称后追加 `_{上}_{下}_{左}_{右}` 指定 spriteBorder |
| `_com` | 通用资源 | 资源存放到 Common 目录，多界面共享。可与 `_9s_src` 等组合，如 `btn_bg_com_9s_src` |
| （无特殊标签） | 普通节点 | 按类型自动匹配为 Text / Image / 容器 |

## 文件输出规则

### 目录结构

```
{资源输出路径}/
  └── {项目名}/                  ← 蓝湖 API 返回的可读项目名（如"925_CryptoPour"），非 UUID
      ├── Common/UI/             ← 通用资源（名称含 _com 的资源）
      │   ├── icon_coin_com.png
      │   └── btn_bg_com_9s_src.png
      ├── {设计图名}/UI/
      │   ├── 切图名1_设计图名.png
      │   └── ...
      └── {设计图名2}/UI/
          └── ...
```

> 项目名从蓝湖 API `data.name` 字段获取。如果获取失败则回退使用 `pid`（UUID）。

### 文件命名

| 类型 | 目录 | 文件名 | 示例 |
|------|------|--------|------|
| 普通资源（拼接开启） | `{项目名}/{设计图名}/UI/` | `{节点名}_{设计图名}.{格式}` | `icon_shop_商店.png` |
| 普通资源（拼接关闭） | `{项目名}/{设计图名}/UI/` | `{节点名}.{格式}` | `icon_shop.png` |
| 通用资源（含 `_com`） | `{项目名}/Common/UI/` | `{节点名}.{格式}`（无设计图名） | `icon_coin_com.png` |

- 「文件名拼接设计图名」开关控制普通资源是否在文件名中追加设计图名，默认开启。通用资源（含 `_com`）始终不拼接
- 关闭拼接后，不同设计图中同名节点的文件因目录不同（按设计图名分目录）不会互相覆盖
- 特殊字符会被替换为下划线
- 默认行为：通用资源每次下载覆盖更新，普通资源已存在则跳过
- 开启「强制重新下载图片」开关后，所有资源（含普通资源）都无视本地缓存全部重新下载并覆盖。蓝湖侧切图被替换但文件名未变时使用此开关一键强刷

### 资源预览与覆盖冲突

点击「预览资源」会打开独立资源预览窗口。工具会先收集选中设计图里的导出切图和图片填充资源，并按最终落盘路径分组展示。窗口中会显示蓝湖远端图片缩略图、本地已有图片、设计图名、图层名、图层路径、资源类型、尺寸、是否为 `_com` 公共资源，以及本地是否已有同名文件。

预览窗口中的远端图片只下载到内存，不写入 `Assets/`，关闭窗口后会释放临时纹理。只有点击「按当前选择下载 / 生成」后，资源才会写入最终输出目录。

当多个资源会写入同一个 `Assets/...` 路径时，预览窗口会标记为「冲突」。冲突组默认选择旧流程中最后会写入的那个资源；如果这不是你想要的结果，可以手动切换选择。执行下载或生成时，只会把被选中的源图写入该路径，同组其他图层仍会引用这个路径，避免生成出来的 UI 缺 Sprite。

以下情况最容易出现冲突：

- 多张设计图使用同名 `_com` 公共资源，都会写入 `{项目名}/Common/UI/`
- `首页_1`、`首页_2` 这类设计图变体会共用 `首页/UI/`
- 同一设计图内多个导出图层同名
- `_9s_src`、`_com` 标签在落地文件名中会被去掉，导致看似不同的图层最终同名

## 相关文档

- [节点匹配规范](NodeMatchingSpec.md) — 各创建器的完整匹配条件、处理规则和子节点递归逻辑
- [开发者扩展指南](DeveloperGuide.md) — 架构、JSON 数据结构和扩展方法

## 常见问题

### Q: 导入后 Unity 报编译错误 `The type or namespace name 'Newtonsoft' could not be found`

项目缺少 Newtonsoft.Json。安装方法：

**Window → Package Manager** → **+** → **Add package by name** → 输入 `com.unity.nuget.newtonsoft-json` → **Add**。

### Q: MCP 连接失败 / 状态显示「MCP: 未连接」

1. 确认蓝湖 MCP 本地服务已启动，终端中能看到 `Uvicorn running on http://0.0.0.0:<端口号>`
2. 检查窗口中的 MCP 地址与实际端口是否一致（如果修改过端口，参考 [修改 MCP 端口](#修改-mcp-端口)）
3. 在终端中运行 `curl http://localhost:<端口号>/health` 验证服务响应
4. 如果端口刚修改过，确认已完成三步操作：Unity 窗口确认、lanhu-mcp 重启、Cursor Reload Window

### Q: 加载设计图列表为空

1. **Cookie 过期** — Cookie 过期的典型表现：列表返回空，Console 中可能出现 `401` / `403` / `"unauthorized"` 相关日志。重新在浏览器中获取 Cookie 并粘贴到窗口中
2. 检查 URL 格式是否正确 — 需要包含 `tid` 和 `pid` 参数
3. 确认蓝湖账号对该项目有访问权限

### Q: 生成的文本没有描边 / 渐变

**Legacy Text 模式：**

1. 确认蓝湖设计稿中文字确实设置了描边或渐变
2. 检查窗口「文本效果设置」中策略是否正确选择
3. 查看 Unity Console 中 `[LanhuApiClient] ParseBorderInfo` 或 `ParseGradientInfo` 的日志，检查解析结果是否 `hasBorder=true` / `hasGradient=true`

**TextMeshPro 模式：**

1. 确认已导入 TMP Essential Resources（否则字体材质为 null，描边会被跳过并输出警告日志）
2. 检查 Console 中 `[LanhuBuilder] TMP Outline:` 日志，确认 `normalized` 值是否合理
3. 如果描边太细或太粗，在窗口中调整「TMP 描边系数」滑块
4. 渐变效果通过 `[LanhuBuilder] TMP Gradient:` 日志确认

### Q: 场景中没有生成任何节点

1. 工具会自动创建 Canvas（如果场景中没有），检查 Console 是否有 `[LanhuBuilder] 场景中未找到 Canvas，已自动创建` 日志
2. 检查设计稿尺寸是否有效（width/height > 0）
3. 确认设计图数据已正确加载（Console 中有 `Built X nodes` 日志）

### Q: 切图显示为白色方块

资源可能未正确导入为 Sprite：

1. 检查 `LanhuSpritePostprocessor` 是否生效 — 在 Project 中选中图片资源，Inspector 中 Texture Type 应为 `Sprite (2D and UI)`
2. 如未生效，手动将 Texture Type 改为 Sprite 并 Apply

### Q: 九宫格节点没有正确生成 / 降级为普通 Image

检查以下命名规范是否满足（Console 中搜索 `[LanhuBuilder] ShapeNodeCreator` 查看详细日志）：

1. 父节点名称必须含 `_9s`（不区分大小写）
2. 子节点中必须有含 `_9s_src` 的节点（提供切图资源）
3. 子节点中必须有含 `_9s_ref` 的节点（提供位置、大小和颜色）
4. `_9s_src` 节点必须在蓝湖中标记为「导出切图」

### Q: 九宫格的 spriteBorder 不正确

1. 检查 `_9s_ref` 节点名称是否包含 border 后缀，格式为 `_9s_ref_{上}_{下}_{左}_{右}`，例如 `btn_bg_9s_ref_55_35_40_45`
2. 4 个数字为最终纹理像素值（不做缩放），确保数值与实际纹理尺寸匹配
3. 查看 Console 日志中 `border=(x,x,x,x)` 是否为预期值
4. 如果名称中没有 border 值，Console 会输出 Error 提示

### Q: 同一名称的切图被覆盖

默认开启「文件名拼接设计图名」时，普通切图命名格式为 `{节点名}_{设计图名}.{格式}`，不同设计图的同名普通节点通常不会冲突。仍需注意三类例外：`_com` 公共资源共用 `Common/UI/`、设计图名末尾 `_数字` 变体会共用同一目录、同一设计图内多个导出图层同名。

下载或生成前可以点击「预览资源」查看所有目标路径和图片缩略图；如果多个资源会写入同一路径，工具会在「批量下载 / 批量生成 / 下载资源 / 生成 UI 预设」执行前打开冲突预览窗口，让你手动选择最终使用哪个源图。

### Q: 蓝湖切图改了但本地没更新

默认行为下，普通资源会按 `File.Exists` 跳过已下载的同名文件，只有 `_com` 公共资源每次都会重新拉取。如果美术在蓝湖侧替换了切图但文件名没变，本地拿到的仍是老图。

解决方法：先点击「预览资源」确认目标路径、图片缩略图和冲突情况；确认无误后，在「导入选项」中勾选 **强制重新下载图片**，再次点「下载资源」/「批量下载」/「批量生成」。如果存在覆盖冲突，请在预览窗口里先选择正确源图再继续执行。完成后建议关掉开关，避免后续日常操作每次都重拉浪费带宽。

### Q: 同步窗口 Apply 后 Outline / 渐变又被运行时清掉了

如果 prefab 是用 TextColorSetter 模式生成的，但你在同步窗口里把开关关到了"OFF（旧版直接组件）"，则 Apply 后会自动清理掉文本节点上残留的 `TextColorSetter`，避免它在运行期 Awake 阶段调用 `Apply()` 销毁刚同步好的 Outline / LegacyTextGradient。Console 中会有 `[LanhuSync] 已清理 TextColorSetter（legacy 模式）：...` 的日志确认。

如果运行时仍出现"特效消失"，请确认：
1. Apply 报告里是否包含上述清理日志（即开关确实生效）
2. prefab 里没有手动外挂的 `TextColorSetter`（清理只覆盖蓝湖匹配命中的文本节点）
