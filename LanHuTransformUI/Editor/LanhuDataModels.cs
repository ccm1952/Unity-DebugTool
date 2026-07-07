// 该文件由Cursor 自动生成
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

namespace LanHuTransform.Editor
{
    /// <summary>
    /// 蓝湖项目的「分组（sector）」实体，对应网页 sidebar 里的 1.5.0 / UI / 竞品 等。
    /// 由 <c>/api/project/project_sectors?project_id=...</c> 接口返回。
    /// </summary>
    [Serializable]
    public class SectorInfo
    {
        public string id;
        /// <summary>父分组 id；空串表示根级（v1 不构建嵌套树，仅记录字段备用）。</summary>
        public string parentId;
        public string name;
        /// <summary>排序权重；<b>降序</b>：值越大越靠前（实测 50000 → 40000 → ... → 0 与蓝湖网页 sidebar 顺序一致）。</summary>
        public int order;
        public List<string> imageIds = new();
    }

    /// <summary>
    /// 浏览器窗口左侧设计图列表渲染用的视图模型。
    /// 通过 <see cref="GroupingService.Build"/> 由 <see cref="DesignInfo"/> + <see cref="SectorInfo"/> 装配而来。
    /// </summary>
    [Serializable]
    public class DesignGroup
    {
        /// <summary>组键：稳定唯一字符串，用于折叠状态字典 key。等于 <see cref="SectorInfo.id"/>；"未分组"用常量。</summary>
        public string key;
        /// <summary>显示用组名（标题行展示）。</summary>
        public string displayName;
        /// <summary>排序权重；DESC。"未分组"固定为 <c>int.MinValue</c> 永远最末。</summary>
        public int order;
        /// <summary>组内设计图在 <c>_designs</c> 数组中的下标列表（保持 sector.imageIds 的原顺序）。</summary>
        public List<int> designIndices = new();
    }


    [Serializable]
    public class DesignInfo
    {
        public string id;
        public string name;
        public float width;
        public float height;
        public string url;
        public int index;
    }

    [Serializable]
    public class SliceInfo
    {
        public string id;
        public string name;
        public string layerPath;
        public string downloadUrl;
        public float width;
        public float height;
        public float posX;
        public float posY;
        public string format;
        public string localPath;
    }

    [Serializable]
    public class SketchLayer
    {
        public string id;
        public string name;
        public string type;
        public bool visible = true;

        // 父层名称 / 从 artboard 根节点到本节点的名称路径（'/' 分隔，包含本节点名）。
        // 由 ParseLayer 递归填充，供 LanhuAnchor 记录，用于增量同步 fallback 匹配。
        public string parentName;
        public string absolutePath;
        // 直接父图层的 layerId（artboard 根 layer 为空串）。
        // 用于增量同步时判定 Unity 端的父子结构与蓝湖原结构是否一致：
        // 工程师常把蓝湖平铺的图层手工嵌套进 Button/Item 容器，导致 Unity 父 anchor
        // 对应的 lanhuLayerId 与本图层在蓝湖里的真实父 layerId 不一致；此时不应
        // 用「Unity 父尺寸 / 蓝湖父尺寸」做相对缩放，而是直接采用蓝湖网页宽高。
        public string parentId;
        public float left;
        public float top;
        public float width;
        public float height;
        public float opacity = 1f;
        public float rotation;

        public string textContent;
        public float fontSize;
        public string fontAlign;
        public string fontVerticalAlign;
        public string fontName;
        public Color textColor = Color.white;
        public bool hasUnderline;

        public string imageUrl;
        public bool hasExportImage;

        public Color fillColor = Color.clear;
        public bool hasFill;

        // 图片填充（shapeLayer 通过 fills 中 fillType==4 引用图片）
        public string fillImageUrl;

        // 描边
        public bool hasBorder;
        public float borderWidth;
        public Color borderColor = Color.clear;

        // 渐变填充（文本/形状均可能有）
        public bool hasGradient;
        public Color gradientColor1 = Color.white;
        public Color gradientColor2 = Color.black;

        // 圆角
        public float radiusTopLeft;
        public float radiusTopRight;
        public float radiusBottomLeft;
        public float radiusBottomRight;

        // 蓝湖 Variables 绑定信息（boundVariables）—— 同步语义化的关键。
        // 文本节点的颜色实际来自 style.fills[0]，与 fillColor 共用解析路径，
        // 但语义独立保留 textColor* 字段，便于将来文本/形状区分。
        public string fillColorVarName;
        public string fillColorVarId;
        public string borderColorVarName;
        public string borderColorVarId;
        public string textColorVarName;
        public string textColorVarId;
        public string fontFamilyVarName;
        public string fontFamilyVarId;
        public string strokeWidthVarName;
        public string strokeWidthVarId;
        public string[] gradientStopVarNames;
        public string[] gradientStopVarIds;

        public List<SketchLayer> children = new();
    }

