// 该文件由Cursor 自动生成
#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace LanHuTransform.Editor.NodeCreators
{
    /// <summary>
    /// 处理有切图资源的图层，创建 Image 组件并加载 Sprite。
    /// 当图层同时有子节点时，自身也作为容器。
    /// </summary>
    public class ImageNodeCreator : NodeCreatorBase
    {
        public override bool CanHandle(SketchLayer layer, BuildContext ctx)
            => ctx.importSlices && HasSliceResource(layer, ctx);

        public override bool IsContainer => true;

        public override GameObject Create(GameObject parent, SketchLayer layer,
            ParentRect parentRect, BuildContext ctx)
        {
            var go = CreateGameObject(layer.name, parent);
            SetRectTransform(go, layer, parentRect, ctx);

            var img = go.AddComponent<Image>();

            string spritePath = null;
            ctx.slicePathMap?.TryGetValue(layer.name, out spritePath);

            if (!string.IsNullOrEmpty(spritePath))
            {
                EnsureSpriteImport(spritePath);
                var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(spritePath);
                if (sprite != null)
                {
                    img.sprite = sprite;
                    img.type = Image.Type.Simple;
                    // img.preserveAspect = true;
                }
            }

            if (layer.hasFill && layer.type != "textLayer")
                img.color = layer.fillColor;

            return go;
        }

        static void EnsureSpriteImport(string assetPath)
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
