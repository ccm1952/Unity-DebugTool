// 该文件由Cursor 自动生成
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using LanHuTransform.Runtime;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
#if HAS_TMP
using TMPro;
#endif

namespace LanHuTransform.Editor.NodeCreators
{
    public enum TextBackend { LegacyText, TextMeshPro }

    /// <summary>
    /// 构建上下文，由 LanhuUIPrefabBuilder 在每次 Build 时创建，
    /// 传递给各 NodeCreator 使用，避免依赖 Builder 内部静态状态。
    /// </summary>
    public class BuildContext
    {
        public float sx;
        public float sy;
        public float deviceScale = 1f;
        public Font font;
        public int defaultFontSize = 24;
        public bool importSlices;
        public bool importTexts;
        public Dictionary<string, string> slicePathMap;

        /// <summary>当前选中的文本描边策略，为 null 时不添加描边</summary>
        public ITextStrokeStrategy strokeStrategy;

        /// <summary>当前选中的文本渐变策略，为 null 时不添加渐变</summary>
        public ITextGradientStrategy gradientStrategy;

        public TextBackend textBackend;
        public float tmpOutlineFactor = 2f;
#if HAS_TMP
        public TMP_FontAsset tmpFontAsset;
#endif
    }

    /// <summary>
    /// 父容器在蓝湖全局坐标系中的位置和尺寸，
    /// 用于计算子节点相对于父节点中心的 anchoredPosition。
    /// </summary>
    public struct ParentRect
    {
        public float left, top, width, height;
    }

    /// <summary>
    /// 节点创建器基类。每种 UI 节点类型对应一个子类。
    /// 通过 CanHandle 判断是否匹配，通过 Create 创建 GameObject。
    /// 子类可按蓝湖图层类型、名称后缀、资源类型等维度匹配。
    /// </summary>
    public abstract class NodeCreatorBase
    {
        /// <summary>
        /// 判断该 Creator 是否能处理此图层。
        /// 由 Builder 按优先级遍历 registry，第一个返回 true 的负责创建。
        /// </summary>
        public abstract bool CanHandle(SketchLayer layer, BuildContext ctx);

        /// <summary>
        /// 创建 GameObject 并挂载到 parent 下，返回创建的节点。
        /// 如果该节点同时是容器（有子节点），返回的 GameObject 将作为子图层的 parent。
        /// </summary>
        public abstract GameObject Create(GameObject parent, SketchLayer layer,
            ParentRect parentRect, BuildContext ctx);

        /// <summary>是否为容器型节点（有子节点时创建者本身就是子节点的 parent）</summary>
        public virtual bool IsContainer => false;

        /// <summary>是否跳过子节点递归（创建器自行处理子节点数据时返回 true）</summary>
        public virtual bool SkipChildren => false;

        /// <summary>
        /// 是否需要挂 LanhuAnchor。
        /// 默认 true：文本/图片/九宫格/Mask 等带资源或带可同步字段的节点都需要挂。
        /// 兜底空容器（ContainerNodeCreator）override 为 false：纯分组节点不参与同步，避免污染。
        /// </summary>
        public virtual bool ShouldAttachAnchor => true;

        /// <summary>
        /// 子节点全部构建完成后的回调。
        /// 子类可重写此方法在所有子节点之后追加额外节点。
        /// </summary>
        public virtual void PostBuildChildren(GameObject node, SketchLayer layer, BuildContext ctx) { }

        #region 通用工具方法

        protected static GameObject CreateGameObject(string name, GameObject parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent.transform, false);
            return go;
        }

        protected static void SetRectTransform(GameObject go, SketchLayer layer,
            ParentRect parentRect, BuildContext ctx)
        {
            var rt = go.GetComponent<RectTransform>();
            rt.anchoredPosition = ToLocalPos(layer, parentRect, ctx);
            rt.sizeDelta = ScaleSize(layer.width, layer.height, ctx);
        }

        protected static Vector2 ToLocalPos(SketchLayer layer, ParentRect pr, BuildContext ctx)
        {
            float childCx = layer.left + layer.width * 0.5f;
            float childCy = layer.top + layer.height * 0.5f;

            float parentCx = pr.left + pr.width * 0.5f;
            float parentCy = pr.top + pr.height * 0.5f;

            float localX = (childCx - parentCx) * ctx.sx;
            float localY = -(childCy - parentCy) * ctx.sy;

            return new Vector2(localX, localY);
        }

        protected static Vector2 ScaleSize(float w, float h, BuildContext ctx)
            => new Vector2(w * ctx.sx, h * ctx.sy);

