# LanHuTransformUI — 蓝湖设计稿转 Unity UGUI 工具

将蓝湖设计稿自动转换为 Unity UGUI 节点树的 Editor 工具。通过蓝湖 MCP 服务获取设计数据，在 Unity 中一键浏览、下载切图、生成完整的 UI 层级结构。

## 功能简介

- 在 Unity Editor 窗口中直接浏览蓝湖项目和设计图列表
- 批量下载设计图切图资源到指定目录
- 自动生成 UGUI 节点树（Canvas → GameObject 层级），包含位置、大小、颜色等属性映射
- 支持保存为 Prefab

## 已支持功能

### 节点类型

| 节点类型 | 说明 |
|---------|------|
| **文本节点 (Text/TMP)** | 自动映射文本内容、字号、颜色、对齐方式，支持自适应字号。可选 Legacy Text 或 TextMeshPro 模式 |
| **图片节点 (Image)** | 加载切图 Sprite，自动设置纹理导入为 Sprite 类型 |
| **蒙版节点 (Mask)** | `_mask` 标签图层自动创建 Image + Mask，末尾追加占位 Image 子节点。可与 `_9s` 组合实现蒙版九宫格 |
| **九宫格节点 (Sliced)** | `_9s` 标签图层，从 `_9s_src` 取切图、`_9s_ref` 取位置/大小/颜色，spriteBorder 从 `_9s_ref` 名称后缀解析（`_上_下_左_右`） |
| **蒙版九宫格 (Mask+Sliced)** | 同时含 `_mask` + `_9s`（顺序不限），Sliced Image + Mask，子节点被九宫格蒙版裁剪 |
| **容器节点** | 无特殊资源的图层作为纯 RectTransform 容器 |

### 文本效果

**Legacy Text 模式**（通过策略接口扩展）：

| 效果 | 策略 | 说明 |
|------|------|------|
| **描边** | MultiOutlineStrokeStrategy | 多层 Outline 叠加，可配置层数和每层宽度上限 |
| **渐变** | LegacyTextGradientStrategy | 基于 LegacyTextGradient 组件的顶点色渐变 |

描边和渐变均通过策略接口 (`ITextStrokeStrategy` / `ITextGradientStrategy`) 实现，支持自定义扩展，无需注册，放入 Editor 程序集自动发现。

**TextMeshPro 模式**（TMP 内置能力，不走策略接口）：

| 效果 | 实现 | 说明 |
|------|------|------|
| **描边** | SDF Outline（material 属性） | 通过 `_OutlineWidth` / `_OutlineColor` shader 属性实现，描边系数可在窗口中调节 |
| **渐变** | VertexGradient | TMP 内置顶点色渐变，直接映射蓝湖渐变起止颜色 |

### 蓝湖数据解析

| 数据 | 说明 |
|------|------|
| 图层类型 | textLayer、shapeLayer 等自动识别 |
| 填充颜色 | 纯色填充、图片填充 |
| 描边 | 支持 `frameFX`、`borders`、`style.borders` 三种来源格式 |
| 渐变 | 支持 `fillType==1` 和 `type=="gradient"` 两种格式 |
| 圆角 | 支持顶层 `radius` 和 `paths[0].radius` 两种路径 |
| 切图 | hasExportImage 标记 + 切图列表下载 |

### 资源管理

| 功能 | 说明 |
|------|------|
| 批量下载 | 选中多个设计图，一键下载导出切图和图片填充资源 |
| 批量生成 | 下载资源 + 生成 UI 节点树 |
| 资源预览 | 下载 / 生成前在独立窗口预览选中设计图的图片、目标路径和覆盖冲突，可手动选择同一路径最终使用的源图 |
| 文件命名 | 默认 `{节点名}_{设计图名}.{格式}`，可通过「文件名拼接设计图名」开关关闭拼接（改为 `{节点名}.{格式}`） |
| 纹理自动处理 | `LanhuSpritePostprocessor` 自动将导入纹理设为 Sprite 类型 |

### 图层命名规范

通过蓝湖中的图层名称后缀控制 Unity 节点类型（不区分大小写）：

| 后缀 | 匹配的节点类型 |
|------|--------------|
| `_mask` | 蒙版节点 — Image + Mask + 占位子 Image |
| `_9s` | 九宫格节点 — Image (Sliced) |
| `_9s_src` | 九宫格切图源（由 `_9s` 父级读取，需标记切图导出） |
| `_9s_ref` | 九宫格参考（由 `_9s` 父级读取，提供位置/大小/颜色 + 名称后缀 `_{上}_{下}_{左}_{右}` 指定 spriteBorder） |
| （无后缀） | 按类型自动匹配 Text / Image / 容器 |

