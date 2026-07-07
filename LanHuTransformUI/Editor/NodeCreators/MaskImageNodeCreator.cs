// 该文件由Cursor 自动生成
#if UNITY_EDITOR
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace LanHuTransform.Editor.NodeCreators
{
    /// <summary>
    /// 处理名称含 _mask 标签（不区分大小写）的图片图层。
    /// 正常添加 Image + Sprite + Mask 组件用于裁剪子节点。
    /// 同时含 _9s 标签时，走九宫格逻辑（从 _9s_src 取切图、_9s_ref 取位置/border，Image.Type = Sliced）。
    /// </summary>
    public class MaskImageNodeCreator : NodeCreatorBase
    {
        public override bool CanHandle(SketchLayer layer, BuildContext ctx)
            => ctx.importSlices
               && HasTag(layer, "_mask")
               && (HasSliceResource(layer, ctx) || HasTag(layer, "_9s"));

        public override bool IsContainer => true;

        public override GameObject Create(GameObject parent, SketchLayer layer,
            ParentRect parentRect, BuildContext ctx)
        {
            bool is9s = HasTag(layer, "_9s");

            if (is9s)
                return CreateSlicedMask(parent, layer, parentRect, ctx);

            return CreateSimpleMask(parent, layer, parentRect, ctx);
        }

        GameObject CreateSimpleMask(GameObject parent, SketchLayer layer,
            ParentRect parentRect, BuildContext ctx)
        {
            var go = CreateGameObject(layer.name, parent);
            SetRectTransform(go, layer, parentRect, ctx);

            var img = go.AddComponent<Image>();

            string spritePath = null;
            ctx.slicePathMap?.TryGetValue(layer.name, out spritePath);

            if (!string.IsNullOrEmpty(spritePath))
            {
                EnsureSimpleSpriteImport(spritePath);
                var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(spritePath);
                if (sprite != null)
                {
                    img.sprite = sprite;
                    img.type = Image.Type.Simple;
                }
            }

            var c = img.color;
            img.color = new Color(c.r, c.g, c.b, 1f / 255f);

            var mask = go.AddComponent<Mask>();
            mask.showMaskGraphic = false;

            Debug.Log($"[LanhuBuilder] MaskImage: {layer.name} sprite={spritePath ?? "null"}");
            return go;
        }

        GameObject CreateSlicedMask(GameObject parent, SketchLayer layer,
            ParentRect parentRect, BuildContext ctx)
        {
            var src = layer.children.FirstOrDefault(c => HasTag(c, "_9s_src"));
            var refLayer = layer.children.FirstOrDefault(c => HasTag(c, "_9s_ref"));

            if (src == null || refLayer == null)
            {
                Debug.LogError($"[LanhuBuilder] MaskImage+9s [{layer.name}]: " +
                    $"_9s_src={src?.name ?? "NOT FOUND"} _9s_ref={refLayer?.name ?? "NOT FOUND"}, 降级为普通蒙版");
                return CreateSimpleMask(parent, layer, parentRect, ctx);
            }

            var go = CreateGameObject(layer.name, parent);
            var rt = go.GetComponent<RectTransform>();
            rt.anchoredPosition = ToLocalPos(refLayer, parentRect, ctx);
            rt.sizeDelta = ScaleSize(refLayer.width, refLayer.height, ctx);

            var img = go.AddComponent<Image>();

            if (refLayer.hasFill)
                img.color = refLayer.fillColor;
            else
            {
                var c = img.color;
                img.color = new Color(c.r, c.g, c.b, 1f / 255f);
            }

            string spritePath = null;
            ctx.slicePathMap?.TryGetValue(src.name, out spritePath);

            // border：从 refLayer 名称解析；失败时按源图中心点兜底
            var border = ResolveSpriteBorder(refLayer.name, spritePath,
                $"MaskImage+9s [{layer.name}]");

            if (!string.IsNullOrEmpty(spritePath))
            {
                EnsureSlicedSpriteImport(spritePath, border);
                var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(spritePath);
                if (sprite != null)
                {
                    img.sprite = sprite;
                    img.type = Image.Type.Sliced;
                    Debug.Log($"[LanhuBuilder] MaskImage+9s (Sliced): {layer.name} sprite={spritePath} " +
                        $"border=({border.x},{border.y},{border.z},{border.w})");
                }
                else
                {
                    Debug.LogError($"[LanhuBuilder] MaskImage+9s sprite load failed: {layer.name} → {spritePath}");
                }
            }
            else
            {
                Debug.LogError($"[LanhuBuilder] MaskImage+9s no sprite for _9s_src: {src.name}, check slicePathMap");
            }

            var mask = go.AddComponent<Mask>();
            mask.showMaskGraphic = false;

            return go;
        }

        public override void PostBuildChildren(GameObject node, SketchLayer layer, BuildContext ctx)
        {
            var placeholder = new GameObject("Image", typeof(RectTransform));
            placeholder.transform.SetParent(node.transform, false);

            var rt = placeholder.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            var img = placeholder.AddComponent<Image>();
            img.color = Color.white;

            Debug.Log($"[LanhuBuilder] MaskImage placeholder: {layer.name}/Image");
        }

        static void EnsureSimpleSpriteImport(string assetPath)
        {
            var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer != null && importer.textureType != TextureImporterType.Sprite)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.mipmapEnabled = false;
                importer.alphaIsTransparency = true;
                importer.SaveAndReimport();
            }
        }
    }
}
#endif