    /// <summary>蓝湖 sketch JSON 的设计稿来源（用于选择解析策略与日志标注）。</summary>
    public enum LanhuSketchSource
    {
        Unknown,
        /// <summary>Figma 插件 / 直连导入，meta.host.name = figma。</summary>
        Figma,
        /// <summary>Photoshop UXP 蓝湖插件，meta.host.name = photoshop-uxp。</summary>
        PhotoshopUxp,
        /// <summary>旧版 PSD board 根节点格式（sketch.board）。</summary>
        PhotoshopBoard,
    }

    [Serializable]
    public class SketchData
    {
        public float boardWidth;
        public float boardHeight;
        public float sliceScale = 2f;
        /// <summary>设备像素比（PSD board: 从 device 字段解析；artboard 系默认 1）</summary>
        public float deviceScale = 1f;
        /// <summary>设计稿来源（Figma / PS 插件 / 旧 PSD board）。</summary>
        public LanhuSketchSource source = LanhuSketchSource.Unknown;
        /// <summary>来源诊断信息，如 meta.host.name。</summary>
        public string sourceDetail = "";
        public List<SketchLayer> layers = new();
    }

    [Serializable]
    public class TeamProjectInfo
    {
        public string teamName;
        public string teamId;
        public List<ProjectBrief> projects = new();
    }

    [Serializable]
    public class ProjectBrief
    {
        public string id;
        public string name;
        public string teamId;
    }

    [Serializable]
    public class ProjectHistoryEntry
    {
        public string projectName;
        public string url;
        public string projectId;
        public string teamId;
        public long timestamp;
    }

    /// <summary>
    /// 将 <see cref="DesignInfo"/> 列表 + <see cref="SectorInfo"/> 列表装配为浏览器侧渲染用的
    /// <see cref="DesignGroup"/> 列表。纯函数，便于单元测试。
    /// 详细行为见 Doc/DesignListGrouping_Design.md §5。
    /// </summary>
    internal static class GroupingService
    {
        public const string UngroupedKey   = "__ungrouped__";
        public const string UngroupedName  = "未分组";
        public const int    UngroupedOrder = int.MinValue;

        const string Tag = "[GroupingService]";

        /// <summary>
        /// 装配设计图分组列表。
        /// - <paramref name="sectors"/> == null（拉取失败）→ 返回 null，调用方应降级扁平
        /// - <paramref name="sectors"/>.Count == 0（项目未建过分组）→ 返回单个"未分组"组，包含所有图
        /// - 否则按 sector 顺序分组 + 末尾追加"未分组"虚拟组（包含未归属到任何 sector 的图）
        /// </summary>
        public static List<DesignGroup> Build(List<DesignInfo> designs, List<SectorInfo> sectors)
        {
            if (sectors == null) return null;
            designs ??= new List<DesignInfo>();

            var idToIndex = new Dictionary<string, int>(designs.Count);
            for (int i = 0; i < designs.Count; i++)
            {
                if (!string.IsNullOrEmpty(designs[i].id))
                    idToIndex[designs[i].id] = i;
            }

            // 已被任意 sector 引用的设计图 id（用于算"未分组"成员；同时支持 multi_first 去重）
            var assignedIds = new HashSet<string>();

            var groups = new List<DesignGroup>(sectors.Count + 1);
            foreach (var s in sectors)
            {
                var g = new DesignGroup
                {
                    key = !string.IsNullOrEmpty(s.id) ? s.id : $"sector_{groups.Count}",
                    displayName = string.IsNullOrEmpty(s.name) ? $"(未命名 #{s.order})" : s.name,
                    order = s.order
                };

                if (s.imageIds != null)
                {
                    foreach (var imgId in s.imageIds)
                    {
                        if (string.IsNullOrEmpty(imgId)) continue;
                        if (assignedIds.Contains(imgId)) continue;   // multi_first：同图跨 sector 时取首个

                        if (idToIndex.TryGetValue(imgId, out var idx))
                        {
                            g.designIndices.Add(idx);
                            assignedIds.Add(imgId);
                        }
                        else
                        {
                            Debug.LogWarning($"{Tag} sector '{s.name}' references unknown imageId {imgId}, skipping");
                        }
                    }
                }

                groups.Add(g);
            }

            // 按 sector.order 降序（与蓝湖网页 sidebar 一致）
            groups.Sort((a, b) => b.order.CompareTo(a.order));

            // 计算"未分组"组（imageId not in assignedIds）；始终展示，即便成员为 0
            var ungrouped = new DesignGroup
            {
                key = UngroupedKey,
                displayName = UngroupedName,
                order = UngroupedOrder
            };
            for (int i = 0; i < designs.Count; i++)
            {
                var id = designs[i].id;
                if (string.IsNullOrEmpty(id) || !assignedIds.Contains(id))
                    ungrouped.designIndices.Add(i);
            }
            groups.Add(ungrouped);

            return groups;
        }
    }
}
#endif