## 目录结构

```
Assets/LanHuTransformUI/
├── README.md                             # 本文件
├── Editor/
│   ├── Editor.LanHuTransformUI.asmdef    # Editor 程序集
│   ├── LanhuBrowserWindow.cs             # 编辑器窗口（入口 Tools → 蓝湖UI → 浏览器）
│   ├── LanhuApiClient.cs                 # 蓝湖 MCP/REST 数据获取与 JSON 解析
│   ├── LanhuDataModels.cs                # 数据模型（SketchData / SketchLayer 等）
│   ├── LanhuUIPrefabBuilder.cs           # UI 节点树构建调度
│   ├── LanhuSpritePostprocessor.cs       # 纹理导入自动处理
│   ├── Doc/
│   │   ├── UserGuide.md                  # 使用指南
│   │   ├── DeveloperGuide.md             # 开发者扩展指南
│   │   └── NodeMatchingSpec.md           # 节点匹配规范
│   └── NodeCreators/
│       ├── NodeCreatorBase.cs            # 节点创建器基类 + BuildContext + TextBackend 枚举
│       ├── TextNodeCreator.cs            # Legacy Text 文本节点创建器
│       ├── TMPTextNodeCreator.cs         # TextMeshPro 文本节点创建器（#if HAS_TMP）
│       ├── ImageNodeCreator.cs           # 图片节点创建器
│       ├── MaskImageNodeCreator.cs       # 蒙版节点创建器
│       ├── ShapeNodeCreator.cs           # 九宫格节点创建器
│       ├── ContainerNodeCreator.cs       # 容器节点创建器（兜底）
│       ├── ITextStrokeStrategy.cs        # 描边策略接口
│       ├── ITextGradientStrategy.cs      # 渐变策略接口
│       ├── MultiOutlineStrokeStrategy.cs # 多重 Outline 描边实现
│       └── LegacyTextGradientStrategy.cs # LegacyTextGradient 渐变实现
└── Runtime/
    ├── Runtime.LanHuTransformUI.asmdef   # Runtime 程序集
    └── LegacyTextGradient.cs             # 顶点色渐变组件（运行时）
```

## 前置依赖