        /// <summary>检查图层名称是否包含指定标签（忽略大小写），支持多标签自由组合</summary>
        protected static bool HasTag(SketchLayer layer, string tag)
            => layer.name != null && layer.name.IndexOf(tag, System.StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>
        /// 给生成的 GameObject 挂 LanhuAnchor，记录蓝湖原始图层元数据。
        /// 由 LanhuUIPrefabBuilder.BuildLayer 在 matched.Create 之后统一调用，
        /// 是后续增量同步定位节点的 1 号匹配键。
        /// 重复挂载时只刷新元数据字段，allowSync 等用户编辑过的字段保持不变。
        /// </summary>
        public static void AttachAnchor(GameObject go, SketchLayer layer)
        {
            if (go == null || layer == null) return;
            var anchor = go.GetComponent<LanhuAnchor>();
            if (anchor == null) anchor = go.AddComponent<LanhuAnchor>();
            anchor.lanhuLayerId    = layer.id;
            anchor.lanhuLayerName  = layer.name;
            anchor.lanhuParentName = layer.parentName;
            anchor.lanhuLayerPath  = layer.absolutePath;
            anchor.lanhuLayerType  = layer.type;
        }

        /// <summary>判断图层是否有可用的切图资源</summary>
        protected static bool HasSliceResource(SketchLayer layer, BuildContext ctx)
            => layer.hasExportImage
               || !string.IsNullOrEmpty(layer.imageUrl)
               || (ctx.slicePathMap != null && ctx.slicePathMap.ContainsKey(layer.name));

        /// <summary>
        /// 从 _9s_ref 节点名称中解析 spriteBorder。
        /// 格式: xxx_9s_ref_{top}_{bottom}_{left}_{right}
        /// 输出 Vector4(left, bottom, right, top) 对应 Unity spriteBorder 约定。
        /// </summary>
        protected static bool TryParseBorderFromRefName(string refName, out Vector4 border)
        {
            border = Vector4.zero;
            if (string.IsNullOrEmpty(refName)) return false;

            int idx = refName.IndexOf("_9s_ref_", StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return false;

            string suffix = refName.Substring(idx + "_9s_ref_".Length);
            string[] parts = suffix.Split('_');
            if (parts.Length < 4) return false;

            if (!int.TryParse(parts[0], out int top)) return false;
            if (!int.TryParse(parts[1], out int bottom)) return false;
            if (!int.TryParse(parts[2], out int left)) return false;
            if (!int.TryParse(parts[3], out int right)) return false;

            border = new Vector4(left, bottom, right, top);
            return true;
        }

        /// <summary>
        /// 解析或兜底九宫格 border。
        /// 1) 先尝试从 refLayer 名称解析（格式 xxx_9s_ref_上_下_左_右）；
        /// 2) 解析失败时按"图片中心点"兜底，例 30×40 图片 → (left=15, bottom=20, right=15, top=20)。
        /// 兜底走 LogWarning（仍是可用结果，但提醒美术补 border 命名）。
        /// 源图尺寸读不到时退回 Vector4.zero（不切片，等同原行为）。
        /// </summary>
        protected static Vector4 ResolveSpriteBorder(string refName, string spritePath, string contextTag)
        {
            if (TryParseBorderFromRefName(refName, out var parsed))
                return parsed;

            if (TryGetSpriteTextureSize(spritePath, out int w, out int h) && w > 0 && h > 0)
            {
                float halfW = w * 0.5f;
                float halfH = h * 0.5f;
                var fallback = new Vector4(halfW, halfH, halfW, halfH);
                Debug.LogError(
                    $"[LanhuBuilder] {contextTag}: _9s_ref \"{refName}\" 中未找到有效的 border 值 " +
                    $"(需要格式 xxx_9s_ref_上_下_左_右)，按图片中心点兜底 → " +
                    $"(left={fallback.x},bottom={fallback.y},right={fallback.z},top={fallback.w}) (源图 {w}×{h})");
                return fallback;
            }

            Debug.LogError(
                $"[LanhuBuilder] {contextTag}: _9s_ref \"{refName}\" 中未找到有效的 border 值，" +
                $"且源图尺寸不可读 (spritePath={spritePath})，spriteBorder 保持 (0,0,0,0)");
            return Vector4.zero;
        }

        /// <summary>读取已导入纹理的实际像素尺寸（与 Sprite/SpriteBorder 同坐标系）。</summary>
        static bool TryGetSpriteTextureSize(string spritePath, out int width, out int height)
        {
            width = 0; height = 0;
            if (string.IsNullOrEmpty(spritePath)) return false;
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(spritePath);
            if (tex == null) return false;
            width = tex.width;
            height = tex.height;
            return width > 0 && height > 0;
        }

        /// <summary>
        /// 确保纹理以 Sprite 模式导入，并设置 spriteBorder。
        /// border 值直接来自 _9s_ref 名称解析或图片中心兜底，为最终纹理像素值，不做缩放。
        /// </summary>
        protected static void EnsureSlicedSpriteImport(string assetPath, Vector4 border)
        {
            var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer == null) return;

            bool changed = false;
            if (importer.textureType != TextureImporterType.Sprite)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.mipmapEnabled = false;
                importer.alphaIsTransparency = true;
                changed = true;
            }

            if (border != Vector4.zero && border != importer.spriteBorder)
            {
                importer.spriteBorder = border;
                changed = true;
                Debug.Log($"[LanhuBuilder] 9-slice border: {assetPath} → ({border.x},{border.y},{border.z},{border.w})");
            }

            if (changed)
                importer.SaveAndReimport();
        }

        #endregion
    }
}
#endif
