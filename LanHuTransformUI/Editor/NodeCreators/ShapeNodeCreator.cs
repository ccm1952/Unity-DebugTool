// 该文件由Cursor 自动生成
#if UNITY_EDITOR
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace LanHuTransform.Editor.NodeCreators
{
    /// <summary>
    /// 匹配名称含 _9s 标签的图层（九宫格节点），排除 _9s_src / _9s_ref 子节点及 _mask 节点。
    /// 从子节点 _9s_src 获取切图资源，_9s_ref 获取尺寸/颜色及 spriteBorder。
    /// spriteBorder 从 _9s_ref 名称后缀解析：xxx_9s_ref_{top}_{bottom}_{left}_{right}。
    /// 找不到 _9s_src/_9s_ref 时降级为普通 Image。
    /// 同时含 _mask 的节点由 MaskImageNodeCreator 处理。
    /// </summary>
    public class ShapeNodeCreator : NodeCreatorBase
    {
        public override bool CanHandle(SketchLayer layer, BuildContext ctx)
            => ctx.importSlices
               && HasTag(layer, "_9s")
               && !HasTag(layer, "_9s_src")
               && !HasTag(layer, "_9s_ref")
               && !HasTag(layer, "_mask");

        public override bool IsContainer => false;
        public override bool SkipChildren => true;

        public override GameObject Create(GameObject parent, SketchLayer layer,
            ParentRect parentRect, BuildContext ctx)
        {
            var src = layer.children.FirstOrDefault(c => HasTag(c, "_9s_src"));
            var refLayer = layer.children.FirstOrDefault(c => HasTag(c, "_9s_ref"));

            if (src == null || refLayer == null)
            {
                Debug.LogError($"[LanhuBuilder] ShapeNodeCreator [{layer.name}]: " +
                    $"_9s_src={src?.name ?? "NOT FOUND"} _9s_ref={refLayer?.name ?? "NOT FOUND"}, 降级为普通 Image");
                return CreateFallbackImage(parent, layer, parentRect, ctx);
            }

            var go = CreateGameObject(layer.name, parent);
            SetRectTransform(go, layer, parentRect, ctx, refLayer);

            var img = go.AddComponent<Image>();

            if (refLayer.hasFill)
                img.color = refLayer.fillColor;

            string spritePath = null;
            ctx.slicePathMap?.TryGetValue(src.name, out spritePath);

            // border：从 refLayer 名称解析；失败时按源图中心点兜底
            var border = ResolveSpriteBorder(refLayer.name, spritePath,
                $"ShapeNodeCreator [{layer.name}]");

            if (!string.IsNullOrEmpty(spritePath))
            {
                EnsureSlicedSpriteImport(spritePath, border);
                var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(spritePath);
                if (sprite != null)
                {
                    img.sprite = sprite;
                    img.type = Image.Type.Sliced;
                    Debug.Log($"[LanhuBuilder] ShapeImage (Sliced): {layer.name} sprite={spritePath} " +
                        $"border=({border.x},{border.y},{border.z},{border.w})");
                }
                else
                {
                    Debug.LogError($"[LanhuBuilder] ShapeImage sprite load failed: {layer.name} → {spritePath}");
                }
            }
            else
            {
                Debug.LogError($"[LanhuBuilder] ShapeImage no sprite for _9s_src: {src.name}, check slicePathMap");
            }

            return go;
        }

        static void SetRectTransform(GameObject go, SketchLayer picLayer,
            ParentRect parentRect, BuildContext ctx, SketchLayer refLayer)
        {
            var rt = go.GetComponent<RectTransform>();
            rt.anchoredPosition = ToLocalPos(refLayer, parentRect, ctx);
            rt.sizeDelta = ScaleSize(refLayer.width, refLayer.height, ctx);
        }

        static GameObject CreateFallbackImage(GameObject parent, SketchLayer layer,
            ParentRect parentRect, BuildContext ctx)
        {
            var go = CreateGameObject(layer.name, parent);
            NodeCreatorBase.SetRectTransform(go, layer, parentRect, ctx);

            var img = go.AddComponent<Image>();
            if (layer.hasFill)
                img.color = layer.fillColor;

            return go;
        }

    }
}
#endif