| 依赖 | 版本 | 说明 |
|------|------|------|
| Unity | 2021.3+ | |
| Newtonsoft.Json | — | 通过 Package Manager 安装 |
| [lanhu-mcp](https://github.com/dsphper/lanhu-mcp) | — | 蓝湖 MCP 本地服务，用于获取设计稿数据 |
| TextMeshPro | — | 可选，使用 TMP 文本模式时需要。通过 Package Manager 安装后还需导入 TMP Essential Resources |

## 快速开始

### 1. 导入模块

将 `LanHuTransformUI` 文件夹放入 Unity 项目 `Assets/` 下。

### 2. 安装 Newtonsoft.Json

打开 Unity → **Window → Package Manager** → 左上角 **+** → **Add package by name** → 输入：

```
com.unity.nuget.newtonsoft-json
```

> 如果项目中已有 Newtonsoft.Json（直接引用 DLL 或其他方式），可跳过此步。

### 3. 安装并启动蓝湖 MCP 服务

参见 [lanhu-mcp](https://github.com/dsphper/lanhu-mcp) 仓库，推荐在 AI 助手中说"帮我克隆并安装 https://github.com/dsphper/lanhu-mcp 项目"即可自动完成。

启动后确认终端显示 `Uvicorn running on http://0.0.0.0:8000`。

### 4. 获取蓝湖 Cookie

1. 浏览器打开 [lanhuapp.com](https://lanhuapp.com) 并登录
2. 按 **F12** → **Network** 标签 → 刷新页面
3. 点击任意请求 → **Request Headers** 中复制 `Cookie` 值

### 5. 获取蓝湖项目 URL

在蓝湖网页中打开目标项目，从浏览器地址栏复制 URL，格式如：

```
https://lanhuapp.com/web/#/item/project/stage?tid=xxx&pid=xxx
```

也可以从设计图详情页复制包含 `project_id` 和 `image_id` 的 URL。

### 6. 在 Unity 中使用

1. 菜单 **Tools → 蓝湖UI → 浏览器** 打开窗口（同一菜单组下还有 同步）
2. 在窗口顶部填写蓝湖 **Cookie**（此处填写的 Cookie 仅供本工具直接调用蓝湖 API 使用）
3. 确认 **MCP 地址**（默认 `http://localhost:8000/mcp`）
4. 粘贴蓝湖项目 URL，点击「加载」
5. 在设计图列表中勾选需要的设计图
6. 点击「批量生成」— 等待进度条完成，场景中会自动创建 UI 节点树

详细步骤和窗口功能参见 [使用指南](Editor/Doc/UserGuide.md)。

## 文档

| 文档 | 说明 |
|------|------|
| [美术设计规范总览](Editor/Doc/ArtistDesignSpec_INDEX.md) | 命名标签、九宫格/蒙版结构、切图规则（Figma / PS 共用） |
| [Figma 美术设计规范](Editor/Doc/ArtistDesignSpec_Figma.md) | Figma → 蓝湖 → Unity 的画板、图层、切图、文本规范 |
| [Photoshop 美术设计规范](Editor/Doc/ArtistDesignSpec_Photoshop.md) | PS / PSD → 蓝湖 → Unity 的画布、切图标记、图层样式规范 |
| [使用指南](Editor/Doc/UserGuide.md) | 安装配置、窗口功能、操作流程、Cookie 获取 |
| [开发者扩展指南](Editor/Doc/DeveloperGuide.md) | 架构、JSON 结构、节点创建器/策略扩展方法 |
| [节点匹配规范](Editor/Doc/NodeMatchingSpec.md) | 各创建器的匹配条件、处理规则、子节点递归逻辑 |

## 待扩展项

### 节点与组件

- [ ] Button 节点创建器 — 识别按钮图层，自动添加 `Button` 组件和交互配置
- [ ] ScrollView / ScrollRect 节点创建器 — 识别滚动区域，自动构建 ScrollView 结构
- [ ] Toggle / Slider 等常用控件的自动识别与生成
- [ ] 图层透明度 (`opacity`) 映射到 `CanvasGroup.alpha`
- [ ] 图层旋转 (`rotation`) 映射到 `RectTransform.localEulerAngles`
- [ ] 阴影效果 (`shadows`) 映射到 `Shadow` 组件
- [ ] 图片 `preserveAspect` 自动判定

### 布局与适配

- [ ] 基于图层相对位置自动推断 Anchor 锚点（非固定中心锚点）
- [ ] `HorizontalLayoutGroup` / `VerticalLayoutGroup` / `GridLayoutGroup` 自动识别
- [ ] `ContentSizeFitter` 自动添加到文本/动态内容节点
- [ ] 多分辨率适配规则自定义

### 文本效果

- [x] TextMeshPro 组件支持（替代 Legacy Text）— 可在编辑器窗口中切换 Legacy Text / TextMeshPro 模式
- [x] TextMeshPro Outline — SDF 描边，支持可调描边系数
- [x] TextMeshPro Gradient — 内置 VertexGradient 渐变
- [ ] 更多描边策略 — Shader 描边
- [ ] 更多渐变策略 — Shader 渐变
- [ ] 富文本支持 — 多色/多样式文本段自动生成 Rich Text 标签
- [ ] 字体自动匹配 — 根据蓝湖字体名在项目中搜索匹配字体资源

### 资源处理

- [ ] 切图去重 — 相同纹理跨设计图共享，避免重复下载
- [ ] 图集支持 — 自动按设计图/模块生成 SpriteAtlas
- [ ] SVG 矢量资源导入
- [ ] 九宫格预览 — 生成时在 Console 或窗口中预览 spriteBorder 效果

### 工作流

- [ ] 增量更新 — 对比设计图版本号，仅更新变化的节点和资源
- [ ] Prefab 变体 — 生成 Prefab Variant 保留手动调整
- [ ] Undo 支持 — 生成操作加入 Unity Undo 栈
- [ ] 生成日志报告 — 汇总节点数量、跳过项、警告和错误
- [ ] 多项目/多团队支持 — 历史记录管理多个蓝湖项目
- [ ] 命令行模式 — 支持 CI/CD 环境下无窗口批量生成

### 数据源

- [ ] 支持 Figma 设计稿直连（通过 Figma API）
- [ ] 支持本地 JSON 文件导入（离线模式）
- [ ] 蓝湖需求文档 / Axure 原型集成（利用 lanhu-mcp 的需求分析能力）

## 许可证

MIT
